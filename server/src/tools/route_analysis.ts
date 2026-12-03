import { z } from "zod";
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { withRevitConnection } from "../utils/ConnectionManager.js";
import { publicReadAnnotations } from "./mcpAnnotations.js";

export type RouteAnalysisSender = (
  command: string,
  params: Record<string, unknown>
) => Promise<unknown>;

const defaultSend: RouteAnalysisSender = (command, params) =>
  withRevitConnection((client) => client.sendCommand(command, params));

const pointMmSchema = z
  .object({
    x: z.number().describe("X coordinate in millimeters (Revit internal coordinates)."),
    y: z.number().describe("Y coordinate in millimeters (Revit internal coordinates)."),
    z: z
      .number()
      .optional()
      .describe("Optional Z coordinate in millimeters; defaults to the floor plan view's level elevation."),
  })
  .describe("2D/3D point in millimeters.");

const viewTargetFields = {
  viewId: z
    .number()
    .int()
    .optional()
    .describe("Floor Plan view element ID. Defaults to the active view if it is a Floor Plan."),
  levelId: z
    .number()
    .int()
    .optional()
    .describe("Optional Level element ID used to resolve a Floor Plan view when viewId is omitted."),
  levelName: z
    .string()
    .optional()
    .describe("Optional level name (exact or partial, e.g. '1/F') used to resolve a Floor Plan view when viewId is omitted."),
};

const dryRunField = z
  .boolean()
  .optional()
  .describe("When true, validate/calculate inside a Revit transaction and roll back without modifying the model.");

const includePointsField = z
  .boolean()
  .optional()
  .describe("Include ordered polyline vertices (pointsMm) for each path. Defaults to true.");

