# Verified engineering skills

Skills are task modules, not design codes. Discover a specific skill only when the task needs it. Combine one workflow skill with `csi-native-plugin` or `csi-engineering-benchmark` for work requiring custom code or numerical verification. Verify every listed tool against live `tools/list` for the selected product.

## Supported modules

| Skill | Use when | Tool dependencies | Evidence ceiling |
|---|---|---|---|
| [`csi-native-plugin`](csi-native-plugin/SKILL.md) | Inspect, build or host-test native ETABS/SAFE C# plugins | `<product>_inspect_oapi_dll`, `<product>_inspect_table_schema`, `<product>_scaffold_native_plugin`, `<product>_build_and_verify_plugin`, `<product>_get_plugin_dev_guide` | API, build and actual host evidence are distinct |
| [`csi-engineering-benchmark`](csi-engineering-benchmark/SKILL.md) | Independent mechanics or result comparison on disposable CSI model | `<product>_connect`, `<product>_get_status`, `<product>_get_model_context`, `<product>_inspect_table_schema` and specific result methods discovered at runtime | Equilibrium and mechanics do not establish code capacity |
| [`csi-plugin-release`](csi-plugin-release/SKILL.md) | Local native plugin packaging and hashing | `<product>_build_and_verify_plugin`, reviewed output of `qa/host-lab/Package.ps1` | Package check does not authorize distribution |

## Verified discovery path

1. Establish product, exact CSI major version, units, model identity, authorization and task objective.
2. Discover current tools with `tools/list`. Do not port an ETABS name to SAFE without checking.
3. Fetch context once. Use exact object IDs for details. Recheck status before a live operation.
4. Inspect exact API signatures and live table fields, versions, units, editability and output scope.
5. Run only an applicable independently defined method or benchmark. Preserve errors and missing prerequisites.
6. Report assumptions, evidence class, checks, failures and the remaining engineering review requirement.

## Deferred modules

The expanded requested library spans many unrelated disciplines and jurisdictions. No placeholder design Skills are included for RCC/steel/composite code checks, seismic or wind, pile capacity, pile groups, pile caps, strut and tie, or piled rafts. Add a module only with installed, explicit code editions and independent acceptance benchmarks. Codex local `.agents/skills` discovery is documented here. Other AI client discovery and installation were not verified.
