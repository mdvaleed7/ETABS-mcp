# OptiStruct ETABS — Installation, Plugin Registration & Developer Guide

## 1. Architecture Overview (`OptiStruct.ETABS.sln`)

`OptiStruct.ETABS` integrates three production-oriented components inside one modular .NET 8 solution (while preserving 100% of existing `EtabsMcp.Server` and `SafeMcp.Server` tools):

| Project | Framework | Dependencies | Role |
|---|---|---|---|
| `OptiStruct.Core` | `net8.0` | None | Domain models, `EtabsUnitSystem` & `UnitConverter` (SI), `DesignJurisdiction`/`DesignBasis` single-standard guards, `CalculationReport`, `InputValidator` |
| `OptiStruct.Engineering` | `net8.0` | `Core` | Independent structural calculation libraries — `RccDesignEngine` (IS 456:2000, ACI 318-19, EN 1992-1-1), `SteelDesignEngine` (IS 800:2007, AISC 360-16, EN 1993-1-1), `FoundationDesignEngine`, `SeismicDesignEngine` (IS 1893:2016 Table 3, ASCE 7-22, EN 1998-1), `ModelQaEngine`, `StructuralMath` |
| `OptiStruct.Application` | `net8.0` | `Core`, `Engineering` | `IEtabsGateway`, command records with `DryRun`, `OptiStructWorkspaceService`, thread-safe JSONL `AuditLogger` |
| `OptiStruct.Etabs` | `net8.0` | `Core`, `Application` | `ICsiComTransport`, serialized `WindowsEtabsComTransport` (detach-only, never calls `ApplicationExit`), `EtabsApiGateway` (verified return codes, `eItemTypeElm`, SI normalization, lock guards, dry-run) |
| `OptiStruct.MCP` | `net8.0` | `Core`, `Application`, `Engineering`, `Etabs`, `EtabsMcp.Server` | Standalone `optistruct-etabs-mcp.exe` JSON-RPC 2.0 stdio server exposing **31 OptiStruct + 77 legacy ETABS = 108 tools** (zero WPF dependency) |
| `OptiStruct.Desktop` | `net8.0-windows` | `Core`, `Application`, `Engineering`, `Etabs`, `framework WPF`, `DI` | Styled window-scoped **MVVM** engineering dashboard (15 modules, Light/Dark themes, zero API/math logic in XAML code-behind) |
| `OptiStruct.CsiPlugin` | `net8.0-windows` (`x64`) | `Core`, `Application`, `Etabs`, `Desktop` | Native CSI plugin implementing `ETABSv1.cPluginContract` (`Main(ref cSapModel, ref cPluginCallback)` + `Info(ref string)`) with `Private=False` on `ETABSv1.dll` |
| `OptiStruct.Tests` | `net8.0` | All non-UI libs | Unit, closed-form engineering benchmark, mock API gateway, and MCP schema tests (+ gated live ETABS integration test) |

## 2. Prerequisites & Configurable `ETABSv1.dll` Resolution

- **.NET 10 SDK** (e.g. `10.0.405`) to build `OptiStruct.ETABS.sln` (the `net10.0` MCP servers, setup, and test suites; also compiles `net8.0-windows` CSI plugins and supports MSBuild `-getResultOutputFile`).
- **Minimum .NET SDK for `build_and_verify_plugin`:** **.NET SDK 8.0.300+** if invoking plugin builds against a separate .NET 8 SDK on `PATH` (`-getResultOutputFile` was introduced in 8.0.3xx; earlier 8.0.1xx/8.0.2xx SDKs fail to emit TargetPath output).
- **MCP plugin build gate:** Default installer registrations omit `--plugin-workspace` and `--trusted-plugin-project` intentionally. To scaffold/build native plugins via MCP, launch a separate server with `--plugin-workspace <dir>`, review the scaffolded files, and **restart** with both `--plugin-workspace <dir>` and `--trusted-plugin-project <csproj>`.
- **CSI ETABS 22.7 / 23 / 24 (64-bit)** for live plugin loading and live COM automation.
- **No proprietary CSI DLLs are copied or redistributed.** `OptiStruct.CsiPlugin.csproj` resolves `ETABSv1.dll` in order:
  1. Explicit MSBuild property: `-p:EtabsApiPath="C:\Path\To\ETABSv1.dll"`
  2. Environment variable: `ETABS_API_DLL`
  3. Local folder: `References\ETABSv1.dll` (git-ignored)
  4. `C:\Program Files\Computers and Structures\ETABS 22\ETABSv1.dll`
  5. `C:\Program Files\Computers and Structures\ETABS 23\ETABSv1.dll`
  6. `C:\Program Files\Computers and Structures\ETABS 24\ETABSv1.dll`

