# Local GUI, AI client setup, and compact CSI table responses

## Choose a local workflow

Native default is styled NativeWpf with framework controls; WPF-UI 4.3.0 remains explicitly standalone-only due to a reproduced repeat-load failure. See [reload qualification](NATIVE_WPF_RELOAD.md).

- **CSI native WPF plugin:** opened from the vendor host, works on the host model via the official API, and runs deterministic local code. The generated read-only summary/inspection screen does not need AI, credentials, a subscription, or an Internet connection for its own reads. Ordinary CSI licensing still applies. Native host load is a separate test from contract verification, compilation, and the offscreen WPF checks. A standalone launcher must show the attached model: do not assume the right session if several are open.
- **ETABS/SAFE MCP:** choose your own compatible AI client. Each Windows x64 executable runs locally over stdio. The AI client controls approval and any transmission to your account/provider. The server does not integrate an LLM, require or store LLM keys, or choose a paid model. Do not share model paths, geometry, demands, or identifiable project details until authorized. For sensitive work use licensed synthetic copies or an approved workflow; raw/compact results may identify the file.
- **Installer selector:** this is a console utility, not the CSI plugin GUI. It can detect registration/configuration files, not running clients or successful CSI connection. Double-click OptiStruct-MCP-Setup.exe and explicitly choose products and clients, or run `--install --apps etabs,safe --clients id`. Blank/cancel writes nothing. Choose `all` clients only intentionally. `--uninstall --apps safe --clients id` removes that registration, not the binary or other products. The servers retain legacy command-line configurators for compatibility. Restart selected clients; verify from their tool list.

