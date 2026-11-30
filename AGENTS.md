# Working on this repository

For coding agents (Cursor, Claude Code, Codex) changing this repo. If you are an agent *using* the MCP tools to model in Revit, read `server/guides/modelling.md` instead.

## How a tool call travels

```
MCP client ──stdio──> server/ (Node, TypeScript)  server/src/tools/<tool>.ts
            ──JSON-RPC over 127.0.0.1:8080, with session token──>
plugin/ (Revit add-in)  SocketService → CommandManager → command registry
            ──> commandset/ or mep-commandset/  Commands/<X>Command.cs  (ExternalEventCommandBase, from RevitMCPSDK)
            ──ExternalEvent.Raise──> Services/<X>EventHandler.cs  Execute(UIApplication)  ← the only place the Revit API runs
```

Adding a tool touches four places, and all four must agree on names and fields:
1. `server/src/tools/<tool>.ts`: the zod schema and the description agents read. It is picked up automatically by `tools/register.ts`.
2. `commandset/Commands/<X>Command.cs`: parses `parameters`, raises the event, waits.
3. `commandset/Services/<X>EventHandler.cs`: the Revit work.
4. `command.json`: registers the command name with the add-in.

## Revit API rules (every handler)

1. **Main thread only.** Touch the Revit API only inside `IExternalEventHandler.Execute`. Never from the socket thread, a `Task`, or a timer.
2. **Revit can be busy.** External events run only when the user is not mid-edit and no dialog is open. The command waits about 10 s (`RaiseAndWaitForCompletion(10000)`), then reports a timeout while the handler may still run later. Do not do work that is unsafe to finish after the caller gave up.
3. **One call = one undo step.** Wrap a whole call in one `Transaction` named in plain English (`"MCP: Create walls"`), or a `TransactionGroup` + `Assimilate()` for several. Not one transaction per item. If any item fails, roll back and report, unless the tool explicitly offers partial results and reports them per item.
4. **Never show UI in a command path.** No `TaskDialog`, no `MessageBox`. A dialog blocks Revit and every later MCP call until a human closes it. Report the error in the result instead. (Several existing handlers still call `TaskDialog.Show`; remove it when you touch them.)
5. **Handle failures in code.** Set an `IFailuresPreprocessor` (`transaction.GetFailureHandlingOptions().SetFailuresPreprocessor(...)`). Collect warning text and element ids, delete warnings, roll back on errors, and return both in the result. See `CreateRoomEventHandler.cs` for a working preprocessor.
6. **Units at the boundary.** Revit's internal length unit is feet; angles are radians. Tools take millimetres and degrees. Convert once, at the edge, preferably with `UnitUtils.ConvertToInternalUnits(value, UnitTypeId.Millimeters)`. Say the unit in every schema field and every result.
7. **Identify, never guess.** Resolve levels and types by id or exact name. If not found, fail and list the candidates. No "nearest level", no "first type", no defaults that create a real element of the wrong kind.
8. **64-bit ids.** `ElementId.Value` is `long` from Revit 2024. Use `GetValue()` (returns `long`) from `commandset/Utils/ElementIdExtensions.cs` in new code. `GetIntValue()` truncates on large models; do not add new uses.
9. **Activate symbols** (`symbol.Activate()`) before placing a family instance, inside the transaction.
10. **Deletion cascades.** `Document.Delete` returns every id it removed, including hosted and dependent elements. Return that list, not just the count.
11. **Worksharing.** In a workshared model, editing elements owned by others fails. Check `WorksharingUtils.GetCheckoutStatus` and report the owner rather than throwing.
12. **English, plain words** in transaction names, messages and descriptions.

## Results and errors (server side)

- A tool that fails returns `isError: true` with a message that says what to do next. `"Successfully created 0 element(s)"` is a failure, not a success.
- Return ids, counts, units and warnings. The agent compares the count it asked for with the count it got.
- Do not swallow exceptions into a success-shaped message.

## Keep the agent guidance true

Agents learn the tools from three places. When you change how a tool behaves, update all three in the same PR:
1. the tool's description and field descriptions in `server/src/tools/<tool>.ts`;
2. `server/guides/modelling.md` (section 3 lists every current trap: remove a trap when you fix it);
3. any Skill in `server/skills/*/SKILL.md` that calls the tool.

`server/test/guidance/guidance.test.ts` fails if a guide names a tool that does not exist.

## Multi-version builds

- The add-in targets Revit 2020–2027: net48 for 2020–2024, net8 for 2025–2026, net10 for 2027. Configurations are `Debug R20` … `Debug R27`.
- Version-specific API goes behind the compile symbols already in use: `REVIT2022_OR_GREATER`, `REVIT2023_OR_GREATER`, `REVIT2024_OR_GREATER`, `REVIT2027_OR_GREATER`.
- Build at least the newest year and one net48 year before calling C# work done:

```bash
dotnet build commandset/RevitMCPCommandSet.csproj -c "Debug R27"
dotnet build plugin/RevitMCPPlugin.csproj -c "Debug R24"
```

C# only builds on Windows with the Revit API packages restored. If you cannot build, say so in the PR.

## Server

```bash
cd server && npm ci && npx tsc --noEmit && npm test
```

## Security (do not weaken)

- The socket binds 127.0.0.1 only and every request must carry the session token (`plugin/Core/SessionToken.cs`, `server/src/utils/auth.ts`).
- `send_code_to_revit` stays off unless the user sets `"allowCodeExecution": true` in `Commands\security.json`.

## References

- Revit API Developer's Guide and API Reference: Revit Help (2027 edition), revitapidocs.com.
- RevitLookup, to see which `BuiltInParameter` a UI field maps to before writing a tool.
- Revit SDK samples, for working code.
