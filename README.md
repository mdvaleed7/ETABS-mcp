# OptiStruct ETABS (Native CSI Plugin + WPF Dashboard + Engineering Libraries + MCP)

Native **C#** platform combining out-of-process **.NET 10** MCP executables and **.NET 8** CSI-hosted plugins:
1. **Native CSI ETABS Plugin (`OptiStruct.CsiPlugin`)** implementing verified `ETABSv1.cPluginContract` (x64, `Private=False`, configurable `EtabsApiPath` for ETABS 22.7 / 23 / 24).
2. **Styled framework WPF MVVM Engineering Dashboard (`OptiStruct.Desktop`)** with 15 modular views, Light/Dark themes, and zero API/math logic in code-behind.
3. **Independent Structural Engineering Libraries (`OptiStruct.Core`, `OptiStruct.Engineering`)** covering RCC, Steel, Foundation, Seismic, Structural QA, and numerical mechanics across strictly isolated **IS/BIS**, **ACI/AISC**, and **Eurocode** standards.
4. **Verified ETABS API Gateway (`OptiStruct.Etabs`)** with serialized COM transport, return-code validation, centralized SI unit conversion, model-lock guards, dry-run previews, and JSONL audit logging.
5. **Unified MCP Servers (`OptiStruct.MCP` + preserved `EtabsMcp.Server` & `SafeMcp.Server`)** exposing a distinct unified source project and the packaged **78 ETABS** and **62 SAFE** tools, completely independent of WPF.

See [AUDIT_REPORT.md](docs/engineering/AUDIT_REPORT.md) and [INSTALL_AND_DEV_GUIDE.md](docs/engineering/INSTALL_AND_DEV_GUIDE.md) for the complete Stage 1 defect audit, verified `ETABSv1.dll` signatures, ETABS 22.7/24 installation steps, and Codex MCP configuration.

See [MASTER_PLATFORM_AUDIT.md](docs/engineering/MASTER_PLATFORM_AUDIT.md) for the Phase 0 inventory, evidence and prioritized findings. The verified Skills catalog is in [`.agents/skills/README.md`](.agents/skills/README.md).

For native ETABS and SAFE plugin development, API discovery, controlled host validation, and packaging, see [PLUGIN_SDK.md](docs/engineering/PLUGIN_SDK.md). Reusable Codex guidance is in `.agents/skills/`.

## Master Solution (`OptiStruct.ETABS.sln` — 12 Projects)

```powershell
dotnet build OptiStruct.ETABS.sln -c Release --nologo
dotnet test OptiStruct.ETABS.sln -c Release --no-build --nologo
```

See [client setup, GUI boundaries, and compact result paging](docs/engineering/MCP_CLIENT_AND_COMPACT_RESULTS.md).

**Version 3.0.3:** [compact read-only engineering context](docs/engineering/MCP_CONTEXT_V3_0_3.md) adds one tool each for ETABS and SAFE. Profile counts ETABS 78/26/17 and SAFE 62/22/15 (all/review/results). Native validation is limited to the witnessed ETABS 24 and SAFE 22.7 contexts; engineering adequacy, other versions and signed-in client integration are NOT CHECKED.

> **Native GUI reload correction:** [technical evidence and limits](docs/engineering/NATIVE_WPF_RELOAD.md). The generated native default is styled framework-only NativeWpf; WPF-UI 4.3.0 remains standalone-only because the metadata collision was reproduced on repeat load. The integrated OptiStruct.CsiPlugin dashboard also uses window-scoped framework WPF and typed ETABS API dispatch. Repeated actual ETABS 24 native launches/refresh and SAFE 22 generated native sample launches were verified on disposable models; see release notes for the exact bounded scope.

## Legacy Single-File MCP Suite (`src-dotnet/EtabsMcp.sln`)

| Project | Output | Purpose |
|---|---|---|
| `src-dotnet/EtabsMcp.Server` | `etabs-mcp.exe` | **78 registered ETABS tools** + shared COM adapter (`ETABSv1.Helper`, `CSI.ETABS.API.ETABSObject`), JSON-RPC 2.0 stdio transport, interactive AI client installer (`--install`), and NativeWpf native candidate + WPF-UI standalone GUI builder (`--safe --stdio` is supported for direct sessions; install the standalone SAFE executable) |
| `src-dotnet/SafeMcp.Server` | `safe-mcp.exe` | **62 registered CSI SAFE slab & foundation tools** (`SAFEv1.Helper`, `CSI.SAFE.API.ETABSObject`) + dedicated `"csi-safe"` installer |
| `src-dotnet/EtabsMcp.Tests` | xUnit suite | xUnit tests covering ETABS v22–v24, SAFE v20–v24, verified `ETABSv1.dll`/`SAFEv1.dll` enums, IS 1893 drift, soil bearing/punching/deflection/pile checks, session-safe detach, installer merges, and NativeWpf and standalone WPF-UI scaffold compilation and contract inspection against installed CSI API DLLs |

