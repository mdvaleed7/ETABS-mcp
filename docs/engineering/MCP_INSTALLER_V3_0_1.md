# MCP Setup v3.0.1 installer safety patch

V3.0.1 is a single Windows x64 setup for ETABS and SAFE MCP. It changes client configuration only, not CSI engineering methods or the optional ETABS native dashboard.

- For an existing local stdio registration, upgrade the executable command without replacing args, environment variables, timeouts or other recognized client options. Explicit prior flags such as --no-auto-attach remain in place.
- Use the officially selected absolute CODEX_HOME when set; otherwise retain the default .codex location. Invalid relative values fail closed. Existing remote transports using the reserved server name are not converted to local stdio.
- Parse Codex TOML before edits with Tomlyn 2.11.6; reject malformed or unsupported layouts and validate the resulting document again before writing. Quoted/dotted keys, inline tables, nested environment variables and multiline values are covered by fixtures. Formatting can normalize; backups still preserve the original file bytes. JSON comment formatting may normalize as before.
- --verify-isolated-install runs the actual combined installer with newly generated temporary targets for both products and all six client formats, verifies runtime bytes, removes only the fixture registrations and cleans up. It does not use live client configuration, launch client apps or attach to a CSI model.
- Client acceptance still depends on available app versions/account policies. This is installer/config QA, not a claim that all six live clients or any new CSI host workflow were retested.

Tomlyn 2.11.6 is BSD-2-Clause; exact upstream notice is in [Tomlyn-2.11.6-LICENSE.txt](../third-party/Tomlyn-2.11.6-LICENSE.txt). Include the notice with the binary distribution and retain existing runtime/native dashboard notices.
