import json
import unittest
from unittest.mock import Mock, call, patch

from etabs_mcp.tools import seismic


def response(*rows):
    # CSI columns: story, case, step type, step, direction, ratio, label, X/Y/Z.
    return [len(rows), *zip(*rows), 0] if rows else [0] + [()] * 10 + [0]


# Relative movement over 3000 mm, independently prescribed in millimetres.
X1 = ("L1", "EQX", "Max", 1, "X", 12 / 3000, "1", 0, 0, 3)
X2 = ("L2", "EQX", "Min", 2, "X", -12.0003 / 3000, "1", 0, 0, 6)
Y1 = ("L1", "EQY", "Max", 1, "Y", 6 / 3000, "1", 0, 0, 3)
Y2 = ("L2", "EQY", "Max", 2, "Y", 0, "1", 0, 0, 6)


class DriftTests(unittest.TestCase):
    def setUp(self):
        tools = Mock()
        tools.tool.side_effect = lambda **kw: lambda fn: setattr(tools, fn.__name__, fn) or fn
        seismic.register(tools)
        connection = patch.object(seismic, "get_connection")
        self.addCleanup(connection.stop)
        conn = connection.start().return_value
        sm = conn.sap_model
        sm.Story.GetStories_2.return_value = [0, 2, ("L1", "L2"), *([()] * 7), 0]
        sm.LoadCases.GetNameList.return_value = [1, ("EQX",), 0]
        sm.RespCombo.GetNameList.return_value = [1, ("EQY",), 0]
        self.setup = sm.Results.Setup
        self.setup.GetCaseSelectedForOutput.return_value = [False, 0]
        self.setup.GetComboSelectedForOutput.return_value = [True, 0]
        self.select = self.setup.SetCaseSelectedForOutput
        self.select.return_value = 0
        self.read = sm.Results.StoryDrifts
        self.read.return_value = response(X1, X2, Y1, Y2, ("L1", "OTHER", "", 0, "X", .1, "", 0, 0, 3))
        self.report = lambda: json.loads(tools.etabs_check_is1893_drift("EQX", "EQY", {"L1": 3}))
        self.raw = lambda: json.loads(tools.etabs_get_story_drifts("EQX", "X"))
        self.current = lambda: json.loads(tools.etabs_get_story_drifts("", "Y", False))

    def test_current_selection_does_not_write(self):
        data = self.current()["data"]
        self.assertEqual([r["load_case"] for r in data["drifts"]], ["EQY", "EQY"])
        self.assertIsNone(data["summary"]["is1893_failures"])
        self.setup.GetComboSelectedForOutput.return_value = [False, 0]
        self.assertEqual(self.current()["status"], "error")
        self.select.assert_not_called()
        self.setup.SetComboSelectedForOutput.assert_not_called()

    def test_complete_rows_with_failure_code_cannot_pass(self):
        self.read.return_value[-1] = 1
        self.assertEqual(self.report()["status"], "error")
        self.select.assert_called_with("EQX", False)

    def test_signed_boundary_and_mixed_selections(self):
        data = self.report()["data"]
        self.assertEqual(data["summary"]["total_checks"], 4)
        self.assertEqual(data["summary"]["failures"], 1)
        self.assertAlmostEqual(data["summary"]["max_drift_ratio"], .0040001, places=12)
        self.assertEqual(data["records"][0]["abs_drift_mm"], 12)
        self.assertEqual(data["records"][1]["step_num"], 2)
        self.assertEqual(self.select.call_args_list, [call("EQX", True), call("EQX", False)])
        self.setup.SetComboSelectedForOutput.assert_not_called()
        self.setup.DeselectAllCasesAndCombosForOutput.assert_not_called()
        self.assertEqual(self.raw()["data"]["summary"]["is1893_failures"], 1)

    def test_complete_at_limit(self):
        self.read.return_value = tuple(response(X1, ("L2", *X1[1:]), Y1, Y2))
        summary = self.report()["data"]["summary"]
        self.assertEqual(summary["total_checks"], 4)
        self.assertEqual(summary["failures"], 0)
        self.assertEqual(summary["overall"], "PASS")

    def test_incomplete_or_corrupt_never_passes(self):
        for bad in (response()[:-1] + [1], response(), response(X1, X2), response(X1, Y1, Y2),
                    response(X1, X2, Y1, ("L2", "EQX", *Y2[2:])),
                    response(X1, X2, Y1, (*Y2[:5], float("nan"), *Y2[6:])),
                    [4, *response(X1, Y1, Y2)[1:]]):
            with self.subTest(bad=bad):
                self.read.return_value = bad
                self.assertEqual(self.report()["status"], "error")

    def test_selection_and_read_errors(self):
        self.select.return_value = 1
        self.assertEqual(self.raw()["status"], "error")
        self.read.assert_not_called()
        self.select.side_effect = [0, 1]
        self.assertEqual(self.raw()["status"], "error")
        self.select.side_effect = None
        self.select.return_value = 0
        self.read.side_effect = RuntimeError("read failed")
        self.assertEqual(self.report()["status"], "error")
        self.select.assert_called_with("EQX", False)