## Quick Start - one Windows x64 installer for ETABS and SAFE

**[Download OptiStruct-MCP-Setup.exe](https://github.com/mdvaleed7/ETABS-mcp/releases/latest/download/OptiStruct-MCP-Setup.exe)** | [Latest release notes, SHA-256 and third-party notices](https://github.com/mdvaleed7/ETABS-mcp/releases/latest).

Double-click the single setup, select ETABS, SAFE, or both, and explicitly choose the AI clients you use: Claude Desktop, Claude Code, OpenAI Codex CLI, Google Gemini CLI, Google Antigravity, Cursor. Blank cancels; setup never launches CSI or runs analysis. Existing installations use the same per-product paths and independent client registrations. Close selected AI clients before configuring them. Backups are kept; a failed product is rolled back where safe. Restart clients after successful setup.

```powershell
.\OptiStruct-MCP-Setup.exe --install --apps etabs,safe --clients claude,codex
.\OptiStruct-MCP-Setup.exe --verify-payloads
.\OptiStruct-MCP-Setup.exe --uninstall --apps safe --clients codex
```

Uninstall removes only the selected registrations, leaving runtime files and other products/clients intact. The setup embeds both self-contained .NET 10 Windows x64 payloads and verifies their SHA-256 before installing. It is unsigned; Windows may show a warning. Verify release SHA-256 and source before deciding to run it. Licensed CSI software is separate. The optional integrated ETABS dashboard is not distributed in 3.0.3; it requires the vendor-compatible .NET 8 desktop runtime and separate qualification; it is preliminary engineering review, not qualified final design.

Advanced manual runtimes (not separate setup downloads): [etabs-mcp.exe](https://github.com/mdvaleed7/ETABS-mcp/releases/latest/download/etabs-mcp.exe) (78 tools), [safe-mcp.exe](https://github.com/mdvaleed7/ETABS-mcp/releases/latest/download/safe-mcp.exe) (62 tools). The unified OptiStruct project is a distinct source project, not installed by this setup. For compatible local stdio clients use absolute runtime paths and `--stdio`. `--no-auto-attach` disables implicit attachment until explicit connect. See [client setup details](docs/engineering/MCP_CLIENT_AND_COMPACT_RESULTS.md) and [model and plugin safety guide](docs/engineering/MCP_MODEL_SAFETY.md). The default is read-only; writes and plugin builds require explicit scope and review.

**Build:** **.NET 10 SDK** (e.g. `10.0.405`) is required to build the MCP servers, tests, and setup from source, and also covers compiling `net8.0-windows` native plugins. If running `build_and_verify_plugin` against a separate .NET 8 SDK on `PATH`, the minimum supported version is **.NET SDK 8.0.300+** because the build verifier uses MSBuild `-getResultOutputFile` (introduced in 8.0.3xx; earlier 8.0.1xx/8.0.2xx SDKs do not support it). Follow [release procedure](docs/engineering/MCP_RELEASE_GATE.md) for reproducible single setup publishing.

**Plugin build gate:** Default installer registrations (`OptiStruct-MCP-Setup.exe` / `--install`) are intentionally read-only and do **not** pass `--plugin-workspace` or `--trusted-plugin-project`. To scaffold and build a native plugin through MCP, start a separate server session with `--plugin-workspace "<dir>"`, review every generated file, then **restart** the server with both `--plugin-workspace "<dir>"` and `--trusted-plugin-project "<csproj>"` before calling `etabs_build_and_verify_plugin` or `safe_build_and_verify_plugin`.

The new context tool is separate from the prior categories below.

## CSI ETABS Tool Categories (`etabs-mcp.exe` — 78 Tools)
- **Model & Session Control (7):** `etabs_connect` (v22/v23/v24 attach-first + opt-in version launch, detach-only—never calls `ApplicationExit`), `etabs_get_status`, `etabs_new_model`, `etabs_open_model`, `etabs_save_model`, `etabs_close_model`, `etabs_set_units`
- **Geometry, Stories & Grids (11):** points, frames, areas, delete (`DeleteSpecialPoint` for points), `SetStories_2`, `SetGridSysCartesian_1`
- **Properties, Assignments & Stiffness Modifiers (16):** materials, frame/area sections (`eShellType.Membrane = 3`), releases, diaphragms, pier/spandrel labels, ACI 318 / IS 456 / IS 16700 8-element frame & 10-element area stiffness presets
- **Loads, Analysis & Results (16):** patterns, cases, combos, point/frame/area loads, run analysis, active DOF, displacements, reactions, frame forces, base reactions
- **Seismic — IS 1893:2016 (7):** modal cases, RSA (`U1`/`U2` at `0°`), 90% modal mass participation check, strict signed `0.004h` story drift verification, story forces, `SF = Z*I*g/(2R)`
- **Design, Database Tables, Selection & Guarded Raw API (13):** steel/concrete design, interactive table read/stage/apply, selection/groups, `etabs_call_api` (blocks `ApplicationExit`/`ApplicationStart`/`Hide`/`Unhide` and private/dunder traversal)
- **Native CSI Plugin & WPF-UI 4.3.0 GUI Builder (7):** `etabs_inspect_oapi_dll`, `etabs_inspect_table_schema`, `etabs_wpfui_list_controls`, `etabs_wpfui_get_snippet`, `etabs_scaffold_native_plugin`, `etabs_build_and_verify_plugin`, `etabs_get_plugin_dev_guide`

The new SAFE context tool is separate from the prior categories below.

## CSI SAFE Tool Categories (`safe-mcp.exe` — 62 Tools)
- **Session & Model Control (7):** `safe_connect` (v20–v24 via `CSI.SAFE.API.ETABSObject` + `SAFEv1.Helper`), `safe_get_status`, `safe_new_model`, `safe_open_model` (`.FDB`), `safe_save_model`, `safe_close_model`, `safe_set_units`
- **Slabs, Mats, Footings, Soil & Pile Springs (10):** `safe_define_slab_property` (`Slab=0, Drop=1, Ribbed=3, Waffle=4, Mat=5, Footing=6`), `safe_define_soil_subgrade` (raw `NonlinearOption3` is not independently qualified as physical soil mode; verify the native table), `safe_define_point_spring` (6-DOF pile springs), `safe_define_line_spring`, materials & frame sections
- **Geometry, Openings, Supports & Cracked Modifiers (11):** slab/mat/footing areas, openings (`AreaObj.SetOpening`), pile/soil assignments, restraints, 10-element cracked slab/mat presets
- **Loads & Nonlinear Soil Uplift (6):** patterns (incl. `WaterloadPressure`, `Buoyancy`, `Settlement`, `Creep`, `Shrinkage`, `Prestress`), `NonlinearStatic` cases for compression-only soil uplift, combos, area/point/frame loads
- **Analysis, Slab Design & Foundation Checks (15):** `safe_check_slab_deflection` (`L/divisor` + differential settlement), `safe_check_soil_bearing` (peak pressure vs. allowable SBC + uplift node count), `safe_check_punching_shear` (`D/C <= 1.0` + `N/C` screening), `safe_check_pile_reactions` (compression + tension uplift limits), `safe_get_area_forces`, `safe_run_slab_design`, `safe_get_slab_design_results` (`DesignConcreteSlab.GetSummaryResultsFlexureAndShear`), `safe_get_design_strips`, `safe_get_tendons`
- **Database Tables, Guarded API & Native WPF-UI Plugin Builder (12):** table read/edit, guarded `safe_call_api`, and the 7 merged `WPF-UI 4.3.0` (`https://github.com/lepoco/wpfui`) CSI SAFE plugin authoring tools

## Prerequisites
- **Windows x64** with **CSI ETABS (v22–v24)** and/or **CSI SAFE (v20–v24)** installed for live COM automation
- **.NET 10 SDK** to build the `net10.0` MCP servers, tests, and setup from source (also covers compiling `net8.0-windows` CSI native plugin templates and MSBuild `-getResultOutputFile`)
- **Minimum .NET SDK for `build_and_verify_plugin`:** **.NET SDK 8.0.300+** if invoking `dotnet build` with a standalone .NET 8 SDK instead of .NET 10 SDK (`-getResultOutputFile` was added in 8.0.3xx). Published single-file MCP executables are self-contained.
