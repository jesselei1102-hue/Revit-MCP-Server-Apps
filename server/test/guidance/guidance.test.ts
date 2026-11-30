import { describe, it, expect, beforeAll } from "vitest";
import fs from "fs";
import os from "os";
import path from "path";
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { Client } from "@modelcontextprotocol/sdk/client/index.js";
import { InMemoryTransport } from "@modelcontextprotocol/sdk/inMemory.js";
import { loadGuidance, parseFrontMatter, SERVER_ROOT } from "../../src/guidance/library";
import { registerGuidance } from "../../src/guidance/register";
import { registerGetRevitGuideTool } from "../../src/tools/get_revit_guide";

const SKILLS = ["revit-building-shell", "revit-place-openings", "revit-project-setup", "revit-session-bootstrap"];
const GUIDES = ["modelling", "revit-concepts"];

describe("guidance library", () => {
  it("loads every guide and Skill shipped with the server", () => {
    const docs = loadGuidance();
    expect(docs.filter((d) => d.kind === "guide").map((d) => d.name)).toEqual(GUIDES);
    expect(docs.filter((d) => d.kind === "skill").map((d) => d.name)).toEqual(SKILLS);
    for (const d of docs) {
      expect(d.description.length, d.name).toBeGreaterThan(30);
      expect(d.body.startsWith("# "), d.name).toBe(true);
      expect(d.body).not.toMatch(/^---/);
    }
  });

  it("names each Skill after its folder, as Skills clients expect", () => {
    for (const dir of fs.readdirSync(path.join(SERVER_ROOT, "skills"))) {
      const { meta } = parseFrontMatter(fs.readFileSync(path.join(SERVER_ROOT, "skills", dir, "SKILL.md"), "utf8"));
      expect(meta.name).toBe(dir);
    }
  });

  it("reads Windows line endings", () => {
    const { meta, body } = parseFrontMatter("---\r\nname: x\r\ndescription: y\r\n---\r\n# T\r\nbody\r\n");
    expect(meta).toEqual({ name: "x", description: "y" });
    expect(body).toBe("# T\nbody");
  });

  it("returns nothing, not an error, when the files are missing", () => {
    expect(loadGuidance(fs.mkdtempSync(path.join(os.tmpdir(), "guidance-")))).toEqual([]);
  });

  it("only names tools that the server registers", () => {
    const toolsDir = path.join(SERVER_ROOT, "src", "tools");
    const source = fs.readdirSync(toolsDir).map((f) => fs.readFileSync(path.join(toolsDir, f), "utf8")).join("\n");
    const registered = new Set([...source.matchAll(/^\s*"([a-z][a-z0-9_]+)",\s*$/gm)].map((m) => m[1]));
    for (const d of loadGuidance()) {
      for (const [, name] of d.body.matchAll(/`((?:create|get|query|operate|delete|select|zoom|open|export)_[a-z_]+)`/g)) {
        expect(registered.has(name), `${d.name} mentions ${name}`).toBe(true);
      }
    }
  });
});

describe("guidance over MCP", () => {
  let client: Client;

  beforeAll(async () => {
    const server = new McpServer({ name: "test", version: "0.0.0" });
    registerGuidance(server);
    registerGetRevitGuideTool(server);
    const [a, b] = InMemoryTransport.createLinkedPair();
    client = new Client({ name: "test-client", version: "0.0.0" });
    await Promise.all([server.connect(a), client.connect(b)]);
  });

  it("lists every guide and Skill as a resource", async () => {
    const { resources } = await client.listResources();
    expect(resources.map((r) => r.uri).sort()).toEqual(
      [...GUIDES.map((g) => `revit-guide://${g}`), ...SKILLS.map((s) => `revit-skill://${s}`)].sort()
    );
    const read = await client.readResource({ uri: "revit-guide://modelling" });
    expect(read.contents[0].text).toContain("Levels are guessed from an elevation");
  });

  it("offers each Skill as a prompt that carries the modelling guide and the brief", async () => {
    const { prompts } = await client.listPrompts();
    expect(prompts.map((p) => p.name).sort()).toEqual(SKILLS);
    const prompt = await client.getPrompt({ name: "revit-building-shell", arguments: { brief: "Two storeys, 3.6 m" } });
    const text = (prompt.messages[0].content as { text: string }).text;
    expect(text).toContain("# Building shell");
    expect(text).toContain("# Modelling with the Revit MCP tools");
    expect(text).toContain("The user's brief: Two storeys, 3.6 m");
  });

  it("serves the same guidance through get_revit_guide", async () => {
    const index = await client.callTool({ name: "get_revit_guide", arguments: {} });
    expect((index.content as { text: string }[])[0].text).toContain("modelling (guide)");
    const guide = await client.callTool({ name: "get_revit_guide", arguments: { topic: "revit-place-openings" } });
    expect((guide.content as { text: string }[])[0].text).toContain("sill height");
    const missing = await client.callTool({ name: "get_revit_guide", arguments: { topic: "nope" } });
    expect(missing.isError).toBe(true);
  });
});
