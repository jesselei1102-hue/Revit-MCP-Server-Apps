import { describe, it, expect, beforeEach } from "vitest";
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { Client } from "@modelcontextprotocol/sdk/client/index.js";
import { InMemoryTransport } from "@modelcontextprotocol/sdk/inMemory.js";
import {
  registerSpatialComplianceTools,
  type SpatialComplianceSender,
} from "../src/tools/spatial_compliance.js";

const EXPECTED_TOOLS = [
  "build_spatial_adjacency_graph",
  "clear_analysis_visualization",
  "get_spatial_boundaries",
  "measure_element_clearance",
  "show_analysis_visualization",
];

describe("spatial compliance & AVF MCP tools", () => {
  let calls: Array<{ command: string; params: Record<string, unknown> }>;
  let client: Client;
  let shouldThrow: string | null;

  beforeEach(async () => {
    calls = [];
    shouldThrow = null;

    const send: SpatialComplianceSender = async (command, params) => {
      calls.push({ command, params });
      if (shouldThrow) throw new Error(shouldThrow);
      return { success: true, command, echo: params };
    };

    const server = new McpServer({ name: "spatial-compliance-test", version: "0" });
    registerSpatialComplianceTools(server, send);

    const [serverTransport, clientTransport] = InMemoryTransport.createLinkedPair();
    client = new Client({ name: "test-client", version: "0" });
    await Promise.all([server.connect(serverTransport), client.connect(clientTransport)]);
  });

  it("registers all 5 spatial compliance & AVF tools with read-only annotations on query tools", async () => {
    const { tools } = await client.listTools();
    expect(tools.map((t) => t.name).sort()).toEqual(EXPECTED_TOOLS);

    const byName = new Map(tools.map((t) => [t.name, t]));
    expect(byName.get("get_spatial_boundaries")?.annotations?.readOnlyHint).toBe(true);
    expect(byName.get("build_spatial_adjacency_graph")?.annotations?.readOnlyHint).toBe(true);
    expect(byName.get("measure_element_clearance")?.annotations?.readOnlyHint).toBe(true);
    expect(byName.get("show_analysis_visualization")?.annotations?.readOnlyHint).toBeUndefined();
    expect(byName.get("clear_analysis_visualization")?.annotations?.readOnlyHint).toBeUndefined();
  });

  it("forwards get_spatial_boundaries and build_spatial_adjacency_graph parameters", async () => {
    const r1 = await client.callTool({
      name: "get_spatial_boundaries",
      arguments: { kind: "room", levelName: "1/F", boundaryLocation: "finish" },
    });
    expect(r1.isError).toBeFalsy();
    expect(calls[0]).toEqual({
      command: "get_spatial_boundaries",
      params: { kind: "room", levelName: "1/F", boundaryLocation: "finish" },
    });

    const r2 = await client.callTool({
      name: "build_spatial_adjacency_graph",
      arguments: { levelName: "1/F", includeSharedWalls: true, minExitSeparationMm: 6000 },
    });
    expect(r2.isError).toBeFalsy();
    expect(calls[1]).toEqual({
      command: "build_spatial_adjacency_graph",
      params: { levelName: "1/F", includeSharedWalls: true, minExitSeparationMm: 6000 },
    });
  });

  it("forwards measure_element_clearance for vertical headroom checks", async () => {
    const res = await client.callTool({
      name: "measure_element_clearance",
      arguments: {
        sourceElementIds: [302904, 304419],
        targetCategories: ["OST_StructuralFraming", "OST_Floors"],
        direction: "above",
        searchRadiusMm: 3500,
        minClearanceMm: 2000,
      },
    });
    expect(res.isError).toBeFalsy();
    expect(calls[0]).toEqual({
      command: "measure_element_clearance",
      params: {
        sourceElementIds: [302904, 304419],
        targetCategories: ["OST_StructuralFraming", "OST_Floors"],
        direction: "above",
        searchRadiusMm: 3500,
        minClearanceMm: 2000,
      },
    });
  });

  it("forwards show_analysis_visualization and clear_analysis_visualization", async () => {
    const r1 = await client.callTool({
      name: "show_analysis_visualization",
      arguments: {
        levelName: "1/F",
        name: "Evacuation Travel Distance",
        unit: "m",
        mode: "markers",
        points: [
          { x: 138400, y: 147600, value: 31.9 },
          { x: 107100, y: 186900, value: 27.4 },
        ],
        minColor: "#2ea043",
        maxColor: "#dc2626",
        dryRun: true,
      },
    });
    expect(r1.isError).toBeFalsy();
    expect(calls[0].command).toBe("show_analysis_visualization");

    const r2 = await client.callTool({
      name: "clear_analysis_visualization",
      arguments: { allViews: true, resetDisplayStyle: true },
    });
    expect(r2.isError).toBeFalsy();
    expect(calls[1]).toEqual({
      command: "clear_analysis_visualization",
      params: { allViews: true, resetDisplayStyle: true },
    });
  });

  it("surfaces Revit errors cleanly with isError=true", async () => {
    shouldThrow = "No active Revit document";
    const res = await client.callTool({
      name: "get_spatial_boundaries",
      arguments: {},
    });
    expect(res.isError).toBe(true);
    const content = res.content as Array<{ type: string; text: string }>;
    expect(content[0].text).toContain("get_spatial_boundaries failed: No active Revit document");
  });
});
