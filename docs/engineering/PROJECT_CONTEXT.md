# ETABS-mcp

Python FastMCP for engineers driving a Windows ETABS session. server.py registers tools; etabs_connection.py holds COM references. Tool modules return JSON through helpers.py. Inspect the target PID, model file, lock and display units before interpreting output.

See [validation limits](VALIDATION.md) before using results.
