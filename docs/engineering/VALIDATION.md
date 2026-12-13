# Validation | 2026-12-13

Run `python -m unittest discover -s tests -v` after installing this checkout. tests/test_shutdown.py: mock ApplicationExit calls 1 (False) before the fix, 0 after, also 0 on interruption. No live ETABS calls. Pull-request job added; hosted execution pending.

## Limits

P0 HOLD: tools/seismic.py etabs_check_is1893_drift skips failed results and declares compliance with an empty failure list. A mock returning [0] + [()] * 10 + [1] for both directions produced 0 checks and COMPLIANT on d858bfa. Do not rely on that status. Review missing stories, wrong cases, partial directions, sign and units before releasing. No code limit verified.
