---
name: modelling
description: How to create and modify Revit elements with this server without silent errors. Read before any create, change-type, set-parameter or delete call.
---

# Modelling with the Revit MCP tools

This guide is for an agent that creates or changes elements in a live Revit model. Every rule below is about the tools as they behave **today** (server 1.1.x). Several tools guess when you leave something out, and a guess can look like success. Follow the protocol and you avoid the guesses.

## 1. The protocol (every write)

1. **Know the document.** Call `get_current_view_info`. Say which model and view you are working in. If more than one Revit is running (`get_running_revit_instances`), confirm which one with the user.
2. **Look up what exists before you write.**
   - Levels: `query_model` (its arguments go inside `input`) with `searchScope: "AllViews"`, `categories: ["OST_Levels"]`, `maxResults: 0`, then `get_element_data` with `parametersOutputType: "SpecificParameters"`, `specificParameterNames: ["Elevation"]` (the parameter's name as shown in Revit's language). Keep a table of level name, id and elevation in mm.
   - Types: `get_available_family_types` with the categories you need (it includes wall, floor, roof and ceiling types as well as loadable families). Keep the type id, family name and type name.
3. **Choose explicitly.** Pass a `typeId` on every create call. Pass the **exact elevation of an existing level** as `baseLevel` (see section 3). Never rely on a default.
4. **Preview when it is more than a few elements or anything is ambiguous.** Show the user a short table (what, where, type, level, units) and wait for a yes. Ask when the brief does not say a type, a height, which level, or which side a door opens to.
5. **Write in small batches** (one storey or one kind of element at a time).
6. **Read the whole result.** Count the ids returned against the number you asked for. Read every line under "⚠ Warnings". A message that starts "Successfully created 0 element(s)" is a failure.
7. **Verify in the model.** Re-query what you created (`get_element_data` with `basicElementInfo` for level, type and category). Use `select_elements` and `zoom_to_elements` so the user can see it.
8. **Report like a modeller.** Say what was created, where, with which type, and repeat any Revit warnings word for word. Say what you did not do.

## 2. Units and coordinates

| Where | Unit |
|---|---|
| Every `create_*` tool, `create_dimensions`, MEP tools | millimetres; angles in degrees |
| `query_model` bounding box and length values in parameter filters | **feet** |
| `get_element_data` bounding box | **feet** |
| `get_element_data` parameter values | the display string in the project's units, as shown in Revit |

