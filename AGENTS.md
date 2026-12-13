# ETABS-mcp working rules

Read [context](docs/engineering/PROJECT_CONTEXT.md), [decisions](docs/engineering/ENGINEERING_DECISIONS.md), [validation](docs/engineering/VALIDATION.md) and [roadmap](docs/engineering/ROADMAP.md) before editing.

Mock COM for CI. Do not run write, result selection, unlock, analysis, save or exit operations against a working engineering model. Keep this lifecycle change independent of the CHM branch.

Use a feature branch. Keep the existing style, document evidence and update the affected record with each change. Record jurisdiction, standard edition, amendments, units, load case and independent expected result before any code-dependent change. Stop for qualified review on safety-impacting changes.
