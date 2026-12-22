# MCP release gate and reproducible validation

## Scope and versioning
- ETABS and SAFE share this repository, and SAFE references EtabsMcp.Server which references OptiStruct.Core. Publish both from the same reviewed, clean, immutable commit. Maintain stable `etabs-mcp.exe` and `safe-mcp.exe` filenames; never replace old release assets.
- The 77/61 legacy executable tool registries are distinct from the separate 108-tool OptiStruct.MCP host. Discover counts through `tools/list` from the actual package rather than extrapolating.
- Baseline: published v2.0.0 (`be80efef4745f0860fba6666431ebb5b0725e853`), source update `f41b4aee75827263a89912205276e85b3a702ee9`. Proposed version 2.1.0 after compatibility gates pass.

## Windows release build
1. Restore and build the entire master solution, then test all projects; record SDK, architecture, commit, test totals, warnings and failures. Use `dotnet list OptiStruct.ETABS.sln package --vulnerable --include-transitive` and inspect output (network/API errors are not a clean vulnerability result).
2. Publish both actual project files following README win-x64 / self-contained / single-file commands; use independent output folders. Check executable PE x64, signature status, file version, SHA-256 and size. Do not redistribute CSI DLLs or unreviewed build output.
3. Test each exact executable on redirected stdin/stdout: initialize and verify identity/version/protocol; send initialized notification (no reply), list distinct expected tool names and schemas, ping, harmless read-only calls; send malformed JSON and wrong types, require correct error and continued ping. No stderr contamination or unexpected windows.
4. Exercise installer/uninstaller in isolated fixture configurations and confirm the exact registered executable+args launch the intended server. Preserve unrelated entries, backups and failed-config errors; never alter production user client files in automated tests. Check all six current client paths against official documentation; actual client launch is a separate gate.
5. Inspect actual ETABSv1.dll / SAFEv1.dll signatures and enum values; generate and compile a standalone test WPF-UI plugin for each product and verify native cPluginContract/architecture. CI compile-only plugin without proprietary API DLLs is NOT a host-loadable plugin package. Verify both live products with licensed installations and disposable synthetic models. Record product/version, test-model hash, independent hand benchmark, observed values, unit/demand agreement, and all native plugin menu-load/read-only GUI checks. A mock or compile result is not a live test. Stop for license issues; never change license settings or existing project models.
6. Exercise ETABS model guards and SAFE slab/raft/footing, bearing, punching and pile-reaction result checks on disposable models; distinguish table field/sign/unit mappings and closed-form calculations. Keep raw API and mutation safety checks separate. Independently review before engineering use.
7. Publish only after the required gates pass. Attach both exact commit binaries, SHA256SUMS.txt and verification summary; preserve old release. Verify latest/direct downloads and hashes before updating the original LinkedIn post. Do not claim every supported CSI version or client was runtime-tested unless the evidence exists.

## Knowledge retained
- A malformed JSON-RPC method or tools/call parameter must not crash either server; enforce request shape, argument schemas and notification semantics.
- SAFE installer must use its own executable. ETABS direct `--safe --stdio` is not an alternate standalone installer.
- Antigravity current global config differs from the previous installer location. Codex TOML removal must stop at the next table and preserve other servers. Always test both registrations and files in isolation.
- Local API DLL reflection, WPF scaffold compilation, opt-in live COM connection, and native GUI loading are distinct gates.