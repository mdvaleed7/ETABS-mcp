# Native GUI repeated-launch defect and candidate repair (2026-12-23 IST)

## Evidence
- In the actual ETABS 24 native Tools menu, the exact older WPF-UI 4.3.0 sample first launched and completed successfully; native refresh, theme switch and read-only CSV worked. Second invocation failed with TextBlockMetadata type initialization error and CSI vendor code 1. The temporary QA registration was removed and the synthetic EDB hash remained unchanged.
- Independently reproduced against the exact prior Wpf.Ui.dll 4.3.0 on Windows .NET 8. The first collectible assembly-load context initializes. The second throws System.TypeInitializationException for Wpf.Ui.Controls.TextBlockMetadata; inner System.ArgumentException: PropertyMetadata is already registered for type 'TextBlock'. Stack reaches System.Windows.DependencyProperty.OverrideMetadata and TextBlockMetadata..cctor. This establishes a cross-context collision mechanism, not how the closed-source CSI loader implements its lifecycle.
- Upstream issue https://github.com/lepoco/wpfui/issues/1727 documents the related global framework TextBlock dependency property problem since WPF-UI 4.2.1. No assumption that an untested downgrade or an assembly resolver would safely fix arbitrary vendor-host/plugin combinations.

## Decision
Default scaffold mode NativeWpf uses standard Microsoft WPF controls with scoped light/dark/high-contrast colors, accessible actions and responsive layout. It creates controls in managed code rather than compiled resource URI lookup or shared custom dependency-property metadata. Existing WpfUi 4.3.0 remains available explicitly for standalone launcher and catalog/snippet design. Its native entry deliberately reports an understandable failure and build metadata never advertises it as native-menu ready. Headless unchanged. Use a clean output directory when changing UI frameworks; no old project is silently migrated. No change to CSI engineering reads or sanctioned model write safeguards.

The separate integrated OptiStruct.CsiPlugin previously used the same WPF-UI 4.3.0 dependency. Its shared Desktop UI now uses standard WPF controls, a window-local palette, and a trusted embedded loose-XAML layout containing framework types only (no custom metadata, BAML or assembly-specific pack URI resolution). The 15 module bindings, view-model commands, field labels, dry-run gating and engineering implementations are preserved. Its actual repeated Tools-menu loading remains an open gate. No native SAFE integrated dashboard is claimed: it targets ETABS only.

Run the offline regression against the installed-API compilation output (Windows x64, .NET 8):

```powershell
dotnet build src-dotnet/OptiStruct.CsiPlugin -c Release
dotnet run --project qa/integrated-wpf-reload/Repeat.csproj -c Release -- src-dotnet/OptiStruct.CsiPlugin/bin/Release/net8.0-windows
```

Three fresh collectible load contexts in one process, with no Application.Current or CSI connection, exercise the actual window, all 15 tab selection bindings, dark/light changes, and close. This is neither the actual CSI plugin callback nor proof of complete assembly garbage collection. It never calls model operations. Native ETABS integrated dashboard two-launch, refresh/QA and cleanup on a disposable model must precede any claim that the integrated dashboard is native-qualified.

## Repeated-load evidence
Both exact generated ETABS24 and SAFE22 sample contracts compiled with zero errors/warnings against local vendor API metadata. A Windows .NET8 offscreen harness exercised the actual native candidate WPF window in three fresh collectible load contexts each, same WPF framework/no Application.Current, using mock data. All six cycles passed: eight read-only summary rows, export availability only on success, failure clears rows/counts/export, recovery, theme switching, and one completion callback on close. No CSI model accessed by this harness; no garbage-collection/unload reclamation claim.

The previous candidate and exact private source are preserved. Actual Tools-menu repeat launch on both real licensed hosts remains a gate. See qa/native-wpf-reload/README.md for reproducible checks. Do not publish until the actual native gates and other release checks are met.
