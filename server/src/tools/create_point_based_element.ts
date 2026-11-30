import { z } from "zod";
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { withRevitConnection } from "../utils/ConnectionManager.js";

export function registerCreatePointBasedElementTool(server: McpServer) {
  server.tool(
    "create_point_based_element",
    "Place doors, windows, furniture or other point-based families in Revit, in millimetres. Size comes from the type (width/height/depth are ignored). Doors and windows need a host wall: pass hostWallId and put locationPoint on the wall centreline; for them baseOffset is the SILL HEIGHT (0 for doors) and rotation is ignored. Read the guide first: get_revit_guide topic 'modelling'. Returns the created ids and warnings; each element is its own transaction, so on an error earlier items stay and later ones are skipped. Compare the ids returned with the count requested and read every warning; 'Successfully created 0 element(s)' is a failure.",
    {
      data: z
        .array(
          z.object({
            name: z
              .string()
              .describe("Description of the element (e.g., door, window)"),
            typeId: z
              .number()
              .optional()
              .describe("Type id from get_available_family_types. Always pass it: if missing or wrong, the tool silently uses the first active type in the category it finds (a wrong id adds a 'Defaulted to' warning)."),
            locationPoint: z
              .object({
                x: z.number().describe("X in mm (internal coordinates)"),
                y: z.number().describe("Y in mm (internal coordinates)"),
                z: z.number().describe("Z in mm, usually the level's elevation"),
              })
              .describe(
                "The position coordinates where the element will be placed"
              ),
            width: z.number().describe("Ignored: the type sets the size. Pass the type's width for your own records."),
            depth: z.number().optional().describe("Ignored: the type sets the size."),
            height: z.number().describe("Ignored: the type sets the size."),
            baseLevel: z.number().describe("Elevation in mm of an EXISTING level (copy it from your level lookup). The tool attaches the element to the level NEAREST this value and turns any difference into an offset, so a wrong number silently picks the wrong level."),
            baseOffset: z.number().describe("Offset in mm from that level. For doors and windows this becomes the sill height: 0 for doors."),
            rotation: z
              .number()
              .optional()
              .describe("Rotation in degrees about the vertical axis. Ignored for doors and windows."),
            hostWallId: z
              .number()
              .optional()
              .describe(
                "The wall to host a door/window. Pass it. Without it the tool looks for a wall on the same base level " +
                "whose thickness contains the point (5 mm tolerance) and may fall back to another nearby host."
              ),
            facingFlipped: z
              .boolean()
              .optional()
              .default(false)
              .describe(
                "Whether to flip the facing direction of the door/window. " +
                "When true, the element faces the opposite side of the wall."
              ),
          })
        )
        .describe("Array of point-based elements to create"),
    },
    async (args, extra) => {
      const params = args;

      try {
        const response = await withRevitConnection(async (revitClient) => {
          return await revitClient.sendCommand(
            "create_point_based_element",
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
              text: `Create point-based element failed: ${
                error instanceof Error ? error.message : String(error)
              }`,
            },
          ],
        };
      }
    }
  );
}
