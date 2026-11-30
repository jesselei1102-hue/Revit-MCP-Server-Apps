---
name: revit-session-bootstrap
description: Start of any Revit modelling task. Confirms the model, collects levels and types, and states units before the first create or modify call.
---

# Revit session bootstrap

Run this once at the start of a modelling task, and again if the user switches model.

## Steps

1. **Which Revit.** Call `get_running_revit_instances`. If there is more than one, ask the user which one.
2. **Which model and view.** Call `get_current_view_info`. Note the document title and the active view.
3. **Levels.** Call `query_model` with `{ "input": { "searchScope": "AllViews", "categories": ["OST_Levels"], "maxResults": 0 } }`, then `get_element_data` on the ids with `parametersOutputType: "SpecificParameters"` and `specificParameterNames: ["Elevation"]`. Build a table: level name, id, elevation in mm, sorted by elevation.
4. **Types for this task.** Call `get_available_family_types` with only the categories the task needs (for example `["OST_Walls", "OST_Floors", "OST_Doors"]`). Keep: type id, family name, type name.
5. **Workshared or not.** No tool reports this yet. If the task edits existing elements or many elements, ask the user whether the model is workshared and whether they own the elements.
6. **Summarise to the user** before any write:
   - model and view;
   - the levels table;
   - the types you intend to use for each element, by name;
   - units: "I will give lengths in millimetres";
   - anything missing (a type the brief needs that the project does not have).
7. Wait for the user to confirm or correct the summary.

## Done when

The user has confirmed the model, and you hold a levels table and type ids for every category in the task. No element has been created or changed.

## Read next

- `revit-guide://modelling` (or `get_revit_guide` with `topic: "modelling"`) for the traps in each create tool.
