# OptiStruct ETABS — Stage 1 Repository Audit & Defect Report

**Audit Date:** 2026-12-22  
**Audited Repository:** `ETABS-mcp` (HEAD `be80efe`, branch `main`)  
**Audited Local CSI Runtime:** `C:\Program Files\Computers and Structures\ETABS 24\ETABSv1.dll` (`AssemblyVersion 1.0.0.0`, `FileVersion 2.17.0.0`, `PublicKeyToken=453d728ef24c6f5e`, `TargetFramework=.NETStandard,Version=v2.0`)  
**Target Environment Check (`ETABS 22.7`):** `C:\Program Files\Computers and Structures\ETABS 22\` on this workstation contains licensing files only (`CSiLicensing/`, `level.txt`, `lservrc`) and **no** `ETABS.exe` or `ETABSv1.dll`. Compilation and reflection verification were performed against installed `ETABS 24\ETABSv1.dll` (which preserves the identical `.NETStandard 2.0` `ETABSv1.cPluginContract` ABI used by ETABS 22.7/23/24); live in-process plugin loading inside `ETABS 22.7` remains pending until executed on a host with ETABS 22.7 installed.

---

## 1. Baseline Repository Inventory

- **Solution:** `src-dotnet/EtabsMcp.sln`
- **Projects:**
  1. `src-dotnet/EtabsMcp.Server` (`net8.0`, Exe `etabs-mcp`, `TreatWarningsAsErrors=true`) — 77 ETABS MCP tools + 61 CSI SAFE MCP tools + WPF-UI plugin scaffolder + client installer.
  2. `src-dotnet/SafeMcp.Server` (`net8.0`, Exe `safe-mcp`) — standalone CSI SAFE MCP wrapper.
  3. `src-dotnet/EtabsMcp.Tests` (`net8.0`, xUnit 2.9.2) — **17/17 passing** baseline unit tests.
- **CI:** `.github/workflows/ci.yml` (renamed from `shutdown.yml`) runs `dotnet test OptiStruct.ETABS.sln -c Release --nologo` on `windows-latest`.

---

## 2. Verified Defects & Architectural Gaps

| ID | Severity | Affected Files | Technical Explanation | Recommended Correction |
|---|---|---|---|---|
| **AUD-01** | **P0 — Critical** | Repository-wide | No native CSI ETABS plugin (`OptiStruct.CsiPlugin`), no MVVM WPF dashboard (`OptiStruct.Desktop`), no decoupled engineering libraries (`OptiStruct.Core`, `OptiStruct.Engineering`), no application/audit service layer (`OptiStruct.Application`), and no strongly architected ETABS gateway (`OptiStruct.Etabs`). `CsiPluginBuilderTools` only scaffolds external templates and is not itself an ETABS plugin. | Refactor into the 8-project `OptiStruct.ETABS` modular solution (`OptiStruct.Core`, `OptiStruct.Application`, `OptiStruct.Engineering`, `OptiStruct.Etabs`, `OptiStruct.MCP`, `OptiStruct.Desktop`, `OptiStruct.CsiPlugin`, `OptiStruct.Tests`) while preserving all 77 ETABS + 61 SAFE existing MCP tools. |
| **AUD-02** | **P0 — Critical** | `src-dotnet/EtabsMcp.Server/ComEtabsAdapter.cs` | **Missing COM Threading & Concurrency Serialization.** `ComEtabsAdapter` performs late-bound COM `InvokeMember` calls with zero synchronization lock (`SemaphoreSlim` / gate). Concurrent requests from an MCP agent and/or WPF UI refresh can trigger `RPC_E_CALL_REJECTED`, `RPC_E_WRONG_THREAD`, or inconsistent ETABS state. | Serialize all COM invocations in both `ComEtabsAdapter` and the new `OptiStruct.Etabs` `EtabsApiGateway` through an explicit synchronization gate (`SemaphoreSlim` / lock) and marshal WPF plugin UI onto the STA thread cleanly. |
| **AUD-03** | **P1 — High** | `src-dotnet/EtabsMcp.Server/EtabsToolHandlers.LoadsAnalysisResults.cs` (`L197–L292`), `EtabsConstants.cs` | **Verified `eItemType` vs `eItemTypeElm` Enum Mismatch Bug.** Reflection against `ETABSv1.dll` proves `Results.JointDispl`, `Results.JointReact`, and `Results.FrameForce` require `eItemTypeElm` (`ObjectElm=0, Element=1, GroupElm=2, SelectionElm=3`), whereas the handler passed `eItemType` (`Objects=0, Group=1, SelectedObjects=2`). Requesting `"Group"` actually passed `1` (`Element`) instead of `2` (`GroupElm`), and `"SelectedObjects"` passed `2` (`GroupElm`) instead of `3` (`SelectionElm`). | Add verified `ItemTypeElm` mapping (`Object/ObjectElm=0, Element=1, Group/GroupElm=2, SelectedObjects/SelectionElm=3`) in `EtabsConstants.cs` and use it in all `cAnalysisResults` queries (`JointDispl`, `JointReact`, `FrameForce`, `AreaForceShell`, `AreaStressShell`). |
| **AUD-04** | **P1 — High** | `src-dotnet/EtabsMcp.Server/EtabsToolHandlers.LoadsAnalysisResults.cs` (`L513–L536`) | **Misleading / Non-Writing Implementation in `etabs_set_is1893_seismic_params`.** Despite the tool name `set_is1893_seismic_params` and parameter `apply_scale_to_rsa = true`, it never invoked ETABS to update any RSA scale factor, and used a coarse step-function damping factor instead of IS 1893:2016 Table 3 linear interpolation. | Fix damping interpolation to exact IS 1893:2016 Table 3 piecewise-linear interpolation, clearly report `applied_to_model: false` when only computing parameters (never misrepresenting a calculation as a model write), and route actual RSA scaling through verified `OptiStruct.Etabs` / `OptiStruct.Engineering` services. |
| **AUD-05** | **P1 — High** | `src-dotnet/EtabsMcp.Server/ComEtabsAdapter.cs` (`L319–L332`) | **False-Positive `HasComMethod`.** Returns `true` for *any* method name on Windows whenever `Marshal.IsComObject(target)` is true, even if the method does not exist on the target COM interface. | Query COM `IDispatch` (`Type` metadata or `GetIDsOfNames` / explicit method probing) rather than blindly returning `true` for all COM objects. |
| **AUD-06** | **P1 — High** | `src-dotnet/EtabsMcp.Server/EtabsToolHandlers.GeometryAndProps.cs` (`L70–L199`) | **Silent Exception Swallowing in Model Readback.** `GetAllPoints`, `GetAllFrames`, `GetAllAreas`, and `GetMaterials` wrap per-object COM readbacks in bare `catch { }` blocks, silently emitting `(0, 0, 0)` coordinates or empty section names without returning partial-failure diagnostics or warnings. | Track and return `warnings` / `failed_objects` counts on every partial readback failure in `EtabsToolHandlers`, and enforce strict non-zero return-code verification in `OptiStruct.Etabs`. |
| **AUD-07** | **P1 — High** | `src-dotnet/EtabsMcp.Server/EtabsToolHandlers*.cs` | **Missing Units on Numeric MCP Outputs & Imperial Defaults.** Displacements, reactions, frame forces, coordinates, and stories are returned as bare numbers without declaring the active ETABS display units (`kN_m_C`, `kN_mm_C`, etc.); `NewModel` defaults to `kip_ft_F` and `DefineFrameSection` defaults to `24x12` inches. | Build centralized SI unit conversion (`OptiStruct.Core.Units`) and include explicit `units` metadata on every numerical MCP payload and engineering result. |
| **AUD-08** | **P1 — High** | `src-dotnet/EtabsMcp.Server/McpStdioServer.cs` | **No Dry-Run Preview, No Write Audit Log, No Read-Only vs. Write Classification.** Modifying and destructive tools (`delete_object`, `delete_results`, `close_model`, `apply_table_edits`, `assign_*`, `define_*`) lack read-only/write metadata, model-lock pre-checks, dry-run preview support, and persistent audit logging. | Implement `IAuditLogger` + `DryRun` preview support across `OptiStruct.Application`, `OptiStruct.Etabs`, and `OptiStruct.MCP`, attach explicit `operationMode` (`read_only` vs `modifies_model`) and `units` to all OptiStruct MCP tool responses, and block destructive operations unless explicitly confirmed (and never expose `ApplicationExit`). |
| **AUD-09** | **P1 — High** | `src-dotnet/EtabsMcp.Server/McpStdioServer.cs` | **Missing Core Structural Inspection, Shell Results, Disconnect & Engineering QA Tools.** No `disconnect` tool, no readback of assigned joint/frame/area loads, no shell force/stress extraction (`AreaForceShell` / `AreaStressShell`), no Model QA engine, and no independent RCC/Steel/Foundation/Seismic design check tools. | Implement full readback & shell extraction in `OptiStruct.Etabs`, independent multi-code engines (IS/BIS, ACI/AISC, Eurocode) in `OptiStruct.Engineering`, and expose all structured tool groups in `OptiStruct.MCP`. |
| **AUD-10** | **P2 — Medium (Resolved)** | `.github/workflows/ci.yml` | Misleading workflow filename (`shutdown.yml`) covering only legacy `EtabsMcp.sln`. | Renamed to `.github/workflows/ci.yml` and updated to build and test the complete `OptiStruct.ETABS.sln` (all 11 projects) cleanly on `windows-latest` without requiring proprietary `ETABSv1.dll`. |

---

## 3. Verified CSI `ETABSv1.dll` Native Plugin Contract

Directly reflected from `C:\Program Files\Computers and Structures\ETABS 24\ETABSv1.dll`:

- **Assembly:** `ETABSv1, Version=1.0.0.0, Culture=neutral, PublicKeyToken=453d728ef24c6f5e`
- **Target Framework:** `.NETStandard,Version=v2.0` (compatible with .NET 8 `net8.0-windows` x64 host processes)
- **Plugin Interface:** `ETABSv1.cPluginContract`
  - `void Main(ref cSapModel SapModel, ref cPluginCallback ISapPlugin)`
  - `int Info(ref string Text)`
- **Callback Interface:** `ETABSv1.cPluginCallback`
  - `void Finish(int iVal)` (MUST be called when the plugin completes or its non-modal window closes)
  - `int ErrorFlag { get; }`
  - `bool Finished { get; }`
- **Registration Rule:** Class must be public, named `cPlugin` (by CSI convention), implement `ETABSv1.cPluginContract`, target `x64`, enable `<EnableDynamicLoading>true</EnableDynamicLoading>`, copy third-party dependencies (`<CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>`), and NEVER copy `ETABSv1.dll` (`<Private>False</Private>`, `<ExcludeAssets>runtime</ExcludeAssets>`).
