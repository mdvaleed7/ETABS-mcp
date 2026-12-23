import json, unittest
from local_mcp_review import inspect, model_identity
PATH = r"C:\QA\synthetic.mcp-copy.edb"
STATUS = {"connected": True, "connection_mode": "AttachedToExisting", "model_file": PATH,
          "model_is_locked": False, "present_units": "kN_m_C", "major_version": 24}
TABLE = {"product": "ETABS", "model": PATH, "model_locked": False, "present_units": "kN_m_C",
         "total_rows": 123, "returned_rows": 0, "fields": ["Key"], "snapshot": "fictional", "truncated": True, "rows": []}
class Fake:
    def __init__(self, statuses=None, table=None):
        self.statuses = iter(statuses or [STATUS, STATUS])
        self.table = TABLE if table is None else table
        self.calls = []
    def call(self, method, params):
        self.calls.append((method, params))
        if method == "initialize":
            return {"protocolVersion": "2024-11-05", "serverInfo": {"version": "3.0.1", "name": "etabs-mcp-dotnet"}}
        assert method == "tools/call"
        tool = params["name"]
        if tool == "etabs_connect":
            assert params["arguments"] == {"attach_to_existing": True, "launch_if_needed": False, "version": "24"}
            result = STATUS
        elif tool == "etabs_get_status":
            result = next(self.statuses)
        elif tool == "etabs_get_table_data":
            result = self.table
        else:
            raise AssertionError("Unexpected call")
        return {"content": [{"type": "text", "text": json.dumps({"status": "ok", "data": result})}], "isError": False}
    def notify(self, method):
        self.calls.append(("notify", {"method": method}))
class GuardedReadTests(unittest.TestCase):
    def test_status_summary_and_call_order(self):
        f = Fake()
        result = inspect(f, "etabs", PATH, "kN_m_C", False, 24, "Joint Coordinates")
        self.assertEqual(123, result["total_rows"])
        calls = [p for m, p in f.calls if m == "tools/call"]
        self.assertEqual(["etabs_connect", "etabs_get_status", "etabs_get_table_data", "etabs_get_status"], [c["name"] for c in calls])
        self.assertEqual({"mode": "summary"}, calls[2]["arguments"]["table_response"])
    def test_first_status_wrong_model_stops_before_table(self):
        f = Fake([dict(STATUS, model_file=r"C:\QA\real.edb")])
        with self.assertRaises(ValueError):
            inspect(f, "etabs", PATH, "kN_m_C", False, 24, "T")
        self.assertNotIn("etabs_get_table_data", [p.get("name") for _, p in f.calls])
    def test_changed_lock_units_path_or_version_after_read(self):
        for changes in [{"model_is_locked": True}, {"present_units": "N_mm_C"}, {"major_version": 22}, {"model_file": r"C:\QA\other.edb"}]:
            with self.subTest(changes=changes):
                f = Fake([STATUS, dict(STATUS, **changes)])
                with self.assertRaises(ValueError):
                    inspect(f, "etabs", PATH, "kN_m_C", False, 24, "T")
    def test_table_wrong_product_or_path(self):
        for changes in [{"model": r"C:\QA\other.edb"}, {"product": "SAFE"}, {"present_units": "N_mm_C"}]:
            f = Fake(table=dict(TABLE, **changes))
            with self.assertRaises(ValueError):
                inspect(f, "etabs", PATH, "kN_m_C", False, 24, "T")
    def test_exact_fields_first_page(self):
        f = Fake()
        inspect(f, "etabs", PATH, "kN_m_C", False, 24, "T", ["Key", "Case"], 3)
        table = next(p for _, p in f.calls if p.get("name") == "etabs_get_table_data")
        self.assertEqual({"mode": "rows", "fields": ["Key", "Case"], "limit": 3}, table["arguments"]["table_response"])
    def test_invalid_fields_not_contacted(self):
        for fields in [["Key", "Key"], [""], [" "]]:
            f = Fake()
            with self.assertRaises(ValueError):
                inspect(f, "etabs", PATH, "kN_m_C", False, 24, "T", fields)
            self.assertEqual([], f.calls)
    def test_model_identity_fail_closed(self):
        for value in ["synthetic.edb", r"\\nas\project.edb", r"C:project.edb"]:
            with self.assertRaises(ValueError):
                model_identity(value)
        self.assertEqual(model_identity(PATH), model_identity(PATH.lower()))
        self.assertNotEqual(model_identity(PATH), model_identity(PATH + ".$et"))


    def test_safe_product_status_and_summary(self):
        class SafeFake(Fake):
            def call(self, method, params):
                if method == "initialize":
                    self.calls.append((method, params))
                    return {"protocolVersion": "2024-11-05", "serverInfo": {"version": "3.0.1", "name": "csi-safe-mcp-dotnet"}}
                return super().call(method, dict(params, name=params["name"].replace("safe_", "etabs_", 1)))
        model = r"C:\QA\synthetic.mcp-copy.fdb"
        f = SafeFake([dict(STATUS, model_file=model), dict(STATUS, model_file=model)],
                     dict(TABLE, model=model, product="SAFE"))
        self.assertEqual("SAFE", inspect(f, "safe", model, "kN_m_C", False, 24, "Soil Pressures")["product"])

    def test_binary_hash_mismatch(self):
        from tempfile import TemporaryDirectory
        from pathlib import Path
        from local_mcp_review import verify_binary
        with TemporaryDirectory() as directory:
            fake = Path(directory) / "etabs-mcp.exe"
            fake.write_bytes(b"not an MCP binary")
            with self.assertRaises(ValueError):
                verify_binary(fake, "etabs")
