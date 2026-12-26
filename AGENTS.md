# `ETABS-mcp` — Permanent Engineering, OAPI & Security Standards (Pure C# / .NET 8)

Read [`PROJECT_CONTEXT.md`](docs/engineering/PROJECT_CONTEXT.md), [`ENGINEERING_DECISIONS.md`](docs/engineering/ENGINEERING_DECISIONS.md), [`VALIDATION.md`](docs/engineering/VALIDATION.md), [`VERIFICATION_MATRIX.md`](docs/engineering/VERIFICATION_MATRIX.md), and [`ROADMAP.md`](docs/engineering/ROADMAP.md) before editing.

## 1. Repository Role & Architecture
- **Role:** 100% native **C# (.NET 8)** **OptiStruct ETABS** platform (`OptiStruct.ETABS.sln`, 11 projects) integrating:
  - `OptiStruct.Core`, `OptiStruct.Engineering`, `OptiStruct.Application`, `OptiStruct.Etabs` (shared, UI-independent core/engineering/gateway/audit layers).
  - `OptiStruct.Desktop` (`net8.0-windows`, `framework WPF` MVVM dashboard with 15 modules).
  - `OptiStruct.CsiPlugin` (`net8.0-windows`, x64 native `ETABSv1.cPluginContract` plugin with configurable `EtabsApiPath` and `Private=False`).
  - `OptiStruct.MCP` (`optistruct-etabs-mcp.exe`, 31 OptiStruct + 77 legacy ETABS = 108 tools, zero WPF dependency).
  - Legacy `EtabsMcp.Server` (`etabs-mcp.exe`, 77 tools), `SafeMcp.Server` (`safe-mcp.exe`, 61 tools), `EtabsMcp.Tests`, and `OptiStruct.Tests`.
- **Solutions:** `OptiStruct.ETABS.sln` (master, 11 projects) and `src-dotnet/EtabsMcp.sln` (legacy 3-project subset). All projects enforce `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`.
- **Audit & Setup Docs:** See [`AUDIT_REPORT.md`](docs/engineering/AUDIT_REPORT.md) and [`INSTALL_AND_DEV_GUIDE.md`](docs/engineering/INSTALL_AND_DEV_GUIDE.md).

## 2. Mandatory CSI OAPI Verification Rules
- **Verify Every Method Against Installed DLLs (`ETABSv1.dll` / `SAFEv1.dll`):** Never invent API methods or port SAP2000-only methods without verifying exact reflection signatures and enum values.
- **Verified ProgIDs:**
  - ETABS: `CSI.ETABS.API.ETABSObject` + `ETABSv1.Helper` (fallback `CSI.ETABS.API.Helper`).
  - SAFE: `CSI.SAFE.API.ETABSObject` + `SAFEv1.Helper` (fallback `CSI.SAFE.API.Helper`).
- **Verified High-Risk Signatures & Enums:**
  - `FrameObj.SetModifiers`: 8 elements `[Area, As2, As3, Torsion, I22, I33, Mass, Weight]`.
  - `AreaObj.SetModifiers`: 10 elements `[F11, F22, F12, M11, M22, M12, V13, V23, Mass, Weight]`.
  - `ResponseSpectrum.SetLoads`: 7 args with string DOFs `["U1", "U2", "U3"]` and `0.0` angle for global `"U2"`.
  - `eShellType`: `1=ShellThin, 2=ShellThick, 3=Membrane, 6=Layered` (NEVER `5` for Membrane).
  - `eSlabType` (`SAFEv1.dll`): `Slab=0, Drop=1, Stiff_DO_NOT_USE=2, Ribbed=3, Waffle=4, Mat=5, Footing=6`.
  - `PropAreaSpring.SetAreaSpringProp` & `PropLineSpring.SetLineSpringProp`: `NonlinearOption3` = `0=Linear, 1=CompressionOnly, 2=TensionOnly`.
  - `DesignConcreteSlab.GetSummaryResultsFlexureAndShear`: 15 `ref` array arguments.
  - `cPropRebar`: read-only in ETABS OAPI; never fabricate a write method.

## 3. Native CSI Plugin GUI Standard
- **Styled framework-only NativeWpf** is the default native candidate; no global custom metadata or Wpf.Ui dependency. WPF-UI 4.3.0 is explicit standalone-only due to the reproduced isolated-load collision. See `docs/engineering/NATIVE_WPF_RELOAD.md`. WinForms and unstyled raw WPF remain unsupported.
- Plugins MUST target `net8.0-windows` (`x64`), set `<EnableDynamicLoading>true</EnableDynamicLoading>`, `<CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>`, `<Private>false</Private>` on `ETABSv1`/`SAFEv1`, use scoped native WPF resources, and call `ISapPlugin.Finish` once (0 on successful close, 1 on failed startup).

## 4. Security & Session-Safety Invariants
- **Never Close User-Owned CSI Sessions:** `Detach()` and `Dispose()` MUST only call `Marshal.ReleaseComObject`, NEVER `ApplicationExit`.
- **Guarded Reflection:** `interface_path` segments and `method_name` MUST match `^[A-Za-z][A-Za-z0-9_]*$`; `*_call_api` MUST block `ApplicationExit`, `ApplicationStart`, `Hide`, and `Unhide`.
- **Model Protection:** Never execute write, unlock, delete, analysis, or save operations against production `.edb`/`.fdb` models without disposable copies and explicit user approval.

## 5. Mandatory Build & Test Gate
- **Minimum .NET SDK:** `.NET 10 SDK` (e.g. `10.0.405`) is required to build/test the `net10.0` MCP servers and setup from source (also covers `net8.0-windows` plugin builds). Running `build_and_verify_plugin` against a separate `.NET 8 SDK` requires **`.NET SDK 8.0.300+`** for MSBuild `-getResultOutputFile`.
- **MCP Plugin Build Gate:** Default installers omit `--plugin-workspace` and `--trusted-plugin-project`; scaffolding requires `--plugin-workspace <dir>`, and building requires reviewing generated files then restarting with both `--plugin-workspace <dir>` and `--trusted-plugin-project <csproj>`.
```powershell
dotnet test OptiStruct.ETABS.sln -c Release --nologo
```
- **Honest Reporting:** Distinguish `ETABSv1.dll`/`SAFEv1.dll` metadata verification + offline synthetic-contract/mocked xUnit PASS from live COM runtime execution inside an open ETABS/SAFE model.
- Default branch: `main`.
