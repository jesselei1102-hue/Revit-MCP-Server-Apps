import { z } from "zod";
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { withRevitConnection } from "../utils/ConnectionManager.js";

export function registerCreateLineBasedElementTool(server: McpServer) {
  server.tool(
    "create_line_based_element",
    "Create walls (OST_Walls) or line-based families such as beams (OST_StructuralFraming) in Revit, in millimetres. Walls get a fixed unconnected height (no top constraint), are non-structural, and take their thickness from the type. Use create_duct/create_pipe for MEP: ducts made here always use the Supply Air system. Read the guide first: get_revit_guide topic 'modelling'. Returns the created ids and warnings; each element is its own transaction, so on an error earlier items stay and later ones are skipped. Compare the ids returned with the count requested and read every warning; 'Successfully created 0 element(s)' is a failure.",
    {
      data: z
        .array(
          z.object({
            category: z
              .string()
              .describe("Revit built-in category (e.g., OST_Walls, OST_StructuralFraming, OST_DuctCurves)"),
            typeId: z
              .number()
              .optional()
              .describe("Type id from get_available_family_types. Always pass it: if missing or wrong, the tool silently uses the first type of that category it finds (a wrong id adds a 'Defaulted to' warning)."),
            locationLine: z
              .object({
                p0: z.object({
                  x: z.number().describe("X coordinate of start point"),
                  y: z.number().describe("Y coordinate of start point"),
                  z: z.number().describe("Z coordinate of start point"),
                }),
                p1: z.object({
                  x: z.number().describe("X coordinate of end point"),
                  y: z.number().describe("Y coordinate of end point"),
                  z: z.number().describe("Z coordinate of end point"),
                }),
              })
              .describe("The line defining the element's location"),
            thickness: z
              .number()
              .describe(
                "Ignored for walls and families: the type sets thickness. Pick a typeId with the thickness you need."
              ),
            height: z
              .number()
              .describe("Height in mm (walls: unconnected height from base level + baseOffset)"),
            baseLevel: z.number().describe("Elevation in mm of an EXISTING level (copy it from your level lookup). The tool attaches the element to the level NEAREST this value and turns any difference into an offset, so a wrong number silently picks the wrong level."),
            baseOffset: z.number().describe("Offset in mm from that level (usually 0)"),
          })
        )
        .describe("Array of line-based elements to create"),
    },
    async (args, extra) => {
      const params = args;

      try {
        const response = await withRevitConnection(async (revitClient) => {
          return await revitClient.sendCommand(
            "create_line_based_element",
            params
          );
        });

        return {
          content: [
            {
              type: "text",
              text: JSON.stringify(response, null, 2),
            },
          ],
        };
      } catch (error) {
        return {
          content: [
            {
              type: "text",
              text: `Create line-based element failed: ${
                error instanceof Error ? error.message : String(error)
              }`,
            },
          ],
        };
      }
    }
  );
}
