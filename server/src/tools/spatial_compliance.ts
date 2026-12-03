import { z } from "zod";
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { withRevitConnection } from "../utils/ConnectionManager.js";
import { publicReadAnnotations } from "./mcpAnnotations.js";

export type SpatialComplianceSender = (
  command: string,
  params: Record<string, unknown>
) => Promise<unknown>;

const defaultSend: SpatialComplianceSender = (command, params) =>
  withRevitConnection((client) => client.sendCommand(command, params));

const colorSchema = z
  .union([
    z.tuple([z.number().int().min(0).max(255), z.number().int().min(0).max(255), z.number().int().min(0).max(255)]),
    z.string().describe("Hex RGB string such as '#2ea043' or 'dc2626'."),
  ])
  .describe("RGB color tuple [r,g,b] or hex string '#RRGGBB'.");

const samplePointSchema = z
  .object({
    x: z.number().describe("X coordinate in millimeters."),
    y: z.number().describe("Y coordinate in millimeters."),
    z: z.number().optional().describe("Optional Z coordinate in millimeters (defaults to view level + 500 mm)."),
    value: z.number().describe("Numeric compliance metric at this point (e.g. travel distance in m, clearance in mm, or 0/1 pass-fail score)."),
  })
  .describe("3D/2D sample point in mm with a scalar analysis value.");

function registerTool(
  server: McpServer,
  send: SpatialComplianceSender,
  name: string,
  description: string,
  schema: Record<string, z.ZodTypeAny>,
  readOnly = false
) {
  const handler = async (args: Record<string, unknown>) => {
    try {
      const response = await send(name, args);
      return {
        content: [{ type: "text" as const, text: JSON.stringify(response, null, 2) }],
      };
    } catch (error) {
      const message = error instanceof Error ? error.message : String(error);
      return {
        isError: true,
        content: [{ type: "text" as const, text: `${name} failed: ${message}` }],
      };
    }
  };

  if (readOnly) {
    server.tool(name, description, schema, publicReadAnnotations, handler);
  } else {
    server.tool(name, description, schema, handler);
  }
}