- 1 ft = 304.8 mm. Convert before you pass a value from a read tool into a create tool. A wall 304.8 times too tall or too short is the classic mistake.
- Create coordinates are Revit **internal coordinates** in mm (x east, y north, z up, from the project's internal origin). They are not shared or survey coordinates. When the user gives site coordinates, ask how they relate to the model.

## 3. Traps in the current tools

These are how the tools behave now. Work around them; do not assume Revit "knows what you meant".

### Levels are guessed from an elevation
`create_line_based_element`, `create_point_based_element` and `create_surface_based_element` take `baseLevel` as a **number in mm**, not a level. The tool attaches the element to the level whose elevation is **nearest** to that number, and moves the difference into the offset. A wrong number silently puts the element on the wrong level with a large offset.
- Always pass an existing level's exact elevation from your level table, and put any offset in `baseOffset`.
- For rooms, `create_room` accepts `levelId`. Always pass it.

### A missing or wrong type falls back silently
If `typeId` is missing, the tool uses the **first** type it finds (the first wall type in the project; for families, the first active type in the category). If `typeId` is wrong, it does the same and adds a warning line. You get a real element of an arbitrary type.
- Always pass `typeId`. Check the "⚠ Warnings" for "not found. Defaulted to".

### Size fields are ignored
- Walls, floors, roofs and ceilings: `thickness` does nothing. The **type** sets the thickness. Pick a type with the right thickness, or tell the user none exists.
- Doors, windows, furniture: `width`, `height` and `depth` do nothing. The type sets the size.

### Walls
- Height is an **unconnected height** (`height`), not a top constraint. Walls do not follow a level change. Say so when you report.
- The line you pass becomes the wall's location line, which is the wall centreline by default. For a finish face on a known line, offset by half the type's thickness.
- Walls are created non-structural.
- Walls are not joined or cleaned up by the tool. Draw corners meeting exactly (same end point), in one batch.

### Doors and windows
- The host wall is found from the point: the nearest wall **on the same base level** whose thickness contains the point (5 mm tolerance). Put the point on the wall's centreline. Pass `hostWallId` when you know the wall: it is safer.
- If no wall is found, the tool may pick another nearby host, or fail. Check the host afterwards.
- For doors and windows `baseOffset` becomes the **sill height**. Use 0 for doors.
- `rotation` is ignored for doors and windows. Facing is flipped toward the side of the wall your point is on; `facingFlipped: true` forces a flip.

### Floors, roofs and ceilings
- `boundary.outerLoop` must be a **closed loop of lines in order**, each line starting where the previous one ended, with the last ending at the first start point. Holes are not supported.
- Roofs are created **flat** (no slope on any edge).
- Ceilings need Revit 2022 or newer.
- Only `OST_Floors`, `OST_Roofs` and `OST_Ceilings` create anything. Other categories return no element.

### Levels and grids
- `create_level` with a name that already exists returns the existing level and a warning. It does not move it. Plans are created by default (`createFloorPlan`, `createCeilingPlan`).
- `create_grid` renames clashing labels to stay unique. Read back the names it reports.

### Rooms
- The point must be inside an area fully enclosed by room-bounding walls on that level. Create the walls first.
- A room Revit cannot place is **skipped without a warning**. Count the rooms returned against the rooms you asked for.
- A room in an area that is not fully closed can still be created as "Not enclosed". Check each room's `Area` in the result: it is in **square feet**, and 0 means not enclosed.
- Room numbers you pass are made unique silently (`Number` vs `RequestedNumber` in the result). Read back the numbers it reports.

### Ducts through `create_line_based_element`
The system type is always Supply Air. Use `create_duct`, `create_pipe`, `create_cable_tray` and `create_mep_fitting` (with `get_duct_system_types` / `get_pipe_system_types`) instead.

### Changing and deleting
- `operate_element` `ChangeType` and `SetParameter` change the model. `SetParameter` writes **instance** parameters by display name; check the name with `get_element_data` first.
- `delete_element` and `operate_element` `Delete` also delete everything hosted by or dependent on the element (doors in a wall, tags, dimensions, a level's views). The result's deleted count includes them. Before deleting, tell the user what will go and get a clear yes.

## 4. Errors, dialogs and timeouts

- **Partial results are normal.** Each element in a batch is its own transaction. If item 4 of 10 fails with an error, items 1–3 stay in the model and items 5–10 are not attempted. Re-query before you retry so you do not create duplicates.
- **A dialog can block Revit.** Some failures show a Revit dialog (an error box, or invalid ids in a delete). Until the user closes it, every call waits. If a call hangs, ask the user to look at Revit; do not retry in a loop.
- **A timeout does not mean nothing happened.** The plugin stops waiting after about 10 seconds, but the work may still finish afterwards. After a timeout, re-query, then decide.
- **Revit busy.** Revit runs nothing while the user is editing a sketch or has a dialog open. Ask them to finish or cancel.
- **Undo.** Each committed transaction is one undo step in Revit. A batch of 10 elements can be 10 steps. Tell the user when that matters.
- Ids are returned as 32-bit numbers. On very large models (ids above 2,147,483,647) they can be wrong; re-query by category and location instead.

## 5. Modelling order

Build in the order a modeller would. Later elements depend on earlier ones.

1. Levels (each storey, then roof) → 2. Grids → 3. Structural columns and walls → 4. Exterior then interior walls → 5. Floors → 6. Roof → 7. Doors and windows → 8. Rooms → 9. Ceilings → 10. Tags, dimensions, views.

Never place doors before their walls, rooms before their enclosing walls, or anything before its level.

## 6. When to stop and ask

- The brief does not name a type, and the project has several plausible ones.
- The required type does not exist (for example no 300 mm wall type). Do not substitute; ask, or offer the nearest one.
- The model is workshared and you may be editing elements others own.
- The work would delete or retype more than the user named.
- Anything you are about to do would change elements the user did not mention.

## 7. Escape hatch

`send_code_to_revit` runs C# inside Revit. It is disabled unless the user turned it on in the plugin's `security.json`. Use it only when no tool covers the job, show the user the code first, and follow the Revit API rules in the repository's `AGENTS.md` (one transaction, no dialogs, mm converted to feet).
