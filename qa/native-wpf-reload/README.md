# Reproduce and qualify native CSI GUI reloads (Windows .NET 8)

This harness does not attach to CSI, run analysis, open a model, modify its settings, or register a plugin.

## Baseline
Use the exact Wpf.Ui.dll 4.3.0 and adjacent dependencies from an old generated WpfUi output directory. Run Repro.csproj with that folder as its only argument. A nonzero exit is expected for the known failing dependency: first isolated load initializes the metadata; second fails. An unexpected result requires investigation, not automatic PASS.

## Repaired candidate
Generate ETABS and SAFE NativeWpf projects in separate empty folders using the corresponding scaffold tool, compile and check their CSI contracts. Use actual installed vendor API DLL paths (do not copy or distribute them). Run Repeat.csproj with four command arguments: generated ETABS DLL, local ETABSv1.dll, generated SAFE DLL, local SAFEv1.dll.

Repeat uses one STA process without Application.Current, fresh collectible AssemblyLoadContexts, shared platform WPF, an invisible window located offscreen, fake ModelSummary data, seeded read failure, theme changes, and completion callback verification. It does not prove unload reclamation, vendor loader behavior, actual CSI native callback, engineering correctness, or project qualification. It writes one test-only rendered image beside each input candidate DLL; test only in a writable scratch build directory. The repeat test must pass for both candidates.

Example (replace paths):
    dotnet run --project qa/native-wpf-reload/Repro/Repro.csproj -c Release -- C:\scratch\baseline\bin\Release\net8.0-windows
    dotnet run --project qa/native-wpf-reload/Repeat/Repeat.csproj -c Release -- C:\scratch\EtabsQA.dll "C:\Program Files\Computers and Structures\ETABS 24\ETABSv1.dll" C:\scratch\SafeQA.dll "C:\Program Files\Computers and Structures\SAFE 22\SAFEv1.dll"

## Actual vendor-host gate
On verified synthetic disposable copies, separately obtain approval for temporary registration of each exact compiled DLL. Verify product/version/model path and pre-test file hash. Open Tools / Add/Show Plugins, inspect Info, add temporary QA-only entry, launch, refresh, compare read-only summary, toggle theme, export test CSV, cancel repeat, close successfully and repeat launch/close at least twice. Confirm original file hash unchanged and remove only the new temporary plugin entry. Do not disable warnings or touch unrelated profiles, registrations, models or licensed installations. Record hashes and both vendor outcomes separately.
