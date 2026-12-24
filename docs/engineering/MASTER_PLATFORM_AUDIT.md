# Master platform audit and execution baseline

**Baseline** 2026-12-25 local date; source commit `2bcad26da4b8cc4a934ef5d4cb2cb093dbab0b7a`, feature branch `codex/native-csi-plugin-sdk`. The upstream `main` observed at audit time was `e248964ff308f11d0beccdd69aa9c16173db3ca4`. No baseline-branch edits were made.

## Audited inventory

The checkout contains the twelve .NET solution projects documented in `AGENTS.md`: core, engineering, application, ETABS gateway, desktop, native plugin, unified MCP, ETABS MCP, SAFE MCP, setup and two test projects. It contains two .NET solutions, GitHub Actions CI, release QA scripts, API metadata export tools, host lab, native WPF reload lab and engineering-validation records. This is an inventory of the checkout, not a claim that every workflow named in the user brief is implemented.

The development build's live MCP `tools/list` returned **78 ETABS and 62 SAFE tools** with unique names. Complete returned schemas and descriptions are saved to `outputs/Native-CSI-Plugin-SDK/etabs-tools.json` and `safe-tools.json`. Product inventory is asymmetric. SAFE includes `safe_check_pile_reactions`; ETABS has no corresponding pile-tool family. A discoverable tool name alone does not prove implementation or validation depth.

The local CSI installations inspected for the plugin SDK are ETABS 24 (`ETABSv1.dll` 2.17.0.0) and SAFE 22.7 (`SAFEv1.dll` 2.10.0.0). Version-specific metadata indexes are under `work/index/`. The exact installed API signature is evidence of the interface contract, not a successful runtime call. The host test fixture and MCP use different access paths; one cannot substitute for the other.

## Phase 0 verification

- Clean checkout on the feature branch at the baseline SHA above.
- Full solution build succeeded with zero warnings and zero errors.
- Full solution tests passed, 173 total (53 `OptiStruct.Tests`, 120 `EtabsMcp.Tests`).
- The existing mandatory `src-dotnet/EtabsMcp.sln` test gate also passed, 120 tests.
- Twenty generated ETABS and SAFE native/headless templates built and passed plugin-contract checks, including Debug dashboard variants.
- Both demos have separate .NET 8 x64 Release build records and package hashes. Both demo binaries passed three standalone WPF reload cycles. SAFE native host launch/close/reopen and result readback were observed on the named disposable SAFE fixture. The user separately reported both plugins working in ETABS and SAFE. Do not relabel compilation or standalone reload as a final-package ETABS native run.
- The SAFE fixture's initial file hash was unchanged after native read-only testing and temporary plugin-registration removal.
- The local package includes CSI-independent runtime files only. CSI vendor assemblies and user models are excluded.
- GitHub Actions passed for the first feature commit. The follow-up master audit commit's workflow status was pending at last check.

## Prioritized findings

| Priority | Finding and evidence | Existing correction or recommended acceptance |
|---|---|---|
| P1 | API/schema failures and missing design prerequisites can otherwise appear as incomplete or current results. CSI tables vary by installed product and version and can have zero display rows. | Plugin template readers check CSI return status, exact version, fields, units, dimensions and finite values, and label empty/stale results. Apply the same strict table boundaries to each relevant existing engineering check. Test missing results, not-run analysis, stale design and malformed output arrays per tool family. |
| P1 | SAFE22 process attachment from framework-dependent .NET 10 failed through generic COM ProgID activation although exact-process helper access was available from the installed SAFE API assembly. | Attachment resolves the witnessed installed process and exact installed helper contract in the already loaded product assembly. Exact SAFE target tests, the full suite and development SAFE22 context read passed. Preserve PID, process-start, path, hash and unit checks. |
| P1 | Existing `build_and_verify_plugin` could use the first installed product version when a caller omitted a product-major target. Old build outputs could also mislead output selection. | Added explicit `target_version` rejection on mismatch, strict build output, and regression tests. Agents should pass the target major version. |
| P1 | Result-reading acceptance can be mistaken for design acceptance. SAFE display includes software-generated design output, but its selected cases and governing design basis may differ from the benchmark gravity case. Soil-bearing allowable input has a numeric magnitude but no explicit units field; the handler makes no input unit conversion. | Fixture report distinguishes CSI status and current display scope. Independent 180 kN soil-reaction integration checks extraction and equilibrium. The reported `DConS1` punching demand/capacity ratio is only arithmetically reconciled; no code-capacity validation was done. The current tool caller must supply `allowable_sbc` in the model/table pressure units and establish a matching service/factored basis. A schema and response change should add explicit units and a validated conversion path before more units are supported. |
| P2 | Three RPC development tools lack comprehensive input rejection for unrecognized fields/enumerations. | Added strict additional-property and enum checks for plugin-development tool schemas and tested ETABS and SAFE requests. Existing modelling contracts remain compatible. |
| P2 | Text-search over reflected CSI APIs can rank broad generic table methods ahead of more relevant specialist methods, or suggest table editing when no verified create-strip operation exists. | Added exact-version reflected index and ranked lookup. Results remain candidates with explicit limitation notes. The SDK does not claim design-strip creation from table discovery. Improve with verified local help links and actual compiled examples before presenting a method as a recommended implementation. |
| P2 | Tool descriptions and profiles do not alone describe verified prerequisite, precision, caching, model revision or complete read/write evidence for all 140 tools. | Machine-readable registered schemas are inventoried. The next audit pass should pair each name with dispatch implementation, API call, write classification, profile availability and at least one negative-path test. Avoid inventing tool latency or token baselines. |
| P2 | The broad capability set in the master brief exceeds current implemented and independently validated engineering scope. | Existing mechanics helpers and the latest verification matrix must be mapped feature by feature. No assertion here that RCC, steel, composite, seismic, wind, pile group, pile cap or piled raft workflows meet the full requested design acceptance criteria. |

## Safe next phases

1. Finish tool-by-tool ETABS and SAFE dispatch, access, scope and failure classification from the two saved `tools/list` payloads. Avoid a tool count reduction until live protocol compatibility and repeated behaviour are verified.
2. Add a short Skills catalog and dependency map that points to verified methods. Expand only from an observed engineering task. Avoid a library of placeholder standards or jurisdiction assumptions.
3. Review existing deterministic methods one by one against their source citations, explicit input domains, closed-form fixtures and failure states. Hold code checks with unknown edition or missing governing inputs at `NOT CHECKED`.
4. Extend separate disposable analytical test fixtures for ETABS, SAFE and independently verified foundation results. Keep deep-foundation features blocked until geotechnical model, pile-group interaction, nonlinear assumptions and code basis are implemented and independently benchmarked.
5. Measure tool-call count, serialized bytes and latency for named repeatable prompts before introducing caching or changing profile defaults. Invalidate model context on a verified model change or state that revision cannot be established.
6. Review installer and transitive dependency results using the checked-in workflow output. Keep installed user servers unchanged. Prepare any public release as a review-only branch until explicitly approved.

## Limitations of this audit

This pass inventories registered tool contracts and inspects key product code, verification matrices and the exact demo workflow. It is not a line-by-line independent structural design audit of every numerical method and every tool, a jurisdiction or code-edition review, an all-client integration test, or a proof of foundation/geotechnical capacity. No model modification benchmark, ETABS final-package host reload, client other than the tested stdio client, production model test, version drift analysis, dependency vulnerability conclusion or before/after token benchmark is reported as verified. Continue these as discrete evidence-producing steps.