function registerTool(
  server: McpServer,
  send: RouteAnalysisSender,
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

export function registerRouteAnalysisTools(
  server: McpServer,
  send: RouteAnalysisSender = defaultSend
) {
  registerTool(
    server,
    send,
    "get_route_analysis_settings",
    "Read Revit RouteAnalysisSettings for the open document (analysis zone bottom/top offsets in mm, minimum length, ignoreImports, ignored & excluded categories) and optional Reveal Obstacles state for a floor plan view.",
    {
      ...viewTargetFields,
    },
    true
  );

  registerTool(
    server,
    send,
    "set_route_analysis_settings",
    "Update Revit RouteAnalysisSettings (analysis zone offsets in mm, ignoreImports, ignored categories by ID or BuiltInCategory/display name, and optional Reveal Obstacles mode). Supports dryRun.",
    {
      analysisZoneBottomOffsetMm: z
        .number()
        .optional()
        .describe("Bottom offset of the route analysis zone above the view level, in millimeters."),
      analysisZoneTopOffsetMm: z
        .number()
        .optional()
        .describe("Top offset of the route analysis zone above the view level, in millimeters."),
      ignoreImports: z
        .boolean()
        .optional()
        .describe("Whether CAD/DWG imports are ignored during path of travel calculations."),
      enableIgnoredCategoryIds: z
        .boolean()
        .optional()
        .describe("Enable or disable ignoring the configured category list."),
      ignoredCategoryIds: z
        .array(z.number().int())
        .optional()
        .describe("Category ElementIds to ignore during route calculations (replaces current ignored set)."),
      ignoredCategoryNames: z
        .array(z.string())
        .optional()
        .describe("Category names or BuiltInCategory enum names to ignore (e.g. ['OST_Furniture', 'OST_Casework'] or ['Furniture'])."),
      revealObstaclesMode: z
        .boolean()
        .optional()
        .describe("Optionally turn Reveal Obstacles Mode on/off for the target floor plan view."),
      ...viewTargetFields,
      dryRun: dryRunField,
    }
  );

  registerTool(
    server,
    send,
    "get_paths_of_travel",
    "List existing PathOfTravel elements in the Revit document, optionally filtered by viewId, levelId, or elementIds. Returns lengths (mm & m), travel time, fromRoom/toRoom, waypoints, and polyline vertices.",
    {
      viewId: z.number().int().optional().describe("Filter PathOfTravel elements owned by this view ID."),
      levelId: z.number().int().optional().describe("Filter PathOfTravel elements on this level ID."),
      elementIds: z
        .array(z.number().int())
        .optional()
        .describe("Optional specific PathOfTravel element IDs to inspect."),
      includePoints: includePointsField,
      limit: z.number().int().positive().optional().describe("Maximum rows to return. Defaults to 200."),
    },
    true
  );

  registerTool(
    server,
    send,
    "create_path_of_travel",
    "Create PathOfTravel element(s) in a Floor Plan view using Revit's native solver. Supports mode='single' (start+end), 'multiple' (1-to-1 paired starts[] & ends[]), or 'mapped' (all starts × all ends). Coordinates in millimeters. Use dryRun=true to calculate without mutating the model.",
    {
      ...viewTargetFields,
      mode: z
        .enum(["single", "multiple", "mapped"])
        .optional()
        .describe("Creation mode: 'single' (default for 1 pair), 'multiple' (1-to-1 paired arrays), or 'mapped' (Cartesian product of starts × ends)."),
      start: pointMmSchema.optional().describe("Single start point in mm (when mode='single')."),
      end: pointMmSchema.optional().describe("Single end point in mm (when mode='single')."),
      starts: z.array(pointMmSchema).optional().describe("Array of start points in mm (for 'multiple' or 'mapped')."),
      ends: z.array(pointMmSchema).optional().describe("Array of end points in mm (for 'multiple' or 'mapped')."),
      lineStyleId: z.number().int().optional().describe("Optional GraphicsStyle element ID for the path line style."),
      lineStyleName: z.string().optional().describe("Optional line style name (e.g. '<Path of Travel Lines>')."),
      includePoints: includePointsField,
      dryRun: dryRunField,
    }
  );

  registerTool(
    server,
    send,
    "find_shortest_paths",
    "Compute shortest walkable paths in a Floor Plan view using Revit's native PathOfTravel.FindShortestPaths / FindStartsOfLongestPathsFromRooms solvers. Supply exit destinations as destinationPoints (mm) and/or destinationDoorIds. Read-only by default (createPaths=false); set createPaths=true to place PathOfTravel elements. After running, display the computed routes in the Agent Canvas via canvas_show_result using subjects[].paths (convert pointsMm ÷ 1000 to metres).",
    {
      ...viewTargetFields,
      destinationPoints: z
        .array(pointMmSchema)
        .optional()
        .describe("Destination/exit coordinates in millimeters."),
      destinationDoorIds: z
        .array(z.number().int())
        .optional()
        .describe("Optional exit door (or element) IDs whose locations will be resolved automatically as destinations."),
      startPoints: z
        .array(pointMmSchema)
        .optional()
        .describe("Optional explicit start points in millimeters. Omit to auto-find starts from rooms via fromRoomsMode."),
      fromRoomsMode: z
        .enum(["longest", "all_rooms"])
        .optional()
        .describe("When startPoints is omitted: 'longest' uses Revit's FindStartsOfLongestPathsFromRooms (default); 'all_rooms' samples the remotest corner of every placed room on the view's level."),
      roomIds: z
        .array(z.number().int())
        .optional()
        .describe("Optional Room element IDs to limit analysis when fromRoomsMode='all_rooms'."),
      maxDistanceMm: z
        .number()
        .positive()
        .optional()
        .describe("Optional maximum allowed travel distance in millimeters (e.g. 30000 or 36000) to flag exceeding routes."),
      createPaths: z
        .boolean()
        .optional()
        .describe("When true, materialize PathOfTravel elements in the Floor Plan view (default false = pure read-only calculation)."),
      lineStyleId: z.number().int().optional().describe("Optional line style ID when createPaths=true."),
      lineStyleName: z.string().optional().describe("Optional line style name when createPaths=true."),
      includePoints: includePointsField,
      dryRun: dryRunField,
    }
  );

  registerTool(
    server,
    send,
    "update_paths_of_travel",
    "Recalculate existing PathOfTravel elements via PathOfTravel.UpdateMultiple after geometry changes, or move a single path's start/end point or change lineStyle. Omit elementIds to update all paths in viewId or the whole document.",
    {
      elementId: z.number().int().optional().describe("Single PathOfTravel element ID to update (required if moving start or end)."),
      elementIds: z
        .array(z.number().int())
        .optional()
        .describe("Array of PathOfTravel element IDs to update. Omit to update all in viewId or document."),
      viewId: z.number().int().optional().describe("Optional view ID filter when elementIds is omitted."),
      start: pointMmSchema.optional().describe("Optional new start point in mm (single elementId only)."),
      end: pointMmSchema.optional().describe("Optional new end point in mm (single elementId only)."),
      lineStyleId: z.number().int().optional().describe("Optional new GraphicsStyle line style ID."),
      lineStyleName: z.string().optional().describe("Optional new line style name."),
      includePoints: includePointsField,
      dryRun: dryRunField,
    }
  );

  registerTool(
    server,
    send,
    "modify_path_of_travel_waypoints",
    "Get, insert, move ('set'), or remove intermediate waypoints on an existing PathOfTravel element and recalculate its route.",
    {
      elementId: z.number().int().describe("Target PathOfTravel element ID."),
      action: z
        .enum(["get", "insert", "set", "remove"])
        .describe("Waypoint operation: 'get', 'insert', 'set', or 'remove'."),
      waypoint: pointMmSchema
        .optional()
        .describe("Waypoint coordinates in millimeters (required for 'insert' and 'set')."),
      index: z
        .number()
        .int()
        .min(0)
        .optional()
        .describe("0-based waypoint index (required for 'set' and 'remove'; optional append index for 'insert')."),
      includePoints: includePointsField,
      dryRun: dryRunField,
    }
  );

  registerTool(
    server,
    send,
    "set_reveal_obstacles_mode",
    "Query or toggle Revit's Reveal Obstacles Mode (PathOfTravel.IsInRevealObstaclesMode / SetRevealObstaclesMode) on a Floor Plan view to visually highlight elements treated as route obstacles.",
    {
      ...viewTargetFields,
      enabled: z
        .boolean()
        .optional()
        .describe("Set true to turn Reveal Obstacles Mode ON, false to turn it OFF, or omit to query current state."),
    }
  );
}
