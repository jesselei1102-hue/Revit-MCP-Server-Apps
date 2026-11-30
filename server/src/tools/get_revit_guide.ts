import { z } from "zod";
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { GuidanceDoc, loadGuidance, renderDoc, renderIndex } from "../guidance/library.js";
import { publicReadAnnotations } from "./mcpAnnotations.js";

/**
 * The same guidance as the revit-guide:// and revit-skill:// resources, as a tool, for
 * clients that do not surface MCP resources or prompts to the model.
 */
export function registerGetRevitGuideTool(server: McpServer, docs: GuidanceDoc[] = loadGuidance()) {
  const topics = docs.map((d) => d.name);
  server.tool(
    "get_revit_guide",
    "Read the modelling guide before creating, retyping or deleting elements. Returns how the create tools behave (levels picked by nearest elevation, silent type fallback, ignored size fields, partial batches), the units of every tool, and step-by-step Skills for setting up levels and grids, modelling walls/floors/roofs and placing doors/windows. Call with no topic for the list." +
      (topics.length ? ` Topics: ${topics.join(", ")}.` : ""),
    {
      topic: z
        .string()
        .optional()
        .describe("Guide or Skill name, e.g. 'modelling'. Omit to list the topics."),
    },
    publicReadAnnotations,
    async ({ topic }) => {
      if (!topic) {
        return { content: [{ type: "text" as const, text: renderIndex(docs) }] };
      }
      const doc = docs.find((d) => d.name === topic);
      if (!doc) {
        return {
          isError: true,
          content: [{ type: "text" as const, text: `Unknown topic '${topic}'.\n\n${renderIndex(docs)}` }],
        };
      }
      return { content: [{ type: "text" as const, text: renderDoc(doc) }] };
    }
  );
}
