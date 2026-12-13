from __future__ import annotations

import unittest
from types import SimpleNamespace

from etabs_mcp.helpers import ETABSError, api_outputs, selected_result_case


class SelectionSetup:
    def __init__(self) -> None:
        self.selected = {"DEAD": False, "DL+LL": False}

    def GetCaseSelectedForOutput(self, name: str):
        return [self.selected[name], 0]

    def GetComboSelectedForOutput(self, name: str):
        return [self.selected[name], 0]

    def SetCaseSelectedForOutput(self, name: str, selected: bool):
        self.selected[name] = selected
        return 0

    def SetComboSelectedForOutput(self, name: str, selected: bool):
        self.selected[name] = selected
        return 0


class TestCSIHelpers(unittest.TestCase):
    def test_api_outputs_returns_byref_values_and_checks_final_status(self) -> None:
        self.assertEqual(api_outputs([2, ("A", "B"), 0], "GetNameList"), (2, ("A", "B")))
        with self.assertRaises(ETABSError):
            api_outputs([2, ("A", "B"), 1], "GetNameList")

    def test_selected_result_case_restores_prior_selection(self) -> None:
        setup = SelectionSetup()
        model = SimpleNamespace(
            LoadCases=SimpleNamespace(GetNameList=lambda: [1, ("DEAD",), 0]),
            RespCombo=SimpleNamespace(GetNameList=lambda: [1, ("DL+LL",), 0]),
            Results=SimpleNamespace(Setup=setup),
        )

        with selected_result_case(model, "DEAD"):
            self.assertTrue(setup.selected["DEAD"])
        self.assertEqual(setup.selected, {"DEAD": False, "DL+LL": False})

        with selected_result_case(model, "DL+LL"):
            self.assertTrue(setup.selected["DL+LL"])
        self.assertEqual(setup.selected, {"DEAD": False, "DL+LL": False})


if __name__ == "__main__":
    unittest.main()
