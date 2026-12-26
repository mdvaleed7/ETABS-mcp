# ETABS and SAFE native plugin SDK

## Scope

This SDK improves the existing MCP servers, native `.NET 8` project generator, CSI API reflection and WPF patterns. Use `etabs_*` or `safe_*` tools for the product selected in your requirement. MCP control, a standalone OAPI process and a native CSI plugin have separate lifetimes. A native plugin receives `cSapModel` in `Main`. Avoid an unnecessary second connection.

## Minimum .NET SDK

- **Plugin builds via `build_and_verify_plugin`:** requires **.NET SDK 8.0.300+** (minimum) because `build_and_verify_plugin` uses MSBuild `-getResultOutputFile`, which arrived in the `8.0.3xx` feature band (earlier `8.0.1xx`/`8.0.2xx` SDKs fail early with a clear SDK error).
- **Building the MCP servers from source:** requires **.NET 10 SDK** (`net10.0`), which also covers compiling `net8.0-windows` plugins and supports `-getResultOutputFile`.

## From requirement to build

1. Identify CSI product, installed major version, needed read or write behavior, exact outputs, cases, units, sign convention, user acceptance tests and engineering limits.
2. Search installed product API metadata with `inspect_oapi_dll(query, version, library, offset)`. Use `product` for the product DLL and `common` for `CSiAPIv1.dll`. The index reports assembly, SHA256, installed host and API versions, framework, reflection signatures and enum members. The ranking offers leads, not verified usage examples. Check required methods against the matching installed CSI help and preserve each `ref` and `out` argument.
3. Check live table keys, fields, units, versions, editability and output selection using `inspect_table_schema`. Empty display rows can mean output is unselected or prerequisite analysis or design is missing. They do not imply a zero result.
4. Choose a small template. `model-audit` is ETABS specific, `foundation-results` is SAFE specific. `results`, `dashboard`, and `report` are read-only previews. `loads`, `modification`, `design`, and `optimization` are read-only inventory starters that only list model data (they do not generate loads, modify models, design a structure, or optimize). Keep their template names and replace their stub logic with product- and project-specific implementation.
5. Start the MCP server with `--plugin-workspace <dir>` (default installers omit plugin build flags), then call `scaffold_native_plugin` into a new directory under that workspace. Review every generated file and project reference. Use framework only `NativeWpf` in CSI. WPF-UI is standalone only due the observed isolated load issue. Keep vendor CSI DLLs in the licensed product install. `target_version` must match the installed major version.
6. Review the project, then restart the MCP server with `--plugin-workspace <dir>` and `--trusted-plugin-project <csproj>` for that exact generated `.csproj`, and call `build_and_verify_plugin` with `project_path`, `configuration`, and `target_version`. Review compiler diagnostics, exact output, architecture, plugin contract, dependencies and hash. Compiler success alone does not establish that the host can load it.

## Native host review

Open a disposable CSI model and register only its fresh plugin build. Capture the CSI owned window in the host. Exercise live model read, navigation, search, empty and missing results, resize, light and dark theme, HTML export, close and second open. Confirm `Finish` is called exactly once. Remove the exact temporary registration. Never test modification against an original model. Read the API return code and output back from the same synthetic model.

ETABS and SAFE emit distinct schemas. Inspect tables on the target version each time. Check complete array lengths and duplicate keys. For safe pressure integration, map each value to its location and tributary area, keep the native sign convention explicit, and reconcile the sum with a separate equilibrium reference.

## Tests and evidence

`dotnet test OptiStruct.ETABS.sln -c Release` is the primary repository gate. `qa/native-wpf-reload` checks isolated context loading in a standalone test. It cannot prove CSI host safety. `qa/host-lab` is a locally run, constrained synthetic fixture. Package using `qa/host-lab/Package.ps1` only with a saved successful Release build response.

Label findings precisely. DLL reflected, help reviewed, compilation passed, standalone runtime passed, native CSI host loaded, GUI observed, engineering result compared. A model read or equilibrium check does not verify code capacity or complete design.

## Boundaries

No MCP tool executes arbitrary shell input. Workspace, build and registration changes must be scoped to disposable reviewed projects. No remote merge or default branch change is part of branch review. Save application files before replacing loaded DLLs. The SDK source and plugins carry no CSI vendor DLLs or user models.
