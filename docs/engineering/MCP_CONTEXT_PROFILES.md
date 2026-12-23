# Private MCP context and local review candidate

Baseline: published v3.0.1 source 0fe7f3e4312d467ed525e807a7783d43ef21fad6. No public release or client configuration changed.

- `--tool-profile all` (default) preserves all 77 ETABS/61 SAFE tool schemas.
- `--tool-profile review` restricts discovery and invocation to known read-only review tools plus guarded attach; `results` narrows further to result queries. Neither profile authorizes writes, raw calls, file switching or plugin building. Existing startup safety remains authoritative. Result selection may require manual CSI context; missing data is not zero.
- Example args: `["--stdio","--no-auto-attach","--tool-profile","results"]`. Select one profile rather than duplicate registrations. Restart to change profile. No installer changes.
- Three on-demand static resources `optistruct://etabs/workflow`, `/tables`, `/safety` (or replace etabs with safe) guide current model verification and compact tables. No filesystem, model data, remote calls, credentials or cache. Host controls context inclusion.

| Product | All tools / bytes | Review | Results |
|---|---:|---:|---:|
| ETABS | 77 / 23277 | 25 / 5411 | 16 / 4123 |
| SAFE | 61 / 20161 | 21 / 5671 | 14 / 4468 |

Actual serialized UTF-8 JSON-RPC discovery sizes excluding newline. ETABS reduction 76.75%/82.29%; SAFE 71.87%/77.84%. Not provider token or billing measurements. Existing `table_response` summary/fields/snapshot pagination further reduces result payloads; partial results are not full engineering envelopes.

## Guarded local Dot recipe, not a registered native Dot connector

`qa/context/local_mcp_review.py` uses exact published binary hashes, absolute expected model, units, lock, version, attach-only mode, no arbitrary tools or writes. It validates status before and after one compact table read, rejects mismatched provenance, and closes via stdio EOF (timeout only stops child MCP process; never CSI). Run only on authorized Windows machine and in a trusted local directory; hash verification does not protect against malicious concurrent executable substitution. Output stays local but compact tables may identify the model path; only disclose authorized results. It requires manually confirmed actual window/model and retains no model memory. Exact checks do not protect against all external model changes. Example placeholders:

    python qa/context/local_mcp_review.py --product etabs --exe C:/path/etabs-mcp.exe --model C:/QA/authorized-copy.edb --units kN_m_C --locked false --version 24 --table "Joint Coordinates"

Omit table for status only; add repeated `--field` exact keys and optional `--limit` for first compact page. No continued pagination in this deliberately narrow CLI. Test recipe with `python -m unittest discover -s qa/context`. Synthetic tests only. New scoped resources and discovery still require real client compatibility qualification. Root separately verified published v3.0.1 ETABS attach/status on a synthetic model. No new CSI host interaction here.

Primary MCP protocol: https://modelcontextprotocol.io/specification/2024-11-05/server/resources and https://modelcontextprotocol.io/specification/2024-11-05/basic/lifecycle


## Qualification of this private candidate

- 75 server/installer and 43 modular .NET tests pass; includes five new profile/resource tests. Standalone SAFE Release build clean, zero warnings/errors.
- Both real compiled stdio entry points ran all/review/results with auto-attach disabled: exact tool rosters, three resources, rejected deletion, disconnected status, clean exit.
- Guarded recipe fake-client tests verify absent/wrong/stale model, result identity, units, locks, scope, bad hash and exact call order without invoking CSI. No new native-host qualification or real AI-client registration performed.
- Scope applies to the shipped legacy ETABS/SAFE stdio binaries, not the separate integrated modular MCP executable; its capability parity is another gate.

## Next roadmap (not implemented or validated)

Prioritize a deterministic multi-check read-only workflow (review tall-building, review raft) returning coverage, source-case/step, code-edition/profile, model fingerprint, governing evidence IDs and explicit UNCHECKED states. Reuse verified local plugin calculation engines only after they qualify their actual code/profile, units and model results; no speculative code pass. Expose exact evidence on request, not an opaque aggregate. Implement an opt-in context manifest with immutable generation identifiers, invalidation on model/units/output selection, and user-approved scope; do not assume path alone guarantees freshness. Keep static workflow knowledge versioned; never memorize live results as permanent fact. Consider read snapshot caching only after documented vendor state identity and concurrent-change tests; current stateless table fingerprint is deliberately safe. Benchmark document size, result size, tool-call count, correctness and client token reports separately; avoid promising reduced billing without measuring each provider.

Actual published v3.0.1 executable and new private default tools/list JSON-RPC wire replies were byte-for-byte identical (ETABS 23277; SAFE 20161 bytes), both started --no-auto-attach. Nine guarded Python fake-client tests passed.
