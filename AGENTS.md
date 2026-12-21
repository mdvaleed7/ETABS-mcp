# `ETABS-mcp` — Permanent Engineering, OAPI & Security Standards (Pure C# / .NET 8)

Read [`PROJECT_CONTEXT.md`](docs/engineering/PROJECT_CONTEXT.md), [`ENGINEERING_DECISIONS.md`](docs/engineering/ENGINEERING_DECISIONS.md), [`VALIDATION.md`](docs/engineering/VALIDATION.md), [`VERIFICATION_MATRIX.md`](docs/engineering/VERIFICATION_MATRIX.md), and [`ROADMAP.md`](docs/engineering/ROADMAP.md) before editing.

## 1. Repository Role & Architecture
- **Role:** 100% native **C# (.NET 8)** zero-dependency MCP JSON-RPC 2.0 server suite for **CSI ETABS (v22–v24)** (`etabs-mcp.exe`, 77 tools) and **CSI SAFE (v20–v24)** (`safe-mcp.exe`, 61 tools), with merged **WPF-UI (`lepoco/wpfui` 4.3.0)** native CSI plugin scaffolding and verification tools.
- **Solution:** `src-dotnet/EtabsMcp.sln` (`EtabsMcp.Server`, `SafeMcp.Server`, `EtabsMcp.Tests`) with `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`.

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
- **WPF UI (`lepoco/wpfui`, NuGet `WPF-UI 4.3.0`, MIT)** is the sole GUI framework for scaffolded CSI plugins (`WinForms` and unstyled raw `WPF` are removed).
- Plugins MUST target `net8.0-windows` (`x64`), set `<EnableDynamicLoading>true</EnableDynamicLoading>`, `<CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>`, `<Private>false</Private>` on `ETABSv1`/`SAFEv1`, inject `ThemesDictionary` + `ControlsDictionary` at Window scope before `InitializeComponent()`, and call `ISapPlugin.Finish(0)` on close.

## 4. Security & Session-Safety Invariants
- **Never Close User-Owned CSI Sessions:** `Detach()` and `Dispose()` MUST only call `Marshal.ReleaseComObject`, NEVER `ApplicationExit`.
- **Guarded Reflection:** `interface_path` segments and `method_name` MUST match `^[A-Za-z][A-Za-z0-9_]*$`; `*_call_api` MUST block `ApplicationExit`, `ApplicationStart`, `Hide`, and `Unhide`.
- **Model Protection:** Never execute write, unlock, delete, analysis, or save operations against production `.edb`/`.fdb` models without disposable copies and explicit user approval.

## 5. Mandatory Build & Test Gate
```powershell
dotnet test src-dotnet/EtabsMcp.sln -c Release --nologo
```
- **Honest Reporting:** Distinguish `ETABSv1.dll`/`SAFEv1.dll` metadata verification + mocked xUnit PASS from live COM runtime execution inside an open ETABS/SAFE model.
- Default branch: `main`.