export function registerSpatialComplianceTools(
  server: McpServer,
  send: SpatialComplianceSender = defaultSend
) {
  registerTool(
    server,
    send,
    "get_spatial_boundaries",
    "Extract Room and/or Space (SpatialElement) boundary loops, bounding elements (walls, curtain walls, separation lines, linked elements), areas, perimeters, volumes, and compliance parameters via SpatialElement.GetBoundarySegments. Visualize exact room polygons in the Agent Canvas via canvas_show_result using subjects[].polygons (vertices ÷ 1000 to metres).",
    {
      kind: z
        .enum(["room", "space", "all"])
        .optional()
        .describe("Spatial element kind: 'room' (default), 'space', or 'all'."),
      levelId: z.number().int().optional().describe("Filter by Level element ID."),
      levelName: z.string().optional().describe("Filter by level name (exact or partial, e.g. '1/F')."),
      elementIds: z.array(z.number().int()).optional().describe("Optional specific Room/Space element IDs."),
      nameContains: z.string().optional().describe("Optional case-insensitive room/space name substring filter."),
      placedOnly: z.boolean().optional().describe("Exclude unplaced/zero-area elements. Defaults to true."),
      boundaryLocation: z
        .enum(["finish", "center", "coreBoundary", "coreCenter"])
        .optional()
        .describe("SpatialElementBoundaryLocation option. Defaults to 'finish'."),
      parameterNames: z
        .array(z.string())
        .optional()
        .describe("Optional parameter names to read from each room/space. Omit for standard compliance parameters."),
      includeSegments: z
        .boolean()
        .optional()
        .describe("Include per-segment boundary host element IDs, categories, and lengths. Defaults to true."),
      includeVertices: z
        .boolean()
        .optional()
        .describe("Include ordered loop vertices in millimeters. Defaults to true."),
      limit: z.number().int().positive().optional().describe("Maximum elements to return. Defaults to 200."),
    },
    true
  );

  registerTool(
    server,
    send,
    "build_spatial_adjacency_graph",
    "Build a Room-to-Door and Room-to-Room connectivity graph for code compliance checking (egress, fire compartments, inner rooms). Matches doors via FromRoom/ToRoom plus geometric ±Facing probing (handles curtain-wall doors), reads clear/MOE door widths & swing directions, detects shared walls, zero-door rooms, single-door rooms, inner rooms, and optional exit door separation. Visualize connectivity in the Agent Canvas via canvas_show_result using subjects[].links and subjects[].clearances.",
    {
      levelId: z.number().int().optional().describe("Filter graph to a specific Level element ID."),
      levelName: z.string().optional().describe("Filter graph by level name (exact or partial, e.g. '1/F')."),
      elementIds: z.array(z.number().int()).optional().describe("Optional subset of Room element IDs."),
      includeSharedWalls: z
        .boolean()
        .optional()
        .describe("Include Room-to-Room shared boundary/wall adjacency edges via BoundarySegment.ElementId. Defaults to true."),
      minExitSeparationMm: z
        .number()
        .positive()
        .optional()
        .describe("Optional minimum straight-line separation between a room's exit doors in mm (e.g. 6000) to flag under-separated exits."),
    },
    true
  );

  registerTool(
    server,
    send,
    "measure_element_clearance",
    "Measure exact 3D Solid/Face clearances, vertical headroom ('above'/'below'), horizontal clear widths ('horizontal'), and solid intersections between source elements and target elements/categories. Uses fast BoundingBoxXYZ broad-phase filtering refined with exact Solid/Face geometry. Visualize pinch points in the Agent Canvas via canvas_show_result using subjects[].clearances (from=sourcePointMm÷1000, to=targetPointMm÷1000, absoluteZ=true).",
    {
      sourceElementIds: z
        .array(z.number().int())
        .min(1)
        .describe("Source element IDs to measure clearance from (e.g. stair runs, landings, doors, corridors, equipment)."),
      targetElementIds: z
        .array(z.number().int())
        .optional()
        .describe("Explicit target element IDs to check against."),
      targetCategories: z
        .array(z.string())
        .optional()
        .describe("Target BuiltInCategory names or display names (e.g. ['OST_StructuralFraming', 'OST_Floors', 'OST_StructuralColumns', 'OST_Walls'])."),
      direction: z
        .enum(["any", "above", "below", "horizontal"])
        .optional()
        .describe("Clearance direction: 'any' (3D Euclidean, default), 'above' (headroom clearance), 'below', or 'horizontal' (clear width/separation)."),
      searchRadiusMm: z
        .number()
        .positive()
        .optional()
        .describe("Broad-phase search radius in millimeters. Defaults to 3000 mm."),
      minClearanceMm: z
        .number()
        .nonnegative()
        .optional()
        .describe("Optional code threshold in mm (e.g. 2000 for stair headroom, 1050 for corridor clear width) to flag failures."),
      limitPerSource: z
        .number()
        .int()
        .positive()
        .optional()
        .describe("Maximum closest target hits to return per source element. Defaults to 5."),
    },
    true
  );

  registerTool(
    server,
    send,
    "show_analysis_visualization",
    "Render a native Revit AVF compliance heat map or violation marker overlay in a Floor Plan or 3D view using SpatialFieldManager, AnalysisResultSchema, and AnalysisDisplayStyle. Runs inside a Transaction and supports dryRun. Mirror the same heat map in the Agent Canvas via canvas_show_result using spec.heatmap.",
    {
      viewId: z.number().int().optional().describe("Target Revit view ID. Defaults to the active view."),
      levelId: z.number().int().optional().describe("Optional Level ID to resolve a Floor Plan view when viewId is omitted."),
      levelName: z.string().optional().describe("Optional level name (e.g. '1/F') to resolve a Floor Plan view."),
      name: z.string().optional().describe("Analysis result schema name shown in legend. Defaults to 'MCP Compliance Analysis'."),
      description: z.string().optional().describe("Legend description for the analysis overlay."),
      unit: z.string().optional().describe("Unit label for values (e.g. 'm', 'mm', '%', 'score'). Defaults to 'm'."),
      mode: z
        .enum(["markers", "surface"])
        .optional()
        .describe("Display style: 'markers' (colored circles + numeric labels, works in any view, default) or 'surface' (colored face heat map when faceElementIds are provided)."),
      styleName: z.string().optional().describe("Optional AnalysisDisplayStyle name to create or reuse."),
      points: z
        .array(samplePointSchema)
        .min(1)
        .describe("Sample points in millimeters with numeric compliance values."),
      faceElementIds: z
        .array(z.number().int())
        .optional()
        .describe("Optional floor/landing/run element IDs onto whose top planar faces the heat map is projected when mode='surface'."),
      minColor: colorSchema.optional().describe("Color for minimum value (default green '#2ea043')."),
      midColor: colorSchema.optional().describe("Color for middle value (default amber '#f59e0b')."),
      maxColor: colorSchema.optional().describe("Color for maximum value (default red '#dc2626')."),
      showLegend: z.boolean().optional().describe("Show the AVF legend in the view. Defaults to true."),
      clearExisting: z.boolean().optional().describe("Clear prior AVF results in the view before writing. Defaults to true."),
      dryRun: z
        .boolean()
        .optional()
        .describe("When true, validate AVF creation inside a Transaction and roll back without modifying the view."),
    }
  );

  registerTool(
    server,
    send,
    "clear_analysis_visualization",
    "Clear Revit AVF SpatialFieldManager compliance overlays from a specific view, the active view, or all views in the document.",
    {
      viewId: z.number().int().optional().describe("Target view ID. Omit to clear the active view (unless allViews=true)."),
      allViews: z.boolean().optional().describe("When true, clear AVF results from every non-template view in the document."),
      resetDisplayStyle: z
        .boolean()
        .optional()
        .describe("Also reset each cleared view's AnalysisDisplayStyleId to None. Defaults to false."),
    }
  );
}
