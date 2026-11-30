import { z } from "zod";
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { withRevitConnection } from "../utils/ConnectionManager.js";

export function registerCreateSurfaceBasedElementTool(server: McpServer) {
  server.tool(
    "create_surface_based_element",
    "Create floors, roofs or ceilings in Revit from a closed boundary, in millimetres. Thickness comes from the type. Roofs are created flat (no slopes). Ceilings need Revit 2022+. No holes. Read the guide first: get_revit_guide topic 'modelling'. Returns the created ids and warnings; each element is its own transaction, so on an error earlier items stay and later ones are skipped. Compare the ids returned with the count requested and read every warning; 'Successfully created 0 element(s)' is a failure.",
    {
      data: z
        .array(
          z.object({
            name: z
              .string()
              .describe("Description of the element (e.g., floor, ceiling)"),
            category: z
              .enum(["OST_Floors", "OST_Ceilings", "OST_Roofs"])
              .optional()
              .describe("The Revit built-in category for the element. Use OST_Floors for floors, OST_Ceilings for ceilings, OST_Roofs for roofs. If not specified, will be determined from typeId."),
            typeId: z
              .number()
              .optional()
              .describe("Type id from get_available_family_types. Always pass it: if missing or wrong, the tool silently uses the first type of that category it finds (a wrong id adds a 'Defaulted to' warning)."),
            boundary: z
              .object({
                outerLoop: z
                  .array(
                    z.object({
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
                  )
                  .min(3)
                  .describe("Closed loop of lines in order: each line starts where the previous one ends, and the last ends at the first start point. Coordinates in mm."),
              })
              .describe("Boundary definition with outer loop"),
            thickness: z.number().describe("Ignored: the type sets thickness. Pick a typeId with the thickness you need."),
            baseLevel: z.number().describe("Elevation in mm of an EXISTING level (copy it from your level lookup). The tool attaches the element to the level NEAREST this value and turns any difference into an offset, so a wrong number silently picks the wrong level."),
            baseOffset: z.number().describe("Offset in mm from that level (usually 0)"),
          })
        )
        .describe("Array of surface-based elements to create"),
    },
    async (args, extra) => {
      const params = args;
      try {
        const response = await withRevitConnection(async (revitClient) => {
          return await revitClient.sendCommand(
            "create_surface_based_element",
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
              text: `Create surface-based element failed: ${
                error instanceof Error ? error.message : String(error)
              }`,
            },
          ],
        };
      }
    }
  );
}
