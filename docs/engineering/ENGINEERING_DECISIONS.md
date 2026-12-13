# Decisions | 2026-12-13

Server shutdown is not an instruction to close the model. Detach in finally on normal and interrupted shutdown. Preserve disconnect(save=...) as an explicit application exit. Treat missing data as unknown. Never merge a COM compatibility patch on signature evidence alone.