When no `ETABSv1.dll` is present on a CI runner, `OptiStruct.CsiPlugin` compiles in CI compile-only mode (`CsiPluginBuildGuard`, clearly marked non-loadable by ETABS).

## 3. Build, Test & Verify

```powershell
# Build entire 11-project solution (0 warnings enforced via TreatWarningsAsErrors=true)
dotnet build OptiStruct.ETABS.sln -c Release --nologo

# Run all automated unit, engineering benchmark, mock gateway & MCP tests
dotnet test OptiStruct.ETABS.sln -c Release --no-build --nologo

# Build native CSI plugin explicitly targeting ETABS 22.7 (or 24)
dotnet build src-dotnet\OptiStruct.CsiPlugin\OptiStruct.CsiPlugin.csproj -c Release -p:Platform=x64 "-p:EtabsApiPath=C:\Program Files\Computers and Structures\ETABS 22\ETABSv1.dll"

# Optional live ETABS COM integration test (only with ETABS open on a disposable model)
$env:OPTISTRUCT_RUN_LIVE_ETABS = "1"
dotnet test src-dotnet\OptiStruct.Tests\OptiStruct.Tests.csproj -c Release --filter LiveEtabsIntegration_Guarded_By_Environment_Variable
```

## 4. Installing the Native Plugin in ETABS 22.7 / 23 / 24

1. Build `OptiStruct.CsiPlugin.csproj` in `Release | x64` pointing `-p:EtabsApiPath` at the target ETABS installation's `ETABSv1.dll`.
2. Confirm `OptiStruct.CsiPlugin.dll`, `OptiStruct.*.dll`, `Wpf.Ui.dll`, `Wpf.Ui.Abstractions.dll`, `Microsoft.Extensions.DependencyInjection*.dll`, and `OptiStruct.CsiPlugin.deps.json` are present in `src-dotnet\OptiStruct.CsiPlugin\bin\x64\Release\net8.0-windows\`, and confirm `ETABSv1.dll` is **NOT** present in that folder.
3. In ETABS: **Tools → Add/Show Plugins…** → Browse to `OptiStruct.CsiPlugin.dll` → set Menu Text to `OptiStruct ETABS` → Click **Add** → **OK**.
4. Note: `OptiStruct.CsiPlugin.cPlugin` validates STA threading, injects the live `cSapModel` into DI, applies window-scoped WPF-UI resources (no `App.xaml` assumption), and guarantees `ISapPlugin.Finish(0)` runs once on window close.

## 5. Connecting `optistruct-etabs-mcp` to Codex & Other AI Agents

```powershell
# Inspect registered OptiStruct & legacy tools
dotnet run --project src-dotnet\OptiStruct.MCP\OptiStruct.MCP.csproj -c Release -- --list-tools

# Publish standalone MCP executable
dotnet publish src-dotnet\OptiStruct.MCP\OptiStruct.MCP.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o dist\optistruct-mcp
```

Add to Codex `~/.codex/config.toml`:
```toml
[mcp_servers.optistruct-etabs]
command = "C:\\Path\\To\\dist\\optistruct-mcp\\optistruct-etabs-mcp.exe"
args = ["--stdio"]
```

The MCP server runs independently of the WPF dashboard, classifies every tool as `read_only` or `modifies_model`, includes explicit units on all outputs, supports `dry_run=true` on all mutating `optistruct_*` tools, refuses writes on locked models, and logs every operation to `%LOCALAPPDATA%\OptiStruct.ETABS\mcp-audit-log.jsonl`.

## 6. Verification Boundaries (Honest Status)
- **Verified locally (2026-12-22):**
  - `ETABSv1.dll` reflection against installed **ETABS 24** (`Version=1.0.0.0`, `FileVersion=2.17.0.0`, `.NETStandard 2.0`).
  - Full compilation (`Release`, `TreatWarningsAsErrors=true`) of all 11 projects including `OptiStruct.CsiPlugin` with `HAS_ETABS_API`.
  - Automated unit tests, closed-form hand-calculation benchmarks, mock `ICsiComTransport` gateway tests, and MCP JSON-RPC schema tests (`OptiStruct.Tests` + `EtabsMcp.Tests`).
- **Pending live host verification:**
  - Live in-process loading & interactive testing inside **ETABS 22.7** (this workstation's `ETABS 22` folder contains licensing files only, without `ETABS.exe`/`ETABSv1.dll`) and live interactive GUI testing of `OptiStruct.Desktop` / `OptiStruct.CsiPlugin` inside an active ETABS session.