| Choose | Real-client manual check | Configuration reference |
| --- | --- | --- |
| Claude Desktop (`claude`) | Restart the desktop app and verify that the local server is listed in its developer/connector UI. | [Anthropic desktop setup](https://support.claude.com/en/articles/10949351-getting-started-with-local-mcp-servers-on-claude-desktop), [Windows local JSON example](https://modelcontextprotocol.io/docs/2026-07-28/develop/connect-local-servers). |
| Claude Code (`claudecode`) | Use `claude mcp list` or `/mcp`; check scope, especially with workspace duplicates. Official CLI manual example: `claude mcp add --transport stdio --scope user etabs -- C:/Tools/OptiStruct/etabs-mcp.exe --stdio`. | [Claude Code MCP](https://code.claude.com/docs/en/mcp). |
| ChatGPT Desktop | Use the generated `OptiStruct-ChatGPT-Desktop.zip` local marketplace. Open the extracted `ChatGPT-Desktop` folder as a repository, restart ChatGPT Desktop, then install ETABS and/or SAFE from the `OptiStruct CSI MCP` marketplace. This is a local stdio plugin, not a ChatGPT Web connection. | [OpenAI desktop-only local MCP plugins](https://developers.openai.com/plugins/deploy/desktop-only), [local plugin marketplace](https://developers.openai.com/plugins/build/plugins). |
| Codex CLI (`codex`) | Use `codex mcp list` or `/mcp`; account/workspace policy may restrict local servers. Use `[mcp_servers.etabs]` TOML and its `command` and `args` keys, or the official CLI add. | [Codex MCP](https://developers.openai.com/codex/mcp). |
| Gemini CLI (`gemini`) | Use `gemini mcp list` or `/mcp`. Keep server trust and tool approvals explicit; do not set `trust: true` by default. | [Gemini CLI MCP](https://geminicli.com/docs/tools/mcp-server/). |
| Google Antigravity (`antigravity`) | Use Manage MCP Servers / raw config in IDE, or Installed MCP Servers / Copy Config File Path in the standalone app. Current global path is `~/.gemini/config/mcp_config.json`; use the app's displayed path if different. | [Google Antigravity MCP](https://antigravity.google/docs/mcp/?tab=ide), [first-party setup codelab](https://codelabs.developers.google.com/getting-started-google-antigravity). |
| Cursor (`cursor`) | Open its MCP/tool settings or your workspace’s MCP configuration and verify local server discovery. | [Cursor MCP](https://cursor.com/docs/context/mcp). |
| ChatGPT Web | Local Windows stdio executables cannot be launched by the web client. Web use needs a separately hosted, authenticated Streamable HTTP MCP endpoint; this installer does not deploy one. | [OpenAI local MCP plugin requirements](https://developers.openai.com/plugins/deploy/desktop-only). |
| Other compatible clients | Select local process/stdio, absolute executable and `--stdio`; exact negotiated protocol and tool support depend on the client. No hosted HTTP, SSE, direct browser integration, or universal compatibility claim. | [MCP stdio transport](https://modelcontextprotocol.io/specification/2024-11-05/basic/transports). |

Example manual JSON entry, with paths replaced by real installed paths (without credentials):
    
    {"mcpServers":{"etabs":{"command":"C:/Tools/OptiStruct/etabs-mcp.exe","args":["--stdio"]},
                   "csi-safe":{"command":"C:/Tools/OptiStruct/safe-mcp.exe","args":["--stdio"]}}}

Example equivalent Codex TOML:
    
    [mcp_servers.etabs]
    command = "C:/Tools/OptiStruct/etabs-mcp.exe"
    args = ["--stdio"]
    
    [mcp_servers.csi-safe]
    command = "C:/Tools/OptiStruct/safe-mcp.exe"
    args = ["--stdio"]

Validate one client at a time: (1) discovery lists 77 ETABS / 61 SAFE for the corresponding executable, (2) open the appropriate licensed host on a synthetic copy, (3) call the corresponding connect tool without launch, (4) verify exact product, attached model path, version, present units and read-only behavior via its status tool; (5) perform one read-only query. A client listing is not a CSI runtime pass. A successful local process test is not a claim that every release of all six client applications works. Managed policies or a client without local stdio support can block use. Do not enter any model/write opt-in in an AI client without explicit authorization.

## Compact results: explicit opt-in, no engineering conclusions

Both `etabs_get_table_data` and `safe_get_table_data` accept an optional `table_response`. Omit it for the exact legacy response. No tool names were added or removed.

1. Learn exact case-sensitive keys, field units and total row count without sending result cells: `{"table_key":"Soil Pressures","table_response":{"mode":"summary"}}`.
2. Select exact keys, including needed identity/load-case/step fields. Example only (confirm keys with step 1): `{"table_key":"Soil Pressures","table_response":{"fields":["OutputCase","SoilPressure"],"limit":50}}`. Positional row values match `fields`. Omitting `fields` retains all columns. Missing/duplicate requested fields are errors.
3. If `next_offset` is a number, send that offset and the previous `snapshot` with the same table, group and field selection. If the snapshot changes, restart; do not join mixed pages. Limit defaults to 50 and ranges 1–250. For a changed projection, start from offset 0.
4. Read `total_rows`, `returned_rows`, `truncated` and `omitted_field_count` before treating results as complete. No aggregate, governing row, pass/FAIL, sign interpretation or unit conversion is inferred. Table/model units are shown separately; a null field-unit entry means the vendor did not supply a usable field unit. Database output selection is determined by the existing CSI context; do not assume all cases/combinations are selected. Reviewing just one page is not an envelope/design check.

The 1000×6 synthetic protocol fixture exercises both concrete server implementations, with an independently read legacy response used to compare every projected cell. The wire-size benchmark runs with `dotnet test src-dotnet/EtabsMcp.Tests --filter FullyQualifiedName~McpTableProjectionTests --logger "console;verbosity=detailed"`. Bytes are UTF-8 serialized JSON-RPC (excluding the final line break); /4 is a rough token estimate only, not measured provider tokens or cost. The compact response reduces transport/context size. CSI still reads the entire selected vendor table on each request, including each page. No live results are cached; the snapshot is a consistency fingerprint of what CSI returned, not a locked model, author signature, or change history. It does not protect against additional external state that does not affect returned data. If available, narrow the documented CSI group to reduce server and CSI work before paging.
