# MCP startup trust and model safety

The installed `--stdio` configurations are read-only by default. Tool names remain discoverable, but unauthorized tools return a normal MCP tool error. File lifecycle (open, save, close, create) and launching a CSI application stay inside the desktop UI. Raw COM calls expose only the reviewed root methods `GetPresentUnits`, `GetModelIsLocked`, and `GetModelFilename` with a Boolean argument. Prefer normal typed tools.

## Writes on a separate copy

1. Create a physically separate copy of a test model (not a shortcut, hard link, junction, or original renamed in place). Name it `something.mcp-copy.edb` or `something.mcp-copy.fdb`.
2. Manually open that exact, unlocked local file in the matching CSI product. Close other copies if practical, and do not switch or interact with the model while an MCP operation is running.
3. Start a separate server instance with `--stdio --write-model-copy "C:\scratch\something.mcp-copy.edb"` (or `.fdb` for SAFE). The server checks the active filename and unlocked state before each write. This is not a filesystem sandbox, not file-identity proof, and not a lock against manual model switching; do not use the switch for production models.
4. Keep the normal AI client installation read-only. Review every change (including table imports, design and analysis operations), and save the separate result manually in the desktop app.

Output case/combination-scoped reads may temporarily change the CSI session's output flags; the server snapshots and restores touched flags and reports restoration failure. This does not write model geometry. Result payloads that include current display units must not be mistaken for a code design basis.

## Native plugin development

Default installers (`OptiStruct-MCP-Setup.exe`, `etabs-mcp --install`, `safe-mcp --install`) do **not** configure `--plugin-workspace` or `--trusted-plugin-project` so routine AI client sessions stay read-only.

Pass `--plugin-workspace "C:\scratch\mcp-plugin-dev"` at startup to scaffold into a **new** subdirectory of that existing dedicated local workspace; overwriting is denied. The server does not load caller-selected API assemblies. It uses the installed vendor API DLL.

A plugin build can execute project-defined build logic and imports with the server process's permissions. Run only under a non-privileged, dedicated account or disposable build environment with no sensitive access. Review the entire project tree, build imports/parent settings, dependencies and any generated code first. For an exact reviewed project, **restart** the server explicitly with `--plugin-workspace "C:\scratch\mcp-plugin-dev" --trusted-plugin-project "C:\scratch\mcp-plugin-dev\Reviewed\Reviewed.csproj"` before calling `build_and_verify_plugin` (requires **.NET SDK 8.0.300+** or **.NET 10 SDK** on `PATH` for MSBuild `-getResultOutputFile`). Revoke this trust by stopping the server after the build, or whenever project inputs change. The startup path permission is not a build sandbox and cannot verify transitive inputs.

## Reproducible release gates

From a clean, immutable commit: restore; build all 11 Windows projects; run all automated tests; publish each actual entry point as self-contained win-x64; and test the exact packages for MCP count, default mutation/build rejection, scoped permissions, malformed request continuation and installer rollback with disposable profile roots. Record exact source, SDK, tests, file versions, architecture, SHA-256 and signature status. Verify dependency scan and do not label unavailable network advisories a pass. Run licensed CSI tests only on separate synthetic copies; distinguish compilation, offline mocks, installed API contract reflection and live native GUI loading. Never attach proprietary DLLs, candidate artifacts from a dirty tree, or release without confirming required gates.

Reference baseline: published v2.1.0 is commit `60a0dbcba1b5faa83eb4432a03925190b9a5d857`. Its explicit runtime evidence is SAFE 22.7.0 synthetic raft, pile cap and punching, not live native GUI or independent ETABS MCP in-host validation. Version 3.0.0 introduces these breaking read-only defaults. The optional `--no-auto-attach` flag disables implicit connection until explicit connect.
