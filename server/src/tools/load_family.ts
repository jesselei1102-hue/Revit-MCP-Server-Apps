import { z } from "zod";
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { withRevitConnection } from "../utils/ConnectionManager.js";

export function registerLoadFamilyTool(server: McpServer) {
  server.tool(
    "load_family",
    "Load one or more local Revit family files (.rfa) into the active document. This is the API equivalent of Insert → Load Family — NOT Load Autodesk Family (cloud). Pass absolute Windows paths. After a successful load, use the returned type ids with create_point_based_element / create_line_based_element / create_surface_based_element, or confirm with get_available_family_types. If the family is already in the project and the file differs, set overwriteExisting=true or the load returns false.",
    {
      data: z
        .array(
          z.object({
            filePath: z
              .string()
              .describe(
                "Absolute local path to a .rfa file, e.g. C:\\\\ProgramData\\\\Autodesk\\\\RVT 2027\\\\Libraries\\\\...\\\\Chair.rfa. Cloud / Autodesk Family URLs are not supported."
              ),
            symbolName: z
              .string()
              .optional()
              .describe(
                "Optional. Load only this type/symbol (or Type Catalog type name) instead of every type in the family."
              ),
            overwriteExisting: z
              .boolean()
              .optional()
              .default(false)
              .describe(
                "If the family is already loaded and the file changed: true overwrites the project family and parameter values; false leaves the project family alone (LoadFamily returns false)."
              ),
          })
        )
        .min(1)
        .describe("Family files to load"),
    },
    async (args) => {
      try {
        const response = await withRevitConnection(async (revitClient) => {
          return await revitClient.sendCommand("load_family", {
            data: args.data,
          });
        });

        return {
          content: [
            {
              type: "text" as const,
              text: JSON.stringify(response, null, 2),
            },
          ],
        };
      } catch (error) {
        return {
          content: [
            {
              type: "text" as const,
              text: `Load family failed: ${
                error instanceof Error ? error.message : String(error)
              }`,
            },
          ],
        };
      }
    }
  );
}
