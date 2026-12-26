---
name: csi-native-plugin
description: Build or review an ETABS or SAFE native C# plugin with installed CSI API signatures, scaffolding, and observed host validation.
---

# CSI native plugin

Read the project AGENTS.md and engineering rules. Establish product, installed version, and the precise plugin requirement. Search `etabs_inspect_oapi_dll` or `safe_inspect_oapi_dll` against the exact version. Verify needed signatures in the installed DLL and official local help. Check `target_version` in every plugin build. Do not infer missing support or assume ETABS and SAFE expose identical methods.

Use the simplest suitable native plugin template (`model-audit` for ETABS, `foundation-results` for SAFE, `summary`, or `results`/`dashboard`/`report`; note that `loads`, `modification`, `design`, and `optimization` are read-only model-inventory stubs only). Use the `cSapModel` and callback passed to native `Main`. Keep WPF inside the CSI host on framework controls and window scoped resources. Do not put WPF-UI into a host-loaded plugin. Do not distribute CSI assemblies.

Default installers do not pass `--plugin-workspace` or `--trusted-plugin-project`. Start the server with `--plugin-workspace <dir>` to scaffold, review every generated file, then restart with both `--plugin-workspace <dir>` and `--trusted-plugin-project <csproj>` before calling `build_and_verify_plugin`. Ensure `.NET SDK 8.0.300+` (or `.NET 10 SDK`, required to build the server itself) is on `PATH` because `build_and_verify_plugin` relies on MSBuild `-getResultOutputFile`.

Compile and inspect contract and dependencies. Then test a disposable model. Observe the plugin window in CSI itself. Test filtering, navigation, error and refresh states, export, resize, close, and a second launch. Record actual owner, DPI, hashes and callback outcome. Remove only the temporary registration.

Separate API signature, documentation, compilation, runtime, CSI host, GUI, and independent engineering evidence. A successful host launch does not establish engineering capacity or code acceptance. Missing prerequisites remain unavailable.
