#!/usr/bin/env node
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { StdioServerTransport } from "@modelcontextprotocol/sdk/server/stdio.js";
import { registerCheckTools } from "./checks/tools.js";
import { registerGuidance } from "./guidance/register.js";
import { registerMcpApp } from "./mcpApp.js";
import { registerTools } from "./tools/register.js";

const server = new McpServer(
  {
    name: "mcp-server-for-revit",
    version: "1.0.0",
  },
  {
    instructions: [
      "Revit modelling: before creating, retyping or deleting elements, read the modelling guide (get_revit_guide topic 'modelling', or resource revit-guide://modelling). Workflows are prompts/Skills: revit-session-bootstrap, revit-project-setup, revit-building-shell, revit-place-openings.",
      "Every write: confirm the model (get_current_view_info), look up levels (query_model OST_Levels + get_element_data Elevation) and types (get_available_family_types) first, pass typeId on every create, pass an existing level's exact elevation as baseLevel (the create tools attach to the NEAREST level), preview larger or ambiguous changes and wait for the user's yes, then read the result: compare the ids returned with the count requested, read every warning, re-query to verify. Create tools take millimetres; query_model and bounding boxes use feet. Batches are not atomic: re-query before retrying. Never delete or change elements the user did not name.",
      "Show answers in the model with canvas_show_result (Result Spec revit-result/1; pick the layout per question). Tool-first: call dedicated Revit tools before send_code_to_revit. Query with query_model/get_element_data/get_current_view_elements/get_selected_elements/ai_element_filter. Mutate with operate_element. Create with create_grid/create_level/create_room/create_*_based_element/create_dimensions. Load local .rfa with load_family (absolute path; not Autodesk cloud). Views with open_view/zoom_to_elements/select_elements/export_views. Agent Canvas: panel_show_geometry, panel_set_analysis, panel_set_annotations (3D measures), panel_show_report, panel_set_view, panel_fit, panel_clear, panel_status, panel_capture, panel_pick. MEP tools cover pipes, ducts, cable trays, and fittings (millimeters). send_code_to_revit is last resort only when no dedicated tool covers the API, and it is disabled unless the user enabled it in the plugin's security.json.",
    ].join("\n\n"),
  }
);

async function main() {
  await registerTools(server);
  await registerMcpApp(server);
  await registerCheckTools(server);
  registerGuidance(server);

  const transport = new StdioServerTransport();
  await server.connect(transport);
  console.error("Revit MCP Server start success");
}

main().catch((error) => {
  console.error("Error starting Revit MCP Server:", error);
  process.exit(1);
});
