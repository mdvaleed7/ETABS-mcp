"""
Results tools — extracting analysis results.

Tools:
  - etabs_setup_results
  - etabs_get_joint_displacements
  - etabs_get_joint_reactions
  - etabs_get_frame_forces
  - etabs_get_base_reactions
"""

from __future__ import annotations

from mcp.server.fastmcp import FastMCP

from etabs_mcp.etabs_connection import get_connection
from etabs_mcp.helpers import ITEM_TYPE_ELM, api_outputs, check_ret, error_response, success_response, to_python_list


def register(mcp: FastMCP) -> None:
    """Register results extraction tools on the MCP server."""

    @mcp.tool(
        annotations={"readOnlyHint": False, "destructiveHint": False, "idempotentHint": True, "openWorldHint": False},
    )
    def etabs_setup_results(
        case_names: list[str] | None = None,
        combo_names: list[str] | None = None,
    ) -> str:
        """Configure which load cases/combos to include when extracting results.

        MUST be called before getting displacements, forces, or reactions if you want
        to filter the results.

        Args:
            case_names: List of load cases to select.
            combo_names: List of load combos to select.

        Returns:
            Confirmation.
        """
        try:
            conn = get_connection()
            conn.ensure_connected()
            sm = conn.sap_model

            ret = sm.Results.Setup.DeselectAllCasesAndCombosForOutput()
            if isinstance(ret, tuple):
                check_ret(ret[0], "Results.Setup.DeselectAllCasesAndCombosForOutput")
            else:
                check_ret(ret, "Results.Setup.DeselectAllCasesAndCombosForOutput")

            if case_names:
                for name in case_names:
                    ret = sm.Results.Setup.SetCaseSelectedForOutput(name)
            if combo_names:
                for name in combo_names:
                    ret = sm.Results.Setup.SetComboSelectedForOutput(name)

            return success_response(
                {"cases": case_names, "combos": combo_names},
                message="Result output configuration updated.",
            )
        except Exception as exc:
            return error_response(str(exc))

    @mcp.tool(
        annotations={"readOnlyHint": True, "destructiveHint": False, "idempotentHint": True, "openWorldHint": False},
    )
    def etabs_get_joint_displacements(
        name: str,
        item_type: str = "Object",
    ) -> str:
        """Get joint displacements for a specified point or group.

        Ensure analysis has been run and results are set up.

        Args:
            name: Name of the point or group.
            item_type: "Object", "Group", or "SelectedObjects".

        Returns:
            JSON array of displacements per load case/combo.
        """
        try:
            conn = get_connection()
            conn.ensure_connected()
            sm = conn.sap_model

            it = ITEM_TYPE_ELM.get(item_type, 0)
            (num, obj_names, _, load_cases, step_types, step_nums,
             u1, u2, u3, r1, r2, r3) = api_outputs(
                sm.Results.JointDispl(name, it), "Results.JointDispl"
            )
            obj_names = to_python_list(obj_names)
            load_cases = to_python_list(load_cases)
            step_types = to_python_list(step_types)
            step_nums = to_python_list(step_nums)
            u1, u2, u3 = map(to_python_list, (u1, u2, u3))
            r1, r2, r3 = map(to_python_list, (r1, r2, r3))

            results = []
            for i in range(num):
                results.append({
                    "object": obj_names[i],
                    "load_case": load_cases[i],
                    "step": f"{step_types[i]} {step_nums[i]}",
                    "U1": u1[i], "U2": u2[i], "U3": u3[i],
                    "R1": r1[i], "R2": r2[i], "R3": r3[i],
                })

            return success_response(results, message=f"Retrieved {num} displacement records.")
        except Exception as exc:
            return error_response(str(exc))

    @mcp.tool(
        annotations={"readOnlyHint": True, "destructiveHint": False, "idempotentHint": True, "openWorldHint": False},
    )
    def etabs_get_joint_reactions(
        name: str,
        item_type: str = "Object",
    ) -> str:
        """Get joint reactions (support forces) for a specified point or group.

        Ensure analysis has been run and results are set up.

        Args:
            name: Name of the point or group.
            item_type: "Object", "Group", or "SelectedObjects".

        Returns:
            JSON array of reactions per load case/combo.
        """
        try:
            conn = get_connection()
            conn.ensure_connected()
            sm = conn.sap_model

            it = ITEM_TYPE_ELM.get(item_type, 0)
            (num, obj_names, _, load_cases, _, _,
             f1, f2, f3, m1, m2, m3) = api_outputs(
                sm.Results.JointReact(name, it), "Results.JointReact"
            )
            obj_names = to_python_list(obj_names)
            load_cases = to_python_list(load_cases)
            f1, f2, f3 = map(to_python_list, (f1, f2, f3))
            m1, m2, m3 = map(to_python_list, (m1, m2, m3))

            results = []
            for i in range(num):
                results.append({
                    "object": obj_names[i],
                    "load_case": load_cases[i],
                    "F1": f1[i], "F2": f2[i], "F3": f3[i],
                    "M1": m1[i], "M2": m2[i], "M3": m3[i],
                })

            return success_response(results, message=f"Retrieved {num} reaction records.")
        except Exception as exc:
            return error_response(str(exc))

    @mcp.tool(
        annotations={"readOnlyHint": True, "destructiveHint": False, "idempotentHint": True, "openWorldHint": False},
    )
    def etabs_get_frame_forces(
        name: str,
        item_type: str = "Object",
    ) -> str:
        """Get frame internal forces (P, V2, V3, T, M2, M3).

        Ensure analysis has been run and results are set up.

        Args:
            name: Name of the frame or group.
            item_type: "Object", "Group", or "SelectedObjects".

        Returns:
            JSON array of frame forces.
        """
        try:
            conn = get_connection()
            conn.ensure_connected()
            sm = conn.sap_model

            it = ITEM_TYPE_ELM.get(item_type, 0)
            (num, obj_names, obj_sta, _, _, load_cases, _,
             _, p, v2, v3, t, m2, m3) = api_outputs(
                sm.Results.FrameForce(name, it), "Results.FrameForce"
            )
            obj_names = to_python_list(obj_names)
            obj_sta = to_python_list(obj_sta)
            load_cases = to_python_list(load_cases)
            p, v2, v3, t, m2, m3 = map(to_python_list, (p, v2, v3, t, m2, m3))

            results = []
            for i in range(num):
                results.append({
                    "object": obj_names[i],
                    "station": obj_sta[i],
                    "load_case": load_cases[i],
                    "P": p[i], "V2": v2[i], "V3": v3[i],
                    "T": t[i], "M2": m2[i], "M3": m3[i],
                })

            return success_response(results, message=f"Retrieved {num} frame force records.")
        except Exception as exc:
            return error_response(str(exc))

    @mcp.tool(
        annotations={"readOnlyHint": True, "destructiveHint": False, "idempotentHint": True, "openWorldHint": False},
    )
    def etabs_get_base_reactions() -> str:
        """Get global base reactions for the model.

        Returns:
            JSON array of base reactions per load case.
        """
        try:
            conn = get_connection()
            conn.ensure_connected()
            sm = conn.sap_model

            (num, load_cases, _, _, fx, fy, fz, mx, my, mz, _, _, _) = api_outputs(
                sm.Results.BaseReact(), "Results.BaseReact"
            )
            load_cases = to_python_list(load_cases)
            fx, fy, fz, mx, my, mz = map(to_python_list, (fx, fy, fz, mx, my, mz))

            results = []
            for i in range(num):
                results.append({
                    "load_case": load_cases[i],
                    "FX": fx[i], "FY": fy[i], "FZ": fz[i],
                    "MX": mx[i], "MY": my[i], "MZ": mz[i],
                })

            return success_response(results, message=f"Retrieved {num} base reaction records.")
        except Exception as exc:
            return error_response(str(exc))
