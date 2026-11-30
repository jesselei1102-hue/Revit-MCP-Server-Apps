---
name: revit-concepts
description: How a BIM modeller thinks about a Revit model (categories, types, hosts, levels, rooms, worksharing). Read when you need to reason about what to model, not which tool to call.
---

# Revit concepts for agents

The model is one database of parametric elements. Plans, sections, schedules and sheets are live views of it. Model each thing once, in the right category, with the right type, on the right level, and the drawings and quantities follow.

## Elements

| Concept | What it means for you |
|---|---|
| **Category → Family → Type → Instance** | Every element belongs to a category (Walls, Doors). A family groups similar elements; a type is one variant (for example "Basic Wall: Exterior 300 mm"); an instance is one placed element. Type parameters change every instance of that type. Instance parameters change one element. |
| **System and loadable families** | Walls, floors, roofs, ceilings, levels, grids, ducts and pipes are system families: their types live in the project. Doors, windows, furniture and equipment are loadable families (.rfa) that must already be loaded. If a type is missing, ask the user; this server cannot load families yet. |
| **Types carry size** | A wall's thickness, a door's width and height come from the type. To change size, change type (`operate_element` `ChangeType`), not a parameter. |
| **Category is not cosmetic** | Schedules, tags, quantities and IFC export depend on it. Never model a wall as a generic model, or a door as lines. |

## Datums

- **Levels** are named horizontal planes. Walls, floors, ceilings, rooms and most components are attached to a level. Deleting a level deletes its plans and the elements on it.
- **Grids** set out structure. Columns sit on grid intersections.
- **Constraints** keep the model editable: a wall whose top is tied to the level above follows when that level moves. Fixed heights do not. (The current wall tool sets fixed heights; say so.)

## Hosting

- Doors and windows are hosted by walls. Deleting or moving the wall deletes or moves them.
- A hosted element placed away from a wall either fails or lands on the wrong host. Place it on the wall's line, or name the wall.

## Rooms

- A room fills an area enclosed by room-bounding elements (walls, room separation lines) on one level. No enclosure, no room.
- Rooms carry the name, number, area and department that schedules and tags read. Numbering may be controlled by a project numbering rule: do not overwrite numbers without asking.

## Teams and models

- **Worksharing:** in a workshared model, elements belong to worksets and may be owned by a colleague. Editing them can fail or need checkout. Say when the model is workshared and ask before bulk edits.
- **Links:** consultant models are linked, not part of this model. You can read them (`includeLinkedModels`) but not change them.
- **Phases and design options** control what exists when. New elements go into the active phase of the view. Ask if the user mentions existing or demolished work.

## Good modelling, in one list

1. Use the project's own types, never "Generic" or "Default" unless asked.
2. Tie elements to levels; put offsets in the offset, not in a made-up elevation.
3. Draw walls so their ends meet; doors in walls; rooms after walls.
4. Prefer a proper type over per-element overrides.
5. Treat Revit warnings as defects: report them, do not hide them.
6. Change only what the user asked for.
