# Validation | 2026-12-13

Run `python -m unittest discover -s tests -v` after installing this checkout. tests/test_shutdown.py: mock ApplicationExit calls 1 (False) before the fix, 0 after, also 0 on interruption. No live ETABS calls. Pull-request job added; hosted execution pending.

## Limits

**Drift screen (ecc2761 baseline).** The old code accepted a failed empty read. Seven unittest tests now pass including shutdown. tests/test_drift.py supplies independent relative displacements for two 3000 mm stories: EQX +12 mm = 0.004 (at limit), -12.0003 mm = magnitude 0.0040001 (over); EQY +6 and 0 mm = 0.002 and 0. Four checks, one failure; maximum to 12 decimal places. An unrelated 0.1 ratio must not affect the result. Empty, truncated, non-finite, partial, wrong-case and nonzero CSI status fixtures must error. Temporary selection, restoration failures and current-only queries tested.

India, existing IS 1893 Part 1:2016 Cl. 7.11.1 screen only. No change to the 0.004 threshold. Amendment applicability, input scaling, step completeness and real analysis output have not been independently established. No code compliance certification.
