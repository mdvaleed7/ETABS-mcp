# Native GUI repeated-launch defect and candidate repair (2026-12-23 IST)

## Evidence
- In the actual ETABS 24 native Tools menu, the exact older WPF-UI 4.3.0 sample first launched and completed successfully; native refresh, theme switch and read-only CSV worked. Second invocation failed with TextBlockMetadata type initialization error and CSI vendor code 1. The temporary QA registration was removed and the synthetic EDB hash remained unchanged.
- Independently reproduced against the exact prior Wpf.Ui.dll 4.3.0 on Windows .NET 8. The first collectible assembly-load context initializes. The second throws System.TypeInitializationException for Wpf.Ui.Controls.TextBlockMetadata; inner System.ArgumentException: PropertyMetadata is already registered for type 'TextBlock'. Stack reaches System.Windows.DependencyProperty.OverrideMetadata and TextBlockMetadata..cctor. This establishes a cross-context collision mechanism, not how the closed-source CSI loader implements its lifecycle.
- Upstream issue https://github.com/lepoco/wpfui/issues/1727 documents the related global framework TextBlock dependency property problem since WPF-UI 4.2.1. No assumption that an untested downgrade or an assembly resolver would safely fix arbitrary vendor-host/plugin combinations.

## Decision
Default scaffold mode NativeWpf uses standard Microsoft WPF controls with scoped light/dark/high-contrast colors, accessible actions and responsive layout. It creates controls in managed code rather than compiled resource URI lookup or shared custom dependency-property metadata. Existing WpfUi 4.3.0 remains available explicitly for standalone launcher and catalog/snippet design. Its native entry deliberately reports an understandable failure and build metadata never advertises it as native-menu ready. Headless unchanged. Use a clean output directory when changing UI frameworks; no old project is silently migrated. No change to CSI engineering reads or sanctioned model write safeguards.

The distinct integrated OptiStruct.CsiPlugin still uses the WPF-UI dashboard and is NOT qualified for native repeated loading; it is outside this generated-template repair. The standalone dashboard is not a native load test. No new release is ready as a consequence of these tests alone.

## Repeated-load evidence
Both exact generated ETABS24 and SAFE22 sample contracts compiled with zero errors/warnings against local vendor API metadata. A Windows .NET8 offscreen harness exercised the actual native candidate WPF window in three fresh collectible load contexts each, same WPF framework/no Application.Current, using mock data. All six cycles passed: eight read-only summary rows, export availability only on success, failure clears rows/counts/export, recovery, theme switching, and one completion callback on close. No CSI model accessed by this harness; no garbage-collection/unload reclamation claim.

The previous candidate and exact private source are preserved. Actual Tools-menu repeat launch on both real licensed hosts remains a gate. See qa/native-wpf-reload/README.md for reproducible checks. Do not publish until the actual native gates and other release checks are met.
