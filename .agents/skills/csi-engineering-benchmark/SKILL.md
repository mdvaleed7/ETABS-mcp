---
name: csi-engineering-benchmark
description: Design and independently check an engineering plugin with disposable ETABS or SAFE benchmark results.
---

# CSI engineering benchmark

Use repository engineering rules and a newly created, explicitly named synthetic CSI model. Define exact geometry, material, restraint, load, units, sign, case, and result. Verify calls against installed API metadata. Check process, model filename, units, model lock, array dimensions, API return codes, selected load cases, schema, and table version before reading results.

Use an independent closed form or independent integration. Check equilibrium and field units. Distinguish CSI support reaction sign from applied loads. For slab and footing output, independently reconcile pressure distribution where applicable.

Verify code edition, assumptions, units and governing actions before computing capacity. Equilibrium and matching a reported capacity ratio do not validate a code check. Report limitations and evidence status. Recheck the fixture hash for read only plugin tests.
