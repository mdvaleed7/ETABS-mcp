# Decisions | 2026-12-13

Server shutdown is not an instruction to close the model. Detach in finally on normal and interrupted shutdown. Preserve disconnect(save=...) as an explicit application exit. Treat missing data as unknown. Never merge a COM compatibility patch on signature evidence alone.

Use comtypes ByRef outputs followed by status. Require matching model stories for every requested case/direction; missing data is an error, never a zero. Never clear unrelated selections. Restore temporary selections even on read failure. Compare unrounded absolute ratios, retaining signed values and steps. Overall PASS/FAIL is limited to the drift threshold; callers must also check status.
