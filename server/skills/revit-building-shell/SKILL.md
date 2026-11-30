---
name: revit-building-shell
description: Model walls, floors and a roof from an outline or brief, storey by storey, with explicit types and levels. Use after levels exist.
---

# Building shell: walls, floors, roof

Prerequisites: `revit-session-bootstrap` (levels table, type ids) and `revit-project-setup` (the levels exist).

## Steps

1. **Pick types by name and confirm them.** One wall type for exterior walls, one for interior partitions, one floor type, one roof type. Show the type names and their thickness. If the brief asks for a thickness no type has, say so and ask; the `thickness` field cannot make one.
2. **Plan one storey as a table:** each wall's start and end point in mm, type, base level (name and exact elevation), height, base offset. Corners share exactly the same point. Show it.
3. **Wait for a yes**, then create that storey's walls with one `create_line_based_element` call:
   - `category: "OST_Walls"`, `typeId` set on every item;
   - `baseLevel` = the exact elevation of the level from your table, `baseOffset` = 0 unless asked;
   - `height` = the floor-to-floor height to the level above (walls get a fixed height, not a top constraint);
   - `thickness` = the type's thickness (it is ignored, but keep it honest).
4. **Check the result:** ids returned = walls requested; no "Defaulted to" warning. Then `get_element_data` on the ids with `basicElementInfo` and confirm every wall's level and type name.
5. **Floor for that storey:** `create_surface_based_element` with `category: "OST_Floors"`, the floor `typeId`, `baseLevel` = that level's elevation, and an `outerLoop` that follows the outside face of the exterior walls as a closed, ordered loop. Check one id came back.
6. **Repeat 2–5 for each storey**, bottom up.
7. **Roof:** `create_surface_based_element` with `category: "OST_Roofs"` on the roof level. It is created **flat**; tell the user that slopes must be set in Revit for now.
8. **Verify the whole shell:** query walls and floors per level (`query_model` with `levelNameFilters`), compare counts with your plan, and `zoom_to_elements` on the new elements.
9. **Report:** per storey, the walls and floor created with their types; the note that wall tops are fixed heights; any warning word for word.

## Done when

Every planned wall, floor and roof exists on the planned level with the planned type, counts match, and the user has seen it.

## Do not

- Leave out `typeId` or pass an elevation that is not a level's.
- Create several storeys in one call: one storey per call keeps failures small.
- Retry a failed batch before re-querying: earlier items may already exist.
