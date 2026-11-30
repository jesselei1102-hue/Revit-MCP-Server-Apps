---
name: revit-project-setup
description: Create the levels and grids for a building from a brief ("4 storeys at 3.6 m, grid 8.4 m by 7.2 m"). Use before any walls, floors or columns.
---

# Levels and grids

Prerequisite: `revit-session-bootstrap` has run, so you have the existing levels table.

## Steps

1. **Parse the brief into a table** and show it to the user:

   | Level name | Elevation (mm) | New or existing |
   |---|---|---|

   - Storey heights are floor-to-floor. Elevation of level n = sum of the storey heights below it.
   - Include the roof level and any reference levels the brief names.
   - Use the project's naming pattern (look at existing level names: "Level 1" vs "L01" vs "Ground Floor").
   - Mark levels that already exist at that elevation as "existing": do not create them again.
2. **Grid table:** direction, labels, spacing in mm, start position, extents. Vertical grids (along y) are usually lettered or numbered left to right; horizontal grids the other way. Follow the brief or the project's existing grids.
3. **Wait for a yes.**
4. **Create levels:** one `create_level` call with only the new levels. Keep `createFloorPlan` and `createCeilingPlan` at their defaults unless the user says otherwise.
5. **Read the result:** a warning "already exists" means a level of that name was there; check its elevation is the one you wanted. If not, stop and ask: the tool does not move existing levels.
6. **Create grids:** `create_grid`. Extents should run past the building outline by at least 2 m on each side so grid heads clear the model.
7. **Read the result:** grid names that clashed with existing ones were renamed. Report the final names.
8. **Verify:** re-run the levels query from the bootstrap and compare with your table. Query `OST_Grids` and count.
9. **Report:** the final levels table and grid names, plus any warning word for word.

## Done when

Every level in the table exists at its elevation with its name, grids exist with the reported names, and the user has the final tables.

## Do not

- Create a level whose elevation is within a few millimetres of an existing one.
- Rename or move existing levels or grids unless the user asked.
