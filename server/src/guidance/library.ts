import fs from "fs";
import path from "path";
import { fileURLToPath } from "url";

/**
 * Agent guidance shipped with the server: modelling guides (server/guides/*.md) and
 * workflow Skills (server/skills/<name>/SKILL.md). The same Markdown files are served
 * as MCP resources, prompts and the get_revit_guide tool, and can be copied into a
 * client's skills folder as they are.
 */
export interface GuidanceDoc {
  kind: "guide" | "skill";
  name: string;
  title: string;
  description: string;
  uri: string;
  /** Markdown without the front matter. */
  body: string;
}

const here = path.dirname(fileURLToPath(import.meta.url));
/** server/ — the same relative position from src/guidance and build/guidance. */
export const SERVER_ROOT = path.resolve(here, "..", "..");

const FRONT_MATTER = /^---\n([\s\S]*?)\n---\n?/;

export function parseFrontMatter(text: string): { meta: Record<string, string>; body: string } {
  const normalized = text.replace(/\r\n/g, "\n");
  const match = FRONT_MATTER.exec(normalized);
  if (!match) return { meta: {}, body: normalized.trim() };
  const meta: Record<string, string> = {};
  for (const line of match[1].split("\n")) {
    const i = line.indexOf(":");
    if (i > 0) meta[line.slice(0, i).trim()] = line.slice(i + 1).trim();
  }
  return { meta, body: normalized.slice(match[0].length).trim() };
}

function titleOf(body: string, fallback: string): string {
  const heading = /^#\s+(.+)$/m.exec(body);
  return heading ? heading[1].trim() : fallback;
}

function readDoc(kind: GuidanceDoc["kind"], file: string, fallbackName: string): GuidanceDoc {
  const { meta, body } = parseFrontMatter(fs.readFileSync(file, "utf8"));
  const name = meta.name || fallbackName;
  return {
    kind,
    name,
    title: titleOf(body, name),
    description: meta.description || "",
    uri: `${kind === "guide" ? "revit-guide" : "revit-skill"}://${name}`,
    body,
  };
}

export function loadGuidance(root: string = SERVER_ROOT): GuidanceDoc[] {
  const docs: GuidanceDoc[] = [];
  const guidesDir = path.join(root, "guides");
  if (fs.existsSync(guidesDir)) {
    for (const file of fs.readdirSync(guidesDir).filter((f) => f.endsWith(".md")).sort()) {
      docs.push(readDoc("guide", path.join(guidesDir, file), file.replace(/\.md$/, "")));
    }
  }
  const skillsDir = path.join(root, "skills");
  if (fs.existsSync(skillsDir)) {
    for (const dir of fs.readdirSync(skillsDir).sort()) {
      const file = path.join(skillsDir, dir, "SKILL.md");
      if (fs.existsSync(file)) docs.push(readDoc("skill", file, dir));
    }
  }
  return docs;
}

/** The full text an agent should read for one topic. */
export function renderDoc(doc: GuidanceDoc): string {
  return doc.body;
}

/** A short index of every topic, for agents that ask without naming one. */
export function renderIndex(docs: GuidanceDoc[]): string {
  if (docs.length === 0) {
    return "No guidance files were found next to the server. Reinstall the server package.";
  }
  const lines = ["Revit modelling guidance. Call get_revit_guide with one of these topics:", ""];
  for (const d of docs) lines.push(`- ${d.name} (${d.kind}): ${d.description}`);
  return lines.join("\n");
}
