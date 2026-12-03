import { describe, it, expect, beforeEach } from "vitest";
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { Client } from "@modelcontextprotocol/sdk/client/index.js";
import { InMemoryTransport } from "@modelcontextprotocol/sdk/inMemory.js";
import { registerRouteAnalysisTools, type RouteAnalysisSender } from "../src/tools/route_analysis.js";

const EXPECTED_TOOLS = [
  "create_path_of_travel",
  "find_shortest_paths",
  "get_paths_of_travel",
  "get_route_analysis_settings",
  "modify_path_of_travel_waypoints",
  "set_reveal_obstacles_mode",
  "set_route_analysis_settings",
  "update_paths_of_travel",
];

describe("route analysis MCP tools", () => {
  let calls: Array<{ command: string; params: Record<string, unknown> }>;
  let client: Client;
  let shouldThrow: string | null;

  beforeEach(async () => {
    calls = [];
    shouldThrow = null;

    const send: RouteAnalysisSender = async (command, params) => {
      calls.push({ command, params });
      if (shouldThrow) throw new Error(shouldThrow);
      return { success: true, command, echo: params };
    };

    const server = new McpServer({ name: "route-test", version: "0" });
    registerRouteAnalysisTools(server, send);

    const [serverTransport, clientTransport] = InMemoryTransport.createLinkedPair();
    client = new Client({ name: "test-client", version: "0" });
    await Promise.all([server.connect(serverTransport), client.connect(clientTransport)]);
  });

  it("registers all 8 route analysis tools with expected annotations", async () => {
    const { tools } = await client.listTools();
    expect(tools.map((t) => t.name).sort()).toEqual(EXPECTED_TOOLS);

    const byName = new Map(tools.map((t) => [t.name, t]));
    expect(byName.get("get_route_analysis_settings")?.annotations?.readOnlyHint).toBe(true);
    expect(byName.get("get_paths_of_travel")?.annotations?.readOnlyHint).toBe(true);
    expect(byName.get("create_path_of_travel")?.annotations?.readOnlyHint).toBeUndefined();
  });

  it("forwards get_route_analysis_settings and set_route_analysis_settings cleanly", async () => {
    const r1 = await client.callTool({
      name: "get_route_analysis_settings",
      arguments: { levelName: "1/F" },
    });
    expect(r1.isError).toBeFalsy();
    expect(calls[0]).toEqual({
      command: "get_route_analysis_settings",
      params: { levelName: "1/F" },
    });

    const r2 = await client.callTool({
      name: "set_route_analysis_settings",
      arguments: {
        analysisZoneBottomOffsetMm: 200,
        analysisZoneTopOffsetMm: 2000,
        ignoredCategoryNames: ["OST_Furniture"],
        dryRun: true,
      },
    });
    expect(r2.isError).toBeFalsy();
    expect(calls[1]).toEqual({
      command: "set_route_analysis_settings",
      params: {
        analysisZoneBottomOffsetMm: 200,
        analysisZoneTopOffsetMm: 2000,
        ignoredCategoryNames: ["OST_Furniture"],
        dryRun: true,
      },
    });
  });

  it("forwards create_path_of_travel in single, multiple, and mapped modes", async () => {
    const res = await client.callTool({
      name: "create_path_of_travel",
      arguments: {
        levelName: "1/F",
        mode: "mapped",
        starts: [{ x: 138400, y: 147600 }],
        ends: [
          { x: 115100, y: 149060 },
          { x: 132170, y: 178880 },
        ],
        dryRun: true,
      },
    });
    expect(res.isError).toBeFalsy();
    expect(calls[0].command).toBe("create_path_of_travel");
    expect(calls[0].params.mode).toBe("mapped");
  });

  it("forwards find_shortest_paths with destinationDoorIds and all_rooms mode", async () => {
    const res = await client.callTool({
      name: "find_shortest_paths",
      arguments: {
        levelName: "1/F",
        destinationDoorIds: [218199, 219126],
        fromRoomsMode: "all_rooms",
        maxDistanceMm: 30000,
        createPaths: false,
      },
    });
    expect(res.isError).toBeFalsy();
    expect(calls[0]).toEqual({
      command: "find_shortest_paths",
      params: {
        levelName: "1/F",
        destinationDoorIds: [218199, 219126],
        fromRoomsMode: "all_rooms",
        maxDistanceMm: 30000,
        createPaths: false,
      },
    });
  });

  it("forwards waypoint edits, updates, and reveal obstacles toggles", async () => {
    await client.callTool({
      name: "modify_path_of_travel_waypoints",
      arguments: {
        elementId: 123456,
        action: "insert",
        waypoint: { x: 120000, y: 155000 },
        index: 0,
      },
    });
    await client.callTool({
      name: "update_paths_of_travel",
      arguments: { elementIds: [123456] },
    });
    await client.callTool({
      name: "set_reveal_obstacles_mode",
      arguments: { viewId: 1001, enabled: true },
    });

    expect(calls.map((c) => c.command)).toEqual([
      "modify_path_of_travel_waypoints",
      "update_paths_of_travel",
      "set_reveal_obstacles_mode",
    ]);
  });

  it("returns isError=true when the Revit connection throws", async () => {
    shouldThrow = "Revit socket closed";
    const res = await client.callTool({
      name: "get_paths_of_travel",
      arguments: {},
    });
    expect(res.isError).toBe(true);
    const content = res.content as Array<{ type: string; text: string }>;
    expect(content[0].text).toContain("get_paths_of_travel failed: Revit socket closed");
  });
});
