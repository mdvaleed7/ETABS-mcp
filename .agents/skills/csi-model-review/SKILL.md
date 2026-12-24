---
name: csi-model-review
description: Review a live ETABS or SAFE model with exact product tools while preserving model state.
---

# CSI model review

Identify ETABS versus SAFE, installed version, current file, units, model lock, requested scope and read/write authorization. Inspect `tools/list`, server safety profile and model status. Connect explicitly and fetch model context once. Treat snapshots as partial unless a live revision token proves otherwise. A matching snapshot is not a substitute for checking current results.

Discover the exact available and required fields on the installed model before reading tables. Check return codes, array lengths, field keys, table version, units, finite values, selected cases, steps and filters. Record scope and exclusions. Do not interpret absent data as zero. Re-read after any authorized change and compare the observed model identity.

For write or analysis operations, use a new disposable model. Require explicit inputs and check the model before and after each operation. Never unlock or overwrite a user project for a routine inspection. State what is unchecked and retain exact evidence for the reported findings.
