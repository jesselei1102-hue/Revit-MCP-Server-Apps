import { z } from "zod";
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { GuidanceDoc, loadGuidance } from "./library.js";

/**
 * Serves every guide and Skill as an MCP resource, and every Skill as an MCP prompt.
 * A Skill prompt carries the modelling guide too, so the agent has the tool traps in
 * context whichever workflow it starts with.
 */
export function registerGuidance(server: McpServer, docs: GuidanceDoc[] = loadGuidance()): void {
  const modelling = docs.find((d) => d.kind === "guide" && d.name === "modelling");

  for (const doc of docs) {
    server.registerResource(
      doc.name,
      doc.uri,
      { title: doc.title, description: doc.description, mimeType: "text/markdown" },
      async (uri) => ({
        contents: [{ uri: uri.href, mimeType: "text/markdown", text: doc.body }],
      })
    );

    if (doc.kind !== "skill") continue;
    server.registerPrompt(
      doc.name,
      {
        title: doc.title,
        description: doc.description,
        argsSchema: {
          brief: z
            .string()
            .optional()
            .describe("What the user wants modelled, in their words (optional)."),
        },
      },
      ({ brief }) => {
        const parts = [`Follow this Revit workflow. Stop and ask where it says to.`, "", doc.body];
        if (modelling) parts.push("", "---", "", modelling.body);
        if (brief) parts.push("", "---", "", `The user's brief: ${brief}`);
        return {
          description: doc.description,
          messages: [{ role: "user", content: { type: "text", text: parts.join("\n") } }],
        };
      }
    );
  }
}
