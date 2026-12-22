# Validation | 2026-12-13

Run `python -m unittest discover -s tests -v` after installing this checkout. tests/test_shutdown.py: mock ApplicationExit calls 1 (False) before the fix, 0 after, also 0 on interruption. No live ETABS calls. Pull-request job added; hosted execution pending.

## Limits

**Drift screen (ecc2761 baseline).** The old code accepted a failed empty read. Seven unittest tests now pass including shutdown. tests/test_drift.py supplies independent relative displacements for two 3000 mm stories: EQX +12 mm = 0.004 (at limit), -12.0003 mm = magnitude 0.0040001 (over); EQY +6 and 0 mm = 0.002 and 0. Four checks, one failure; maximum to 12 decimal places. An unrelated 0.1 ratio must not affect the result. Empty, truncated, non-finite, partial, wrong-case and nonzero CSI status fixtures must error. Temporary selection, restoration failures and current-only queries tested.

India, existing IS 1893 Part 1:2016 Cl. 7.11.1 screen only. No change to the 0.004 threshold. Amendment applicability, input scaling, step completeness and real analysis output have not been independently established. No code compliance certification.

**2026-12-20 OAPI signature & comtypes audit (`tests/test_modifiers_and_comtypes.py`).**
Verified directly against `ETABSv1.dll` (ETABS 24):
- Fixed `stiffness_modifiers.py` `FrameObj.SetModifiers` array order (`[Area, As2, As3, Torsion, I22, I33, Mass, Weight]`; previously `I22`/`I33` were written to shear-area slots `[1, 2]`, leaving bending uncracked!), expanded `AreaObj.SetModifiers` from 8 to 10 elements (`+ Mass, Weight`), corrected ACI/IS column axial area to `1.00`, added IS 16700:2023 Table 5/6 presets, and replaced nonexistent `GetNameListInGroup` with `GroupDef.GetAssignments`.
- Fixed `seismic.py` `ResponseSpectrum.SetLoads` to use string DOFs (`["U1", "U2", "U3"]`), 7-argument ETABS OAPI signature (removing bogus `phases`), and `0.0` angle for `"U2"` (previously `90.0` rotated Y onto `-X`), guarded non-existent ETABS 24 `SetModalComb`/`SetDirComb`, switched `etabs_get_story_forces` from nonexistent `Results.StoryForces` to `DatabaseTables.GetTableForDisplayArray("Story Forces", ...)`, supported Ritz modal cases, and fixed `IS1893_R_FACTOR["RC_SW_OMRF"] = 4.0`.
- Fixed comtypes `(ByRef..., status)` unpacking (`status = ret[-1]`) across `helpers.py` (`check_com_ret`), `results.py`, `seismic.py`, `design.py`, `loads.py`, and `stiffness_modifiers.py`. All 11 unit tests pass.

**2026-12-21 Master QA security & full-surface OAPI signature audit (`audit/optistruct-master-qa`):**
Verified every remaining tool module directly against `ETABSv1.dll` (ETABS 24):
- **Security hardening (`generic_api.py`, `etabs_connection.py`)**: Restricted `interface_path` and `method_name` to `^[A-Za-z][A-Za-z0-9_]*$`, blocking private/dunder attribute traversal (`__class__`, `__globals__`, `_`) and blocking `ApplicationExit`/`ApplicationStart` from the generic escape hatch. Added ETABS 24/23 install discovery.
- **`analysis.py`**: Fixed `GetCaseStatus` status-last tuple unpacking (`outputs[1]`, `outputs[2]`) and corrected `DeleteResults(case_name, delete_all)` parameter order (previously passed `(0, "")`).
- **`assignments.py`**: Removed invalid 3rd arg from `AreaObj.SetDiaphragm(name, diaphragm_name)`, and switched pier/spandrel assignment from label-definition methods (`PierLabel.SetPier` / `SpandrelLabel.SetSpandrel`) to `AreaObj`/`FrameObj.SetPier` and `SetSpandrel`.
- **`database_tables.py`**: Fixed `GetAllTables` (5 ByRef outputs), `GetTableForDisplayArray` (`outputs[2..4]`), and `ApplyEditedTables` (6-arg signature with 5 ByRef outputs).
- **`model_geometry.py`**: Switched all tools to `check_com_ret`, fixed `AreaObj.AddByCoord` 4-ref tuple extraction, and replaced nonexistent `PointObj.Delete` with `PointObj.DeleteSpecialPoint`.
- **`properties.py`**: Replaced nonexistent `PropArea.SetShell_1` with verified `PropArea.SetSlab`/`SetWall`, fixed `eShellType.Membrane = 3` (was `5`), fixed `PropMaterial.GetMaterial` 4-ref call, and explicitly documented `cPropRebar` as read-only in ETABS OAPI.
- **`selection.py` & `stories_grids.py` & `model_control.py`**: Fixed `GroupDef.SetGroup` (13 args), `Story.GetStories_2`/`SetStories_2` (`BaseElevation` first, `color[]` last), and `GridSys.SetGridSysCartesian_1` (31 args).
- Updated `.github/workflows/shutdown.yml` (subsequently renamed to `.github/workflows/ci.yml`) to run on both `push` and `pull_request`; added `tests/test_comtypes_all_tools.py`.
