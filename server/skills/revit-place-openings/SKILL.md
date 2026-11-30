---
name: revit-place-openings
description: Place doors, windows and other components in existing walls or rooms with explicit types, hosts and sill heights. Use after the walls exist.
---

# Doors, windows and components

Prerequisites: `revit-session-bootstrap` (type ids for `OST_Doors`, `OST_Windows`, `OST_Furniture` as needed) and the host walls exist.

## Steps

1. **Find the host walls.** `query_model` with `categories: ["OST_Walls"]` and `levelNameFilters` for the storey, then `get_element_data` with `boundingBox: true`. Bounding boxes are in **feet**: multiply by 304.8 for mm. Identify each wall by its end points and id.
2. **Plan a table:** mark or name, type (by name and id), host wall id, position along the wall (distance from the wall start, in mm), sill height, which side it opens to. Work out the point on the wall's **centreline** for each opening.
3. **Check the fit:** the opening's width (from the type) must fit inside the wall length with clearance from corners and other openings. Two openings must not overlap.
4. **Wait for a yes.**
5. **Create** with `create_point_based_element`, one storey per call:
   - `category: "OST_Doors"` or `"OST_Windows"`, `typeId` on every item;
   - `locationPoint` on the wall centreline, `z` = the level's elevation;
   - `hostWallId` = the wall id (do not rely on auto-detection);
   - `baseLevel` = the level's exact elevation;
   - `baseOffset` = **sill height**: 0 for doors, the window's sill height (for example 900) for windows;
   - `facingFlipped: true` only to force the opposite facing.
   - `width`/`height`/`depth` are ignored: the type sets the size.
6. **Check the result:** ids returned = items requested, no "Defaulted to" or "not a valid wall" warning. Then `get_element_data` on the ids: level, type, and that each one has a host.
7. **Furniture and equipment** (not hosted): same tool, no `hostWallId`; `rotation` in degrees works for these.
8. **Verify and show:** `select_elements` and `zoom_to_elements` on the new ids.
9. **Report:** count by type and storey, any element that landed on a different host than planned, and warnings word for word.

## Done when

Every planned opening exists with its type, in its planned wall, at its sill height, and counts match.

## Do not

- Place a door or window before its wall exists.
- Use a point off the wall line, or the wall's face, as the location.
- Change Mark values or other parameters the user did not ask for.
