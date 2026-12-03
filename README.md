https://github.com/user-attachments/assets/71c89c47-0042-4bf9-acdb-9932ade8c099

# Revit MCP Server Apps

Based on [mcp-servers-for-revit](https://github.com/mcp-servers-for-revit/mcp-servers-for-revit).

This fork keeps the original Revit MCP bridge (server + plugin + command set) and adds **MCP Apps UI**, **model checks**, **floating 3D Agent Canvas with rich spatial overlays**, **native Route Analysis (`PathOfTravel`)**, **Spatial Compliance & AVF heatmap tools**, **MEP tools** (pipes, ducts, cable trays, fittings), **`load_family` for local `.rfa`**, **Revit 2027** support, and tools for querying, navigating, and editing the model from Cursor / other MCP clients.

The Schedule App is a **HITL (human-in-the-loop) workflow**: the AI opens and loads model data; **you** review, filter, edit, run checks, and confirm before writes go back to Revit.

## What’s new in this fork

### MCP Apps · Schedule (`mcp_apps_get_schedule_data`)

Interactive schedule UI (Ultraviolet theme, light / dark) with two tabs:

| Tab | Role |
| --- | --- |
| **01 Elements** | Filterable table of host (+ linked) instances; editable instance parameters; pending edits before Apply |
| **02 Checks** | Model warnings, the last check run (pass rate, trend, fixes), then the rules to import, switch and run |

![01 Elements](assets/schedule-elements.png)

![02 Checks](assets/schedule-checks.png)

**01 Elements**

- Editable instance parameters (skips calculated quantities like Area / Volume)
- Search + filters (category / level / family / type / link) and **columns** multi-select
- Cell selection border; drag the fill handle to paint values down a column
- Double-click to edit → the dock shows `n unsaved ▴`: open it to review or remove each pending edit, then Apply writes
  back via `SetParameter` / `ChangeType` (Discard drops them; a reload resets them)
- Dock: Show in Revit / Isolate / Reset; section-box and category-aware selection helpers
- Linked rows stay read-only for edits

**02 Checks** (one page, top to bottom)

- Model line: warnings and detachable families
- Last run: pass rate with trend, fixes with severity counts, compliance by category, parameter fill rate
- Rules: import Autodesk Model Checker checksets (`.xml`, e.g. IFC-SG) or create rules via the agent; switch them on
  and Run checks against the open host model; results stored per project in SQLite
- Suggestions are guidance only — edits still happen in **01** (no auto-fix writeback)

### Why MCP Apps (vs plain Read / Write tools)

MCP Apps and normal MCP tools solve different jobs. Use both. The Schedule App is explicitly a **HITL** path: AI assists with loading/context; humans stay in control of review and apply.

| | **MCP Apps** (Schedule UI, HITL) | **Read / Write tools** (`query_model`, `operate_element`, …) |
|---|---|---|
| Who drives | **You** — click, filter, edit, drag-fill, then Apply | **The AI** — call tools from chat |
| Workflow | Human-in-the-loop: inspect → edit → confirm | Agent-driven: prompt → tool → result |
| Best for | Scan a table, pick columns, tweak params, review check results | Automation: “set all door Marks…”, scripted workflows |
| Feedback | Live table / dashboard in the client | JSON / text back in the conversation |

**Tokens**

- App: load once into the UI; filtering, column picks, and cell edits stay in the frontend — they do **not** re-enter the model context on every click.
- Tools-only: large tables often get pasted into chat; each “read → decide → write” loop burns another round of tokens.

**Rule of thumb:** HITL table / check review → MCP Apps; hands-off automation → tools. Open the Schedule App, then let tools handle scripted follow-ups.

### Agent Canvas · floating 3D model-first viewer (`canvas_show_result`)

The **Agent Canvas** runs in a **modeless floating WPF window** (default up to `1280×840`, resizable, maximizable, multi-monitor friendly, with `Pin on Top` and `Reload` controls, hidden on close so WebView2 stays warm). It shows an agent's answer *in the building*, not as a dashboard. The agent sends a **Result Spec** (`revit-result/1`) and chooses the layout for the question:

| Question | Layout the agent picks |
| --- | --- |
| Whole-model screening, few failures (e.g. "check clear height everywhere") | **Model focus**, only failures over an X-ray of the building, levels exploded, measured heights drawn in the model |
| One storey, mixed results (e.g. fire doors on Level 2) | **Model and list**, cut at that storey, items beside the model |
| 2–8 issues to walk through (review prep, client walk) | **Walk-through**: one stop per issue, with Spotlight adaptive cutaway & steel-blue causing-element highlights |
| Everything passes | **Model focus**, whole building with the results in the pass colour |

Every result is checked against the **Result Presentation Standard (RPS-1)** before it is drawn — plain-language answer first, a legend that says what each colour means, the rule and data source, what was not checked. A result that breaks a rule is not shown; the agent gets the list back to fix.

**Unified 3D Analysis Overlays (`revit-result/1`)** — all spatial, route, and clearance analyses render directly in the 3D viewer:

- **`subjects[].paths[]`** — Glowing 3D evacuation / travel-path tubes with directional arrowheads, start pins, green exit beacons, and `deadEndIndex` crimson-to-amber dead-end splits.
- **`subjects[].clearances[]`** — Exact 3D pinch-point caliper rods and end caps for vertical headroom, horizontal clear width, and exit-door separation.
- **`subjects[].polygons[]`** — Exact non-rectangular room/space/compartment floor polygons and raised perimeter outlines.
- **`subjects[].links[]`** — Elevated 3D adjacency arcs connecting rooms through doors or shared walls.
- **`spec.heatmap`** — Green → amber → red 3D compliance heat maps (`discs` or `columns`), mirroring Revit AVF right inside the canvas.
- **`subjects[].geometry`** — Translucent derived clearance/clash boxes with X/Y/Z 3D dimension lines and `related[]` steel-blue causing-element highlights.

- Page: `plugin/Panel/panel-view/index.html` with the built-in viewer `canvas/viewer.js` (Three.js r128, offline). The previous page is kept as `classic.html`.
- Mesh export carries each element's **level**, **level list**, and full stair/railing geometry (suppressing stair AABB proxies when real runs/landings exist), so Spotlight framing, cutaways, and exploded views stay unobstructed.
- Older panel tools still work: `panel_set_analysis` becomes a simple result, `panel_show_report` shows a report panel, `panel_capture` (thread-safe) and picking work out of the box.
- Try it in a browser without Revit: serve `plugin/Panel/panel-view/` and open `index.html` (sample building), or run `node tools/canvas/make-demo-mesh.mjs` and open `index.html?mesh=tmp/demo-mesh.json` to exercise the real mesh path.

### Route Analysis & Spatial Code Compliance (`PathOfTravel`, Spatial Geometry & AVF)

Built-in Revit API tools designed for egress, headroom, adjacency, and code-compliance checking (all lengths and coordinates in **millimeters**, with `dryRun` support on mutating tools and direct 3D visualization in Agent Canvas):

- **Route Analysis (8 tools)** — Wraps `Autodesk.Revit.DB.Analysis.PathOfTravel` and `RouteAnalysisSettings`: inspect/edit analysis zone offsets & ignored categories, query/create/update paths (`single`, `multiple`, `mapped`), run read-only `FindShortestPaths` / `FindStartsOfLongestPathsFromRooms` from rooms or explicit starts to exit points/doors, edit waypoints, and toggle Reveal Obstacles Mode.
- **Spatial Boundaries (`get_spatial_boundaries`)** — Extracts `Room` and `Space` boundary loops via `SpatialElement.GetBoundarySegments`, returning vertices, bounding walls/separation lines, areas, volumes, and compliance parameters.
- **Room–Door & Shared-Wall Adjacency Graph (`build_spatial_adjacency_graph`)** — Connects rooms through doors (`FromRoom`/`ToRoom` + geometric `±FacingOrientation` fallback for curtain-wall doors) and shared boundaries, reporting clear/MOE door widths, swing directions, zero-door/single-door/inner rooms, and exit-door separation checks.
- **Exact 3D Solid/Face Clearance (`measure_element_clearance`)** — Fast `BoundingBoxXYZ` broad-phase refined with exact `Solid`/`Face` geometry for vertical headroom (`above`/`below`), horizontal clear width, 3D separation, and solid intersections.
- **Native Revit AVF Visualization (`show_analysis_visualization`, `clear_analysis_visualization`)** — Writes compliance heat maps or violation markers directly into Revit plan/3D views via `SpatialFieldManager`, `AnalysisResultSchema`, and `AnalysisDisplayStyle`.

### Load local families (`load_family`)

Agents can load **local** Revit family files into the open project — the API equivalent of **Insert → Load Family**, not **Load Autodesk Family** (cloud has no public API).

- Pass absolute Windows paths to `.rfa` files (for example under `%ProgramData%\Autodesk\RVT 2027\Libraries\…`).
- Optional `symbolName` loads one type / Type Catalog entry instead of the whole family.
- Optional `overwriteExisting` controls whether a changed, already-loaded family is replaced (quiet `IFamilyLoadOptions`, no UI prompts).
- Returns family / type ids for `create_point_based_element` and the other create tools. Confirm with `get_available_family_types` if needed.

### Stairs and railings (`create_stair`, `create_railing`)

- **`get_stair_types` / `get_railing_types`** — list system type ids (not loadable families).
- **`create_stair`** — stairs between two existing levels (`StairsEditScope` + `StairsRun.CreateStraightRun`). Modes: straight run; **`layout: u_turn`** with automatic mid-landings (optional `intermediateLevelIds` for multi-storey); or explicit **`runs[]`** with automatic landings between runs. Optional width, justification, stairs type, railing type. Spiral / sketched landings not supported.
- **`create_railing`** — `on_stairs` (host to a Stairs/Ramp id) or `path` (polyline on a level). Millimetres.

### Modelling guidance for agents (`get_revit_guide`, prompts, Skills)

Agents get told how the authoring tools really behave, so they stop creating wrong elements that look like success.

- **Server instructions** carry the write protocol: look up levels and types first, pass `typeId`, pass an existing level's exact elevation, preview, then check the ids and warnings that come back and re-query.
- **Tool descriptions** now state each create tool's traps (nearest-level matching, silent type fallback, ignored size fields, sill height for doors and windows, batches that are not atomic).
- **Guides** in `server/guides/`: `modelling` (protocol, units, every current trap, errors and timeouts, modelling order) and `revit-concepts` (how a modeller thinks about the model).
- **Skills** in `server/skills/`: `revit-session-bootstrap`, `revit-project-setup` (levels and grids), `revit-building-shell` (walls, floors, roof), `revit-place-openings` (doors, windows, components).
- Every client can reach them three ways: the `get_revit_guide` tool, MCP resources (`revit-guide://modelling`, `revit-skill://…`) and MCP prompts (one per Skill, carrying the modelling guide). The Skill folders also work as-is in a Claude Code or Cursor skills folder.
- Contributors (and coding agents) follow `AGENTS.md`: the Revit API rules for handlers, and the rule that a behaviour change updates the tool description, the guide and the Skills together.

### Model checks (server)

Rule engine lives in the Node MCP server (`server/src/checks/`):

- Parse Model Checker XML → validated rule JSON
- Collect host-model element/parameter data from Revit (read-only)
- Evaluate rules → pass/fail + fix text
- Persist rulesets and run history in SQLite (`revit-data.db`)

Chat-facing tool results stay **summary-sized**; the App dashboard loads full detail via structured content.

### MEP (pipes, ducts, cable trays)

Dedicated command set (`mep-commandset`) plus MCP tools for listing types/systems/instances, creating and modifying straight runs, and placing fittings. Lengths and sizes are **millimeters**. Prefer these over `send_code_to_revit` for MEP work. Needs the **v1.1.0+** release zip (includes `RevitMCPMEPCommandSet`).

### Revit 2020–2027

- Plugin + command sets for **R20–R27** (architecture command set + MEP command set)
- Debug deploy under `%AppData%\Autodesk\Revit\Addins\<year>\...`

## MCP tools

Prefer dedicated tools before `send_code_to_revit`. Coordinates and sizes are millimeters unless noted.

### Query & inspect

| Tool | Description |
| ---- | ----------- |
| `query_model` | Multi-criteria element query → Ids + analysis counts |
| `get_element_data` | Element info / parameters (incl. `EditableInstanceParameters`) |
| `ai_element_filter` | Category / type / visibility / spatial filter for AI follow-up |
| `get_current_view_info` | Active view type, name, scale, etc. |
| `get_current_view_elements` | Elements in the active view (model or annotation) |
| `get_selected_elements` | Current selection |
| `get_available_family_types` | Loaded family types (filter by category / name) |
| `analyze_model_statistics` | Element / type / family / view / sheet counts |
| `get_material_quantities` | Material takeoff (area, volume, counts) |
| `export_room_data` | Room schedule-style export |
| `get_running_revit_instances` | Running Revit processes / open documents |

### Navigate & views

| Tool | Description |
| ---- | ----------- |
| `select_elements` | Select by Id |
| `zoom_to_elements` | Zoom / focus the view on Ids |
| `open_view` | Open a view by Id |
| `export_views` | Export views / sheets to image, PDF, or schedule CSV |
| `color_elements` | Color by category + parameter value in the current view |

### Create & load

| Tool | Description |
| ---- | ----------- |
| `load_family` | Load local `.rfa` (absolute path; not Autodesk cloud). Optional type name / overwrite |
| `get_stair_types` / `get_railing_types` | List StairsType / RailingType ids |
| `create_stair` | Straight / U-turn multi-flight / explicit multi-run stairs (optional railings) |
| `create_railing` | Railings on a stair/ramp, or along a plan path on a level |
| `create_grid` | Grid system (X/Y, alphabetic or numeric) |
| `create_level` | Levels at elevations |
| `create_room` | Place rooms |
| `create_point_based_element` | Doors, windows, furniture, … (type must already be loaded) |
| `create_line_based_element` | Walls, beams, … |
| `create_surface_based_element` | Floors, ceilings, roofs |
| `create_structural_framing_system` | Beam system in a rectangular boundary |
| `create_dimensions` | Dimension annotations |
| `get_revit_guide` | Read before creating: modelling guide, units, current tool traps, and the modelling Skills |

### Edit & operate

| Tool | Description |
| ---- | ----------- |
| `operate_element` | Select / Hide / Delete / SetColor / Highlight / Isolate / ResetOverride / ChangeType / SetParameter |
| `delete_element` | Delete by Id |
| `tag_all_rooms` | Tag all rooms in the active view |
| `tag_all_walls` | Tag all walls in the active view |

### MEP — pipes, ducts, cable trays

| Tool | Description |
| ---- | ----------- |
| `get_pipe_types` / `get_duct_types` / `get_cable_tray_types` | List loaded types |
| `get_pipe_system_types` / `get_duct_system_types` | List system types (for `systemTypeId`) |
| `get_pipes` / `get_ducts` / `get_cable_trays` | List instances (mm) |
| `create_pipe` / `create_duct` / `create_cable_tray` | Straight run between two points |
| `modify_pipe` / `modify_duct` / `modify_cable_tray` | Move ends, change type or size |
| `create_mep_fitting` | Generic elbow / transition / union / tee / takeoff (`class`: pipe \| duct \| cable_tray) |
| `create_pipe_*_fitting` | Pipe elbow, transition, union, tee, cross, takeoff |
| `create_duct_*_fitting` | Duct elbow, transition, union, tee, cross, takeoff |
| `create_elbow_fitting` / `create_transition_fitting` / `create_union_fitting` / `create_tee_fitting` / `create_cross_fitting` | Cable tray fittings |

### Route Analysis (`PathOfTravel` & `RouteAnalysisSettings`)

| Tool | Description |
| ---- | ----------- |
| `get_route_analysis_settings` | Read analysis zone offsets (mm), minimum length, `ignoreImports`, ignored/excluded categories, and view Reveal Obstacles state |
| `set_route_analysis_settings` | Update analysis zone offsets, ignored categories (by ID or `BuiltInCategory`/name), `ignoreImports`, and Reveal Obstacles mode (`dryRun` supported) |
| `get_paths_of_travel` | List existing `PathOfTravel` elements with lengths (mm/m), travel time, from/to rooms, waypoints, and polyline vertices |
| `create_path_of_travel` | Create `single`, paired `multiple`, or Cartesian `mapped` paths in a floor plan view (`dryRun` supported) |
| `find_shortest_paths` | Run Revit's native read-only `FindShortestPaths` / `FindStartsOfLongestPathsFromRooms` from rooms or starts to exit points/doors, with `maxDistanceMm` threshold & optional creation |
| `update_paths_of_travel` | Recalculate existing paths via `UpdateMultiple` or move start/end points & line style (`dryRun` supported) |
| `modify_path_of_travel_waypoints` | Get, insert, set, or remove intermediate waypoints and recalculate (`dryRun` supported) |
| `set_reveal_obstacles_mode` | Query or toggle Reveal Obstacles Mode on a floor plan view |

### Spatial Compliance & AVF Visualization

| Tool | Description |
| ---- | ----------- |
| `get_spatial_boundaries` | Extract `Room` / `Space` boundary loops, bounding elements (walls/separation lines), areas, volumes, and compliance parameters |
| `build_spatial_adjacency_graph` | Build Room–Door and Room–Room shared-wall connectivity graph with clear/MOE door widths, swing directions, inner/zero-door rooms, and exit separation checks |
| `measure_element_clearance` | Measure exact 3D Solid/Face clearances, vertical headroom (`above`/`below`), horizontal clear widths, and solid intersections against `minClearanceMm` |
| `show_analysis_visualization` | Render native Revit AVF compliance heat maps or violation markers (`SpatialFieldManager` + `AnalysisResultSchema`) in plan or 3D views (`dryRun` supported) |
| `clear_analysis_visualization` | Clear AVF `SpatialFieldManager` overlays from a view or all views |

### Model checks

| Tool | Description |
| ---- | ----------- |
| `rules_import_checkset` | Import a Model Checker `.xml` checkset |
| `rules_upsert` | Create or update custom rules |
| `rules_list` | List rulesets / rules |
| `rules_set_enabled` | Enable or disable rules |
| `checks_run` | Run enabled rules on the open host model |
| `checks_get_results` | Latest (or specific) run summary + trend |

### MCP Apps & storage

| Tool | Description |
| ---- | ----------- |
| `canvas_show_result` | Show a Result Spec in the Agent Canvas, in the layout the agent chooses (checked against RPS-1 first) |
| `mcp_apps_get_schedule_data` | Schedule UI (Elements / Checks) |
| `store_project_data` | Persist project metadata in local SQLite |
| `store_room_data` | Persist room metadata for a project |
| `query_stored_data` | Query the local store |
| `say_hello` | Connection smoke test dialog in Revit |

### Escape hatch

| Tool | Description |
| ---- | ----------- |
| `send_code_to_revit` | **Last resort** — C# when no dedicated tool covers the API. **Off by default**, see [Security](#security) |

## Security

The add-in and the MCP server talk over a local socket. Three rules protect it:

- **Loopback only.** The add-in listens on `127.0.0.1:8080`. Other machines on the network cannot connect.
- **Session token.** Each time you switch **MCP On**, the add-in writes a new random token to `%LOCALAPPDATA%\RevitMCP\token-8080`. That folder belongs to your Windows user. The MCP server reads the file and sends the token with every request. Requests without it are rejected. Switching **MCP Off** deletes the file. You can override the token with `REVIT_MCP_TOKEN`, or the file location with `REVIT_MCP_TOKEN_FILE`.
- **No code execution by default.** `send_code_to_revit` compiles and runs any C# inside Revit, so the add-in refuses it until you opt in. To allow it, set `"allowCodeExecution": true` in `revit_mcp_plugin\Commands\security.json` next to the add-in, then switch MCP Off and On. This file is separate from the command settings, so saving the settings page never turns it back on.

## Install

Two pieces. The [release zip](https://github.com/jesselei1102-hue/Revit-MCP-Server-Apps/releases/latest) is the Revit add-in. The MCP server is this repo, built with Node and started by Cursor. They talk on `127.0.0.1:8080`, authenticated with a per-session token (see [Security](#security)). The add-in and the server must be from the same release: an older server without the token gets "Unauthorized".

You need **Node.js 20+**, **Revit 2020–2027**, and an MCP client that can show MCP Apps (Cursor).

### 1. Revit add-in

1. Close Revit.
2. From the [latest release](https://github.com/jesselei1102-hue/Revit-MCP-Server-Apps/releases/latest), download the zip for your Revit year. The name looks like `mcp-servers-for-revit-v1.2.0-Revit2027.zip`.
3. Unzip it into that year's Addins folder:

```
%AppData%\Autodesk\Revit\Addins\<year>\
```

Revit 2026 is `C:\Users\<you>\AppData\Roaming\Autodesk\Revit\Addins\2026\`. The year folder must contain `mcp-servers-for-revit.addin` and `revit_mcp_plugin\` next to each other. If Extract All wrapped them in an extra folder, move those two items up.

4. Start Revit and open a project. On the **Add-Ins** tab, panel **Revit MCP Plugin**, click **MCP Off**. The button switches to **MCP On**, listens on `127.0.0.1:8080`, and writes the session token for the MCP server.

### 2. MCP server in Cursor

```bash
git clone https://github.com/jesselei1102-hue/Revit-MCP-Server-Apps.git
cd Revit-MCP-Server-Apps/server
npm install
npm run build
```

`better-sqlite3` compiles a native module. If `npm install` fails on it, install the Visual Studio C++ build tools and run `npm install` again.

Point Cursor at the built server. Use the project file `.cursor/mcp.json`, or the user file `%USERPROFILE%\.cursor\mcp.json`:

```json
{
  "mcpServers": {
    "mcp-server-for-revit": {
      "command": "node",
      "args": ["C:/path/to/Revit-MCP-Server-Apps/server/build/index.js"]
    }
  }
}
```

Use your real path, with forward slashes. Reload MCP servers in Cursor.

### 3. Open the schedule

Revit is open, the button says **MCP On**, and a model is open. In chat, ask to open the schedule (`mcp_apps_get_schedule_data`).

Typical loop: edit in **01** and review the unsaved list → import rules and run checks → read **02 Checks** → fix back in **01**.

### Build the plugin yourself

Skip this if you installed the release zip. Debug builds copy the add-in into `%AppData%\Autodesk\Revit\Addins\<year>\`. Replace `R26` with `R20`–`R27` to match your Revit year, then restart Revit.

```bash
dotnet build commandset/RevitMCPCommandSet.csproj -c "Debug R26"
dotnet build mep-commandset/RevitMCPMEPCommandSet.csproj -c "Debug R26"
dotnet build plugin/RevitMCPPlugin.csproj -c "Debug R26"
```

## Project layout

```
├── server/                 # MCP server + MCP Apps
│   ├── mcp-app/            # Schedule app UI (HTML/TS)
│   ├── src/tools/          # MCP tools (incl. mep.ts)
│   ├── src/mcpApp.ts       # App tool + UI resource
│   ├── src/checks/         # Rules, collector, engine, store, MCP tools
│   ├── src/guidance/       # Serves guides and Skills as resources, prompts, get_revit_guide
│   ├── guides/             # Agent modelling guides (Markdown)
│   └── skills/             # Agent Skills (SKILL.md per workflow)
├── plugin/                 # Revit add-in (socket bridge, MCP toggle)
├── commandset/             # Core Revit API commands
├── mep-commandset/         # MEP pipes / ducts / cable trays / fittings
├── AGENTS.md               # Rules for coding agents and contributors (Revit API, guidance upkeep)
├── BACKLOG.md              # Parked ideas
└── LICENSE
```

## License

[MIT](LICENSE) — see original project: [mcp-servers-for-revit](https://github.com/mcp-servers-for-revit/mcp-servers-for-revit).
