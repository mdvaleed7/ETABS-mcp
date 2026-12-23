using System.Globalization;

namespace EtabsMcp.Server;

public sealed partial class EtabsToolHandlers
{
    // =========================================================================
    //  9. LOADS (7 tools)
    // =========================================================================

    public string DefineLoadPattern(string name, string loadType = "Dead", double selfWeightMultiplier = 0.0)
    {
        try
        {
            EnsureConnected();
            int t = EtabsConstants.LoadPatternTypes.GetValueOrDefault(loadType, 8);
            CheckRet(_etabs.InvokeCom("LoadPatterns", "Add", new object?[] { name, t, selfWeightMultiplier, true }), "LoadPatterns.Add");
            return Ok(new { name, type = loadType, self_weight = selfWeightMultiplier }, $"Load pattern '{name}' defined.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetLoadPatterns()
    {
        try
        {
            EnsureConnected();
            object?[] args = { 0, Array.Empty<string>() };
            CheckRet(_etabs.InvokeCom("LoadPatterns", "GetNameList", args, new[] { 0, 1 }), "LoadPatterns.GetNameList");
            var names = ComEtabsAdapter.ToStringArray(args[1]);
            return Ok(names, $"Found {names.Length} load pattern(s).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string DefineLoadCase(string name, string caseType = "LinearStatic", string modalCase = "MODAL")
    {
        try
        {
            EnsureConnected();
            switch (caseType)
            {
                case "LinearStatic":
                    CheckRet(_etabs.InvokeCom("LoadCases.StaticLinear", "SetCase", new object?[] { name }), "LoadCases.StaticLinear.SetCase");
                    return Ok(new { name, type = caseType }, $"Linear static case '{name}' defined.");
                case "Modal":
                    CheckRet(_etabs.InvokeCom("LoadCases.ModalEigen", "SetCase", new object?[] { name }), "LoadCases.ModalEigen.SetCase");
                    return Ok(new { name, type = caseType }, $"Modal (Eigenvector) case '{name}' defined.");
                case "ResponseSpectrum":
                    CheckRet(_etabs.InvokeCom("LoadCases.ResponseSpectrum", "SetCase", new object?[] { name }), "LoadCases.ResponseSpectrum.SetCase");
                    CheckRet(_etabs.InvokeCom("LoadCases.ResponseSpectrum", "SetModalCase", new object?[] { name, modalCase }), "LoadCases.ResponseSpectrum.SetModalCase");
                    return Ok(new { name, type = caseType, modal_case = modalCase }, $"Response spectrum case '{name}' created.");
                case "NonlinearStatic":
                    CheckRet(_etabs.InvokeCom("LoadCases.StaticNonlinear", "SetCase", new object?[] { name }), "LoadCases.StaticNonlinear.SetCase");
                    return Ok(new { name, type = caseType }, $"Nonlinear static case '{name}' defined.");
                default:
                    return Err($"Unsupported case type '{caseType}'.", "Valid types: LinearStatic, Modal, ResponseSpectrum, NonlinearStatic.");
            }
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string DefineLoadCombo(string name, int comboType = 0, IReadOnlyList<string>? loadNames = null, IReadOnlyList<double>? scaleFactors = null)
    {
        try
        {
            EnsureConnected();
            var names = loadNames ?? Array.Empty<string>();
            var factors = scaleFactors ?? Array.Empty<double>();
            if (names.Count != factors.Count) return Err("load_names and scale_factors must have the same length.");

            CheckRet(_etabs.InvokeCom("RespCombo", "Add", new object?[] { name, comboType }), "RespCombo.Add");
            for (int i = 0; i < names.Count; i++)
                CheckRet(_etabs.InvokeCom("RespCombo", "SetCaseList", new object?[] { name, 0, names[i], factors[i] }, new[] { 1 }), $"RespCombo.SetCaseList({name}, {names[i]})");

            return Ok(new { name, items = names.Count }, $"Load combo '{name}' defined.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AssignPointLoad(
        string name, string loadPattern,
        double f1 = 0, double f2 = 0, double f3 = 0,
        double m1 = 0, double m2 = 0, double m3 = 0,
        bool replace = true, string itemType = "Object")
    {
        try
        {
            EnsureConnected();
            int it = EtabsConstants.ItemTypes.GetValueOrDefault(itemType, 0);
            double[] val = { f1, f2, f3, m1, m2, m3 };
            object?[] args = { name, loadPattern, val, replace, "Global", it };
            CheckRet(_etabs.InvokeCom("PointObj", "SetLoadForce", args, new[] { 2 }), "PointObj.SetLoadForce");
            return Ok(new { name, pattern = loadPattern, values = val }, $"Point load assigned to '{name}'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AssignFrameLoad(
        string name, string loadPattern, double w1, double w2,
        int dir = 10, double dist1 = 0.0, double dist2 = 1.0,
        bool relDist = true, bool replace = true, string itemType = "Object")
    {
        try
        {
            EnsureConnected();
            int it = EtabsConstants.ItemTypes.GetValueOrDefault(itemType, 0);
            object?[] args = { name, loadPattern, 1, dir, dist1, dist2, w1, w2, "Global", relDist, replace, it };
            CheckRet(_etabs.InvokeCom("FrameObj", "SetLoadDistributed", args), "FrameObj.SetLoadDistributed");
            return Ok(new { name, pattern = loadPattern, w1, w2 }, $"Distributed load assigned to frame '{name}'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string AssignAreaLoad(string name, string loadPattern, double value, int dir = 10, bool replace = true, string itemType = "Object")
    {
        try
        {
            EnsureConnected();
            int it = EtabsConstants.ItemTypes.GetValueOrDefault(itemType, 0);
            object?[] args = { name, loadPattern, value, dir, replace, "Global", it };
            CheckRet(_etabs.InvokeCom("AreaObj", "SetLoadUniform", args), "AreaObj.SetLoadUniform");
            return Ok(new { name, pattern = loadPattern, value, dir }, $"Uniform load assigned to area '{name}'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    // =========================================================================
    //  10. ANALYSIS (4 tools)
    // =========================================================================

    public string RunAnalysis()
    {
        try
        {
            EnsureConnected();
            object?[] flags = { 0, Array.Empty<string>(), Array.Empty<bool>() };
            CheckRet(_etabs.InvokeCom("Analyze", "GetRunCaseFlag", flags, new[] { 0, 1, 2 }), "Analyze.GetRunCaseFlag");
            int flagCount = Convert.ToInt32(flags[0], CultureInfo.InvariantCulture);
            if (flagCount <= 0 || flags[1] is not string[] caseNames || flags[2] is not bool[] runFlags ||
                caseNames.Length != flagCount || runFlags.Length != flagCount ||
                caseNames.Any(string.IsNullOrWhiteSpace) || caseNames.Distinct(StringComparer.Ordinal).Count() != flagCount)
                return Err("ETABS did not provide a complete analysis run-case selection. Analysis was not started.");

            var requested = caseNames.Where((_, index) => runFlags[index]).ToArray();
            if (requested.Length == 0)
                return Err("No ETABS analysis cases are selected to run. Analysis was not started.");

            CheckRet(_etabs.InvokeCom("Analyze", "RunAnalysis", Array.Empty<object?>()), "Analyze.RunAnalysis");
            var statuses = ReadAnalysisStatus();
            var byName = statuses.ToDictionary(item => item.case_name, StringComparer.Ordinal);
            var outcome = requested.Select(name =>
            {
                var hasStatus = byName.TryGetValue(name, out var item);
                return new { case_name = name, status_code = hasStatus ? (int?)item.status_code : null,
                    status = hasStatus ? AnalysisStatusLabel(item.status_code) : "Missing" };
            }).ToArray();
            var evidence = new { completed = outcome.All(item => item.status_code == 4),
                api_return_code = 0, requested_cases = outcome };
            return evidence.completed
                ? Ok(evidence, $"ETABS reports all {outcome.Length} requested analysis case(s) finished.")
                : System.Text.Json.JsonSerializer.Serialize(new { status = "error",
                    error = "ETABS returned success from RunAnalysis, but one or more requested cases have not finished. Do not use results.",
                    data = evidence });
        }
        catch (Exception ex) { return Err(ex.Message, "Make sure the model is saved before running analysis."); }
    }

    public string GetAnalysisStatus()
    {
        try
        {
            EnsureConnected();
            var rows = ReadAnalysisStatus();
            return Ok(rows.Select(item => new { @case = item.case_name, status = AnalysisStatusLabel(item.status_code),
                status_code = item.status_code }), $"Found {rows.Length} analysis case(s).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    private (string case_name, int status_code)[] ReadAnalysisStatus()
    {
        object?[] args = { 0, Array.Empty<string>(), Array.Empty<int>() };
        CheckRet(_etabs.InvokeCom("Analyze", "GetCaseStatus", args, new[] { 0, 1, 2 }), "Analyze.GetCaseStatus");
        int n = Convert.ToInt32(args[0], CultureInfo.InvariantCulture);
        if (n < 0 || args[1] is not string[] names || args[2] is not int[] values ||
            names.Length != n || values.Length != n || names.Any(string.IsNullOrWhiteSpace) ||
            names.Distinct(StringComparer.Ordinal).Count() != n)
            throw new InvalidOperationException("ETABS returned inconsistent analysis case statuses.");
        return names.Select((name, index) => (name, values[index])).ToArray();
    }

    private static string AnalysisStatusLabel(int code) => code switch
    {
        1 => "Not Run", 2 => "Could Not Start", 3 => "Not Finished", 4 => "Finished", _ => $"Unknown({code})"
    };

    public string SetActiveDof(bool u1 = true, bool u2 = true, bool u3 = true, bool r1 = true, bool r2 = true, bool r3 = true)
    {
        try
        {
            EnsureConnected();
            bool[] dof = { u1, u2, u3, r1, r2, r3 };
            object?[] args = { dof };
            CheckRet(_etabs.InvokeCom("Analyze", "SetActiveDOF", args, new[] { 0 }), "Analyze.SetActiveDOF");
            return Ok(new { dof }, "Active DOF set.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string DeleteResults(string caseName = "", bool deleteAll = true)
    {
        try
        {
            EnsureConnected();
            CheckRet(_etabs.InvokeCom("Analyze", "DeleteResults", new object?[] { caseName, deleteAll }), "Analyze.DeleteResults");
            return Ok(new { case_name = caseName, delete_all = deleteAll },
                $"Analysis results deleted ({(deleteAll ? "all cases" : $"case '{caseName}'")}). Model is unlocked.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    // =========================================================================
    //  11. RESULTS (5 tools)
    // =========================================================================

    public string SetupResults(IReadOnlyList<string>? caseNames = null, IReadOnlyList<string>? comboNames = null)
    {
        try
        {
            EnsureConnected();
            CheckRet(_etabs.InvokeCom("Results.Setup", "DeselectAllCasesAndCombosForOutput", Array.Empty<object?>()), "Results.Setup.DeselectAllCasesAndCombosForOutput");
            if (caseNames is not null)
                foreach (string c in caseNames) CheckRet(_etabs.SetCaseSelectedForOutput(c, true), $"SetCaseSelectedForOutput({c})");
            if (comboNames is not null)
                foreach (string c in comboNames) CheckRet(_etabs.SetComboSelectedForOutput(c, true), $"SetComboSelectedForOutput({c})");
            return Ok(new { cases = caseNames, combos = comboNames }, "Result output configuration updated.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetJointDisplacements(string name, string itemType = "Object")
    {
        try
        {
            EnsureConnected();
            int it = EtabsConstants.ItemTypesElm.GetValueOrDefault(itemType, 0);
            object?[] args =
            {
                name, it, 0,
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<double>(),
                Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
                Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>()
            };
            CheckRet(_etabs.InvokeCom("Results", "JointDispl", args, new[] { 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13 }), "Results.JointDispl");
            int n = Convert.ToInt32(args[2], CultureInfo.InvariantCulture);
            var obj = ComEtabsAdapter.ToStringArray(args[3]);
            var lc = ComEtabsAdapter.ToStringArray(args[5]);
            var st = ComEtabsAdapter.ToStringArray(args[6]);
            var sn = ComEtabsAdapter.ToDoubleArray(args[7]);
            var u1 = ComEtabsAdapter.ToDoubleArray(args[8]);
            var u2 = ComEtabsAdapter.ToDoubleArray(args[9]);
            var u3 = ComEtabsAdapter.ToDoubleArray(args[10]);
            var r1 = ComEtabsAdapter.ToDoubleArray(args[11]);
            var r2 = ComEtabsAdapter.ToDoubleArray(args[12]);
            var r3 = ComEtabsAdapter.ToDoubleArray(args[13]);

            var rows = Enumerable.Range(0, n).Select(i => new
            {
                @object = obj[i], load_case = lc[i], step = $"{st[i]} {sn[i]}",
                U1 = u1[i], U2 = u2[i], U3 = u3[i], R1 = r1[i], R2 = r2[i], R3 = r3[i]
            }).ToList();
            return Ok(rows, $"Retrieved {n} displacement records.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetJointReactions(string name, string itemType = "Object")
    {
        try
        {
            EnsureConnected();
            int it = EtabsConstants.ItemTypesElm.GetValueOrDefault(itemType, 0);
            object?[] args =
            {
                name, it, 0,
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<double>(),
                Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
                Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>()
            };
            CheckRet(_etabs.InvokeCom("Results", "JointReact", args, new[] { 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13 }), "Results.JointReact");
            int n = Convert.ToInt32(args[2], CultureInfo.InvariantCulture);
            var obj = ComEtabsAdapter.ToStringArray(args[3]);
            var lc = ComEtabsAdapter.ToStringArray(args[5]);
            var f1 = ComEtabsAdapter.ToDoubleArray(args[8]);
            var f2 = ComEtabsAdapter.ToDoubleArray(args[9]);
            var f3 = ComEtabsAdapter.ToDoubleArray(args[10]);
            var m1 = ComEtabsAdapter.ToDoubleArray(args[11]);
            var m2 = ComEtabsAdapter.ToDoubleArray(args[12]);
            var m3 = ComEtabsAdapter.ToDoubleArray(args[13]);

            var rows = Enumerable.Range(0, n).Select(i => new
            {
                @object = obj[i], load_case = lc[i],
                F1 = f1[i], F2 = f2[i], F3 = f3[i], M1 = m1[i], M2 = m2[i], M3 = m3[i]
            }).ToList();
            return Ok(rows, $"Retrieved {n} reaction records.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetFrameForces(string name, string itemType = "Object")
    {
        try
        {
            EnsureConnected();
            int it = EtabsConstants.ItemTypesElm.GetValueOrDefault(itemType, 0);
            object?[] args =
            {
                name, it, 0,
                Array.Empty<string>(), Array.Empty<double>(), Array.Empty<string>(), Array.Empty<double>(),
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<double>(),
                Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
                Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>()
            };
            CheckRet(_etabs.InvokeCom("Results", "FrameForce", args, new[] { 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 }), "Results.FrameForce");
            int n = Convert.ToInt32(args[2], CultureInfo.InvariantCulture);
            var obj = ComEtabsAdapter.ToStringArray(args[3]);
            var sta = ComEtabsAdapter.ToDoubleArray(args[4]);
            var lc = ComEtabsAdapter.ToStringArray(args[7]);
            var p = ComEtabsAdapter.ToDoubleArray(args[10]);
            var v2 = ComEtabsAdapter.ToDoubleArray(args[11]);
            var v3 = ComEtabsAdapter.ToDoubleArray(args[12]);
            var t = ComEtabsAdapter.ToDoubleArray(args[13]);
            var m2 = ComEtabsAdapter.ToDoubleArray(args[14]);
            var m3 = ComEtabsAdapter.ToDoubleArray(args[15]);

            var rows = Enumerable.Range(0, n).Select(i => new
            {
                @object = obj[i], station = sta[i], load_case = lc[i],
                P = p[i], V2 = v2[i], V3 = v3[i], T = t[i], M2 = m2[i], M3 = m3[i]
            }).ToList();
            return Ok(rows, $"Retrieved {n} frame force records.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetBaseReactions()
    {
        try
        {
            EnsureConnected();
            object?[] args =
            {
                0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<double>(),
                Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
                Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
                0.0, 0.0, 0.0
            };
            CheckRet(_etabs.InvokeCom("Results", "BaseReact", args, new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 }), "Results.BaseReact");
            int n = Convert.ToInt32(args[0], CultureInfo.InvariantCulture);
            var lc = ComEtabsAdapter.ToStringArray(args[1]);
            var fx = ComEtabsAdapter.ToDoubleArray(args[4]);
            var fy = ComEtabsAdapter.ToDoubleArray(args[5]);
            var fz = ComEtabsAdapter.ToDoubleArray(args[6]);
            var mx = ComEtabsAdapter.ToDoubleArray(args[7]);
            var my = ComEtabsAdapter.ToDoubleArray(args[8]);
            var mz = ComEtabsAdapter.ToDoubleArray(args[9]);

            var rows = Enumerable.Range(0, n).Select(i => new
            {
                load_case = lc[i], FX = fx[i], FY = fy[i], FZ = fz[i], MX = mx[i], MY = my[i], MZ = mz[i]
            }).ToList();
            return Ok(rows, $"Retrieved {n} base reaction records.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    // =========================================================================
    //  12. SEISMIC (7 tools)
    // =========================================================================

    public string DefineModalCase(string caseName = "MODAL", string modalType = "Eigenvector", int maxModes = 12, int minModes = 1, double shiftValue = 0.0)
    {
        try
        {
            EnsureConnected();
            if (modalType.Equals("Ritz", StringComparison.OrdinalIgnoreCase))
            {
                CheckRet(_etabs.InvokeCom("LoadCases.ModalRitz", "SetCase", new object?[] { caseName }), "LoadCases.ModalRitz.SetCase");
                CheckRet(_etabs.InvokeCom("LoadCases.ModalRitz", "SetNumberModes", new object?[] { caseName, maxModes, minModes }), "LoadCases.ModalRitz.SetNumberModes");
            }
            else
            {
                CheckRet(_etabs.InvokeCom("LoadCases.ModalEigen", "SetCase", new object?[] { caseName }), "LoadCases.ModalEigen.SetCase");
                CheckRet(_etabs.InvokeCom("LoadCases.ModalEigen", "SetNumberModes", new object?[] { caseName, maxModes, minModes }), "LoadCases.ModalEigen.SetNumberModes");
                CheckRet(_etabs.InvokeCom("LoadCases.ModalEigen", "SetParameters", new object?[] { caseName, shiftValue, 1e-9, 0 }), "LoadCases.ModalEigen.SetParameters");
            }
            return Ok(new { case_name = caseName, modal_type = modalType, max_modes = maxModes, min_modes = minModes },
                $"Modal case '{caseName}' defined ({modalType}, {maxModes} modes).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string DefineResponseSpectrum(
        string caseName, string modalCase = "MODAL",
        bool directionX = true, bool directionY = true, bool directionZ = false,
        double scaleX = 1.0, double scaleY = 1.0, double scaleZ = 1.0,
        string modalCombo = "CQC", string dirCombo = "SRSS", double eccRatio = 0.05,
        string funcNameX = "IS1893_X", string funcNameY = "IS1893_Y", string funcNameZ = "")
    {
        try
        {
            EnsureConnected();
            CheckRet(_etabs.InvokeCom("LoadCases.ResponseSpectrum", "SetCase", new object?[] { caseName }), "LoadCases.ResponseSpectrum.SetCase");
            CheckRet(_etabs.InvokeCom("LoadCases.ResponseSpectrum", "SetModalCase", new object?[] { caseName, modalCase }), "LoadCases.ResponseSpectrum.SetModalCase");

            var notes = new List<string>();
            int modalVal = modalCombo.ToUpperInvariant() switch { "SRSS" => 2, "ABS" => 3, "GMC" => 4, _ => 1 };
            try { CheckRet(_etabs.InvokeCom("LoadCases.ResponseSpectrum", "SetModalComb", new object?[] { caseName, modalVal, 0.0, 0.0, 0.0 }), "ResponseSpectrum.SetModalComb"); }
            catch { notes.Add($"Verify modal combination '{modalCombo}' in ETABS UI (SetModalComb not exposed on this ETABS OAPI build)."); }

            int dirVal = dirCombo.Equals("ABS", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
            try { CheckRet(_etabs.InvokeCom("LoadCases.ResponseSpectrum", "SetDirComb", new object?[] { caseName, dirVal, 0.0 }), "ResponseSpectrum.SetDirComb"); }
            catch { notes.Add($"Verify directional combination '{dirCombo}' in ETABS UI (SetDirComb not exposed on this ETABS OAPI build)."); }

            CheckRet(_etabs.InvokeCom("LoadCases.ResponseSpectrum", "SetEccentricity", new object?[] { caseName, eccRatio }), "LoadCases.ResponseSpectrum.SetEccentricity");

            var loadNames = new List<string>();
            var funcs = new List<string>();
            var sfs = new List<double>();
            var angs = new List<double>();
            if (directionX) { loadNames.Add("U1"); funcs.Add(funcNameX); sfs.Add(scaleX); angs.Add(0.0); }
            if (directionY) { loadNames.Add("U2"); funcs.Add(funcNameY); sfs.Add(scaleY); angs.Add(0.0); }
            if (directionZ && !string.IsNullOrWhiteSpace(funcNameZ)) { loadNames.Add("U3"); funcs.Add(funcNameZ); sfs.Add(scaleZ); angs.Add(0.0); }
            if (loadNames.Count == 0) return Err("At least one active spectrum direction is required.");

            string[] csys = Enumerable.Repeat("Global", loadNames.Count).ToArray();
            object?[] loadArgs = { caseName, loadNames.Count, loadNames.ToArray(), funcs.ToArray(), sfs.ToArray(), csys, angs.ToArray() };
            CheckRet(_etabs.InvokeCom("LoadCases.ResponseSpectrum", "SetLoads", loadArgs, new[] { 2, 3, 4, 5, 6 }), "LoadCases.ResponseSpectrum.SetLoads");

            return Ok(new
            {
                case_name = caseName, modal_case = modalCase,
                load_names = loadNames, scale_factors = sfs, angles = angs,
                modal_combination = modalCombo, directional_combination = dirCombo,
                oapi_notes = notes
            }, $"RSA case '{caseName}' defined with {loadNames.Count} direction(s).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetModalResults(string modalCase = "MODAL")
    {
        try
        {
            EnsureConnected();
            using var selection = CsiOutputScope.Select(_etabs, modalCase, requireCase: true);

            object?[] args =
            {
                0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(),
                Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
                Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
                Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
                Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>()
            };
            CheckRet(_etabs.InvokeCom("Results", "ModalParticipatingMassRatios", args, Enumerable.Range(0, 17).ToArray()), "Results.ModalParticipatingMassRatios");
            int n = Convert.ToInt32(args[0], CultureInfo.InvariantCulture);
            var per = ComEtabsAdapter.ToDoubleArray(args[4]);
            var ux = ComEtabsAdapter.ToDoubleArray(args[5]);
            var uy = ComEtabsAdapter.ToDoubleArray(args[6]);
            var uz = ComEtabsAdapter.ToDoubleArray(args[7]);
            var sux = ComEtabsAdapter.ToDoubleArray(args[8]);
            var suy = ComEtabsAdapter.ToDoubleArray(args[9]);
            var suz = ComEtabsAdapter.ToDoubleArray(args[10]);
            var rx = ComEtabsAdapter.ToDoubleArray(args[11]);
            var ry = ComEtabsAdapter.ToDoubleArray(args[12]);
            var rz = ComEtabsAdapter.ToDoubleArray(args[13]);

            var modes = Enumerable.Range(0, n).Select(i => new
            {
                mode = i + 1,
                period_s = Math.Round(per[i], 4),
                frequency_hz = per[i] > 0 ? Math.Round(1.0 / per[i], 4) : 0.0,
                mass_UX = Math.Round(ux[i], 4), mass_UY = Math.Round(uy[i], 4), mass_UZ = Math.Round(uz[i], 4),
                cum_UX = Math.Round(sux[i], 4), cum_UY = Math.Round(suy[i], 4), cum_UZ = Math.Round(suz[i], 4),
                mass_RX = Math.Round(rx[i], 4), mass_RY = Math.Round(ry[i], 4), mass_RZ = Math.Round(rz[i], 4)
            }).ToList();

            double cumUx = modes.Count > 0 ? modes[^1].cum_UX : 0.0;
            double cumUy = modes.Count > 0 ? modes[^1].cum_UY : 0.0;
            bool pass90 = cumUx >= 0.90 && cumUy >= 0.90;

            return Ok(new
            {
                output_case = modalCase,
                period_units = "s",
                frequency_units = "Hz",
                mass_ratios_units = "dimensionless",
                modes,
                is1893_90pct_check = new { cum_UX = cumUx, cum_UY = cumUy, pass = pass90, clause = "IS 1893:2016 Cl. 7.7.5a" }
            }, $"Retrieved {n} modes from case '{modalCase}'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetStoryDrifts(string loadCase = "", string direction = "Both", bool checkIs1893 = true)
    {
        try
        {
            EnsureConnected();
            string dir = direction.Trim().ToUpperInvariant();
            if (dir is not ("X" or "Y" or "ALL" or "BOTH"))
                return Err("direction must be X, Y, or Both.");
            var requests = dir.Length > 1
                ? new Dictionary<string, string> { ["X"] = loadCase, ["Y"] = loadCase }
                : new Dictionary<string, string> { [dir] = loadCase };
            var rows = ReadStrictStoryDrifts(requests);
            double maxRatio = rows.Max(r => Math.Abs(r.DriftRatio));
            int? failures = checkIs1893 ? rows.Count(r => Math.Abs(r.DriftRatio) > Is1893DriftLimit) : null;
            return Ok(new
            {
                drifts = rows.Select(r => new
                {
                    story = r.Story, load_case = r.LoadCase, direction = r.Direction.ToUpperInvariant(),
                    step_type = r.StepType, step_num = r.StepNum, drift_ratio = r.DriftRatio
                }),
                summary = new { total_rows = rows.Count, max_drift_ratio = maxRatio, is1893_limit = Is1893DriftLimit, is1893_failures = failures }
            }, $"Extracted {rows.Count} verified drift row(s).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetStoryForces(string caseOrCombo = "")
    {
        try
        {
            EnsureConnected();
            if (!string.IsNullOrWhiteSpace(caseOrCombo)) return ReadNamedStoryForces(caseOrCombo);
            var result = System.Text.Json.Nodes.JsonNode.Parse(GetTableData("Story Forces", "All")) as System.Text.Json.Nodes.JsonObject;
            if (result?["data"] is System.Text.Json.Nodes.JsonObject data)
            {
                data["model_display_units"] = _etabs.GetStatus().PresentUnits;
                data["requested_case_or_combination"] = caseOrCombo;
            }
            return result?.ToJsonString() ?? Err("Could not decode the Story Forces table response.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string SetIs1893SeismicParams(
        string loadCaseX, string loadCaseY, string zone = "III",
        double importanceFactor = 1.2, double responseReduction = 5.0,
        string soilType = "II", double dampingRatio = 0.05,
        string structureType = "RC_frame", string modalCase = "MODAL", bool applyScaleToRsa = true)
    {
        if (!EtabsConstants.Is1893ZoneFactors.TryGetValue(zone.Trim(), out double z))
            return Err($"Invalid seismic zone '{zone}'.", "Valid zones: II, III, IV, V (IS 1893:2016 Table 3).");
        if (responseReduction <= 0 || importanceFactor <= 0)
            return Err("importance_factor and response_reduction must be positive.");

        const double g = 9.80665;
        double sf = (z * importanceFactor * g) / (2.0 * responseReduction);
        // IS 1893 (Part 1):2016 Table 3 piecewise-linear damping multiplying factor
        double pct = dampingRatio * 100.0;
        double dampFactor = InterpolateIs1893DampingFactor(pct);
        double sfDamped = sf * dampFactor;

        return Ok(new
        {
            applied_to_model = false,
            note = "Calculation-only helper: does not modify ETABS load cases directly. Use etabs_define_response_spectrum to apply verified scale factors.",
            is1893_parameters = new { zone = zone.ToUpperInvariant(), Z_zone_factor = z, I_importance = importanceFactor, R_response_reduction = responseReduction, soil_type = soilType, structure_type = structureType, damping_ratio = dampingRatio, damping_correction = Math.Round(dampFactor, 4), damping_basis = "IS 1893 (Part 1):2016 Table 3 linear interpolation" },
            scale_factor = new { formula = "SF = Z * I * g / (2R)", value_5pct_damp = Math.Round(sf, 4), value_corrected = Math.Round(sfDamped, 4), units = applyScaleToRsa ? "m/s^2 (kN_m_C)" : "ft/s^2 (use value / 0.3048)" },
            load_cases = new { EQX = loadCaseX, EQY = loadCaseY, modal_case = modalCase }
        }, $"IS 1893:2016 Zone {zone.ToUpperInvariant()} — Z={z}, I={importanceFactor}, R={responseReduction}. Calculated scale factor = {Math.Round(sfDamped, 4)} m/s^2 (not written to ETABS).");
    }

    private static double InterpolateIs1893DampingFactor(double dampingPercent)
    {
        // IS 1893 (Part 1):2016 Table 3: multiplying factors for damping percentages
        (double pct, double f)[] table =
        {
            (0.0, 3.20), (2.0, 1.40), (5.0, 1.00), (7.0, 0.90),
            (10.0, 0.80), (15.0, 0.70), (20.0, 0.60), (25.0, 0.55), (30.0, 0.50)
        };
        if (dampingPercent <= table[0].pct) return table[0].f;
        if (dampingPercent >= table[^1].pct) return table[^1].f;
        for (int i = 0; i < table.Length - 1; i++)
        {
            if (dampingPercent <= table[i + 1].pct)
            {
                double t = (dampingPercent - table[i].pct) / (table[i + 1].pct - table[i].pct);
                return table[i].f + t * (table[i + 1].f - table[i].f);
            }
        }
        return 1.00;
    }

    public string CheckIs1893Drift(string loadCaseX, string loadCaseY, IReadOnlyDictionary<string, double>? storyHeightsM = null)
    {
        try
        {
            EnsureConnected();
            if (string.IsNullOrWhiteSpace(loadCaseX) || string.IsNullOrWhiteSpace(loadCaseY))
                return Err("Both load_case_x/rsa_case_x and load_case_y/rsa_case_y are required for IS 1893 drift verification.");
            var requests = new Dictionary<string, string> { ["X"] = loadCaseX, ["Y"] = loadCaseY };
            var rows = ReadStrictStoryDrifts(requests);
            var records = rows.Select(r =>
            {
                double absRatio = Math.Abs(r.DriftRatio);
                double? absDriftMm = storyHeightsM is not null && storyHeightsM.TryGetValue(r.Story, out double hm)
                    ? absRatio * hm * 1000.0
                    : null;
                return new
                {
                    story = r.Story, load_case = r.LoadCase, direction = r.Direction.ToUpperInvariant(),
                    step_type = r.StepType, step_num = r.StepNum, drift_ratio = r.DriftRatio,
                    abs_drift_ratio = absRatio, abs_drift_mm = absDriftMm,
                    status = absRatio <= Is1893DriftLimit ? "PASS" : "FAIL"
                };
            }).ToList();

            int failures = records.Count(r => r.status == "FAIL");
            double maxRatio = records.Max(r => r.abs_drift_ratio);
            return Ok(new
            {
                records,
                summary = new { total_checks = records.Count, failures, max_drift_ratio = maxRatio, limit = Is1893DriftLimit, overall = failures == 0 ? "PASS" : "FAIL" }
            }, failures == 0 ? "IS 1893:2016 Cl. 7.11.1 drift check PASSED." : $"IS 1893 drift check FAILED ({failures} exceedance(s)).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    // =========================================================================
    //  13. DESIGN (4 tools)
    // =========================================================================

    public string RunSteelDesign()
    {
        try
        {
            EnsureConnected();
            CheckRet(_etabs.InvokeCom("DesignSteel", "StartDesign", Array.Empty<object?>()), "DesignSteel.StartDesign");
            return Ok(new { completed = true }, "Steel frame design completed.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string RunConcreteDesign()
    {
        try
        {
            EnsureConnected();
            CheckRet(_etabs.InvokeCom("DesignConcrete", "StartDesign", Array.Empty<object?>()), "DesignConcrete.StartDesign");
            return Ok(new { completed = true }, "Concrete frame design completed.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string GetDesignResultsSummary(string designType, string name = "", string itemType = "Object")
    {
        try
        {
            EnsureConnected();
            int it = EtabsConstants.ItemTypes.GetValueOrDefault(itemType, 0);
            if (designType.Equals("Steel", StringComparison.OrdinalIgnoreCase))
            {
                object?[] args =
                {
                    name, 0, Array.Empty<string>(), Array.Empty<double>(), Array.Empty<int>(),
                    Array.Empty<double>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), it
                };
                CheckRet(_etabs.InvokeCom("DesignSteel", "GetSummaryResults", args, new[] { 1, 2, 3, 4, 5, 6, 7, 8 }), "DesignSteel.GetSummaryResults");
                int n = Convert.ToInt32(args[1], CultureInfo.InvariantCulture);
                var frames = ComEtabsAdapter.ToStringArray(args[2]);
                var ratios = ComEtabsAdapter.ToDoubleArray(args[3]);
                var rTypes = ComEtabsAdapter.ToIntArray(args[4]);
                var locs = ComEtabsAdapter.ToDoubleArray(args[5]);
                var combos = ComEtabsAdapter.ToStringArray(args[6]);
                var errs = ComEtabsAdapter.ToStringArray(args[7]);
                var warns = ComEtabsAdapter.ToStringArray(args[8]);
                var rows = Enumerable.Range(0, n).Select(i => new
                {
                    frame = frames[i], ratio = ratios[i], ratio_type = rTypes[i], location = locs[i],
                    combo = combos[i], error = errs[i], warning = warns[i]
                }).ToList();
                return Ok(rows, $"Retrieved {n} steel design results.");
            }
            if (designType.Equals("Concrete", StringComparison.OrdinalIgnoreCase))
            {
                object?[] args =
                {
                    name, 0, Array.Empty<string>(), Array.Empty<int>(), Array.Empty<double>(),
                    Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(),
                    Array.Empty<string>(), Array.Empty<double>(), Array.Empty<string>(), Array.Empty<double>(),
                    Array.Empty<string>(), Array.Empty<string>(), it
                };
                CheckRet(_etabs.InvokeCom("DesignConcrete", "GetSummaryResultsColumn", args, new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13 }), "DesignConcrete.GetSummaryResultsColumn");
                int n = Convert.ToInt32(args[1], CultureInfo.InvariantCulture);
                var frames = ComEtabsAdapter.ToStringArray(args[2]);
                var locs = ComEtabsAdapter.ToDoubleArray(args[4]);
                var combos = ComEtabsAdapter.ToStringArray(args[5]);
                var areas = ComEtabsAdapter.ToDoubleArray(args[6]);
                var ratios = ComEtabsAdapter.ToDoubleArray(args[7]);
                var errs = ComEtabsAdapter.ToStringArray(args[12]);
                var warns = ComEtabsAdapter.ToStringArray(args[13]);
                var rows = Enumerable.Range(0, n).Select(i => new
                {
                    frame = frames[i], location = locs[i], pmm_combo = combos[i],
                    pmm_area = areas[i], pmm_ratio = ratios[i], error = errs[i], warning = warns[i]
                }).ToList();
                return Ok(rows, $"Retrieved {n} concrete column design results.");
            }
            return Err("design_type must be 'Steel' or 'Concrete'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string SetDesignCode(string designType, string codeName)
    {
        try
        {
            EnsureConnected();
            if (designType.Equals("Steel", StringComparison.OrdinalIgnoreCase))
                CheckRet(_etabs.InvokeCom("DesignSteel", "SetCode", new object?[] { codeName }), "DesignSteel.SetCode");
            else if (designType.Equals("Concrete", StringComparison.OrdinalIgnoreCase))
                CheckRet(_etabs.InvokeCom("DesignConcrete", "SetCode", new object?[] { codeName }), "DesignConcrete.SetCode");
            else
                return Err("design_type must be 'Steel' or 'Concrete'.");
            return Ok(new { type = designType, code = codeName }, $"Design code set to {codeName}.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    // =========================================================================
    //  14. DATABASE TABLES (4 tools)
    // =========================================================================

    public string GetAvailableTables()
    {
        try
        {
            EnsureConnected();
            object?[] args = { 0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<int>(), Array.Empty<bool>() };
            CheckRet(_etabs.InvokeCom("DatabaseTables", "GetAllTables", args, new[] { 0, 1, 2, 3, 4 }), "DatabaseTables.GetAllTables");
            int n = Convert.ToInt32(args[0], CultureInfo.InvariantCulture);
            var keys = ComEtabsAdapter.ToStringArray(args[1]);
            var names = ComEtabsAdapter.ToStringArray(args[2]);
            var itypes = ComEtabsAdapter.ToIntArray(args[3]);
            var empty = ComEtabsAdapter.ToBoolArray(args[4]);
            var tables = Enumerable.Range(0, n).Select(i => new
            {
                name = i < names.Length ? names[i] : "",
                key = i < keys.Length ? keys[i] : "",
                import_type = i < itypes.Length ? (int?)itypes[i] : null,
                is_empty = i < empty.Length ? (bool?)empty[i] : null
            }).ToList();
            return Ok(tables, $"Found {n} tables.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    internal string GetTableData(string tableKey, string groupName, System.Text.Json.Nodes.JsonObject? response) =>
        response is null ? GetTableData(tableKey, groupName) : McpTableProjection.Read(_etabs, "ETABS", tableKey, groupName, response);

    public string GetTableData(string tableKey, string groupName = "")
    {
        try
        {
            EnsureConnected();
            object?[] args = { tableKey, Array.Empty<string>(), groupName, 0, Array.Empty<string>(), 0, Array.Empty<string>() };
            CheckRet(_etabs.InvokeCom("DatabaseTables", "GetTableForDisplayArray", args, new[] { 1, 3, 4, 5, 6 }), "DatabaseTables.GetTableForDisplayArray");
            var fields = ComEtabsAdapter.ToStringArray(args[4]);
            int numRecs = Convert.ToInt32(args[5], CultureInfo.InvariantCulture);
            var data = ComEtabsAdapter.ToStringArray(args[6]);

            if (fields.Length == 0 || numRecs == 0)
                return Ok(new { table_key = tableKey, fields = Array.Empty<string>(), rows = Array.Empty<object>() }, "Table is empty.");

            var rows = new List<Dictionary<string, string?>>(numRecs);
            for (int r = 0; r < numRecs; r++)
            {
                var dict = new Dictionary<string, string?>(fields.Length);
                for (int c = 0; c < fields.Length; c++)
                {
                    int idx = r * fields.Length + c;
                    dict[fields[c]] = idx < data.Length ? data[idx] : null;
                }
                rows.Add(dict);
            }
            return Ok(new { table_key = tableKey, fields, rows }, $"Retrieved {numRecs} rows from '{tableKey}'.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string SetTableData(string tableKey, IReadOnlyList<string> fields, IReadOnlyList<IReadOnlyList<string>> dataRows)
    {
        try
        {
            EnsureConnected();
            var flat = new List<string>(dataRows.Count * fields.Count);
            foreach (var row in dataRows)
            {
                if (row.Count != fields.Count) return Err("All rows must have the same number of elements as 'fields'.");
                flat.AddRange(row);
            }
            object?[] args = { tableKey, 1, fields.ToArray(), dataRows.Count, flat.ToArray() };
            CheckRet(_etabs.InvokeCom("DatabaseTables", "SetTableForEditingArray", args, new[] { 1, 2, 4 }), "DatabaseTables.SetTableForEditingArray");
            return Ok(new { table_key = tableKey, rows_added = dataRows.Count }, "Table edits staged. Call etabs_apply_table_edits to apply.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string ApplyTableEdits(bool fillImportLog = true)
    {
        try
        {
            EnsureConnected();
            object?[] args = { fillImportLog, 0, 0, 0, 0, "" };
            CheckRet(_etabs.InvokeCom("DatabaseTables", "ApplyEditedTables", args, new[] { 1, 2, 3, 4, 5 }), "DatabaseTables.ApplyEditedTables");
            int fatal = Convert.ToInt32(args[1], CultureInfo.InvariantCulture);
            int errs = Convert.ToInt32(args[2], CultureInfo.InvariantCulture);
            int warns = Convert.ToInt32(args[3], CultureInfo.InvariantCulture);
            int info = Convert.ToInt32(args[4], CultureInfo.InvariantCulture);
            string log = Convert.ToString(args[5]) ?? "";
            return Ok(new { fatal_errors = fatal, errors = errs, warnings = warns, info_messages = info, import_log = log },
                fatal > 0 || errs > 0 ? $"Table edits applied with {errs} errors and {fatal} fatal errors." : "Table edits applied.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    // =========================================================================
    //  STRICT DRIFT ENGINE (shared by GetStoryDrifts & CheckIs1893Drift)
    // =========================================================================

    private List<StoryDriftRow> ReadStrictStoryDrifts(IReadOnlyDictionary<string, string> requests)
    {
        if (requests.Values.Any(v=>!string.IsNullOrWhiteSpace(v)))
        {
            if (requests.Values.Any(string.IsNullOrWhiteSpace))
                throw new InvalidOperationException("Do not mix named and current-only result scopes.");
            return ReadNamedStoryDrifts(requests);
        }
        var storyList = _etabs.GetStoryNames();
        var stories = new HashSet<string>(storyList);
        if (stories.Count == 0 || stories.Count != storyList.Count || stories.Any(string.IsNullOrWhiteSpace))
            throw new InvalidOperationException("Missing or ambiguous model stories.");

        bool currentOnly = requests.Values.All(string.IsNullOrWhiteSpace);
        var expected = new HashSet<(string Story, string Case, string Dir)>();
        var sources = new HashSet<string>();
        var restoreActions = new Stack<Action>();

        StoryDriftTableResult table;
        try
        {
            foreach (var (names, isCase) in new[] { (_etabs.GetLoadCaseNames(), true), (_etabs.GetLoadComboNames(), false) })
            {
                foreach (string name in names)
                {
                    var matchedAxes = requests.Where(kv => string.IsNullOrWhiteSpace(kv.Value) || kv.Value == name).Select(kv => kv.Key).ToList();
                    if (matchedAxes.Count == 0) continue;
                    if (!sources.Add(name))
                        throw new InvalidOperationException($"Ambiguous output name '{name}' appears in both cases and combos.");

                    var (selected, getRet) = isCase
                        ? _etabs.GetCaseSelectedForOutput(name)
                        : _etabs.GetComboSelectedForOutput(name);
                    if (getRet != 0) throw new InvalidOperationException($"GetSelectedForOutput({name}) failed with code {getRet}.");

                    if (!selected)
                    {
                        if (currentOnly) continue;
                        int setRet = isCase
                            ? _etabs.SetCaseSelectedForOutput(name, true)
                            : _etabs.SetComboSelectedForOutput(name, true);
                        if (setRet != 0) throw new InvalidOperationException($"SetSelectedForOutput({name}, true) failed with code {setRet}.");
                        bool capturedIsCase = isCase;
                        string capturedName = name;
                        restoreActions.Push(() =>
                        {
                            int rRet = capturedIsCase
                                ? _etabs.SetCaseSelectedForOutput(capturedName, false)
                                : _etabs.SetComboSelectedForOutput(capturedName, false);
                            if (rRet != 0) throw new InvalidOperationException($"Restore output selection for {capturedName} failed with code {rRet}.");
                        });
                    }
                    foreach (string s in stories)
                        foreach (string ax in matchedAxes)
                            expected.Add((s, name, ax.ToUpperInvariant()));
                }
            }

            if (expected.Count == 0 || !requests.Keys.Select(k => k.ToUpperInvariant()).ToHashSet().SetEquals(expected.Select(e => e.Dir)))
                throw new InvalidOperationException("Missing requested load case/combo output selection.");

            table = _etabs.GetStoryDrifts();
            if (table.ReturnCode != 0)
                throw new InvalidOperationException($"Results.StoryDrifts failed with code {table.ReturnCode}.");
        }
        finally
        {
            Exception? restoreErr = null;
            while (restoreActions.Count > 0)
            {
                try { restoreActions.Pop()(); }
                catch (Exception ex) { restoreErr ??= ex; }
            }
            if (restoreErr is not null) throw restoreErr;
        }

        if (table.DeclaredCount <= 0 || table.Rows.Count != table.DeclaredCount)
            throw new InvalidOperationException("Empty or inconsistent StoryDrifts output.");

        var filtered = new List<StoryDriftRow>();
        var missing = new HashSet<(string Story, string Case, string Dir)>(expected);
        foreach (var row in table.Rows)
        {
            string ax = row.Direction.ToUpperInvariant();
            if (sources.Contains(row.LoadCase) && requests.ContainsKey(ax) && !stories.Contains(row.Story))
                throw new InvalidOperationException($"Unknown story '{row.Story}' in drift results.");
            var key = (row.Story, row.LoadCase, ax);
            if (!expected.Contains(key)) continue;
            if (!double.IsFinite(row.DriftRatio) || !double.IsFinite(row.StepNum))
                throw new InvalidOperationException($"Non-finite drift or step number for {key}.");
            missing.Remove(key);
            filtered.Add(row);
        }
        if (missing.Count > 0)
            throw new InvalidOperationException($"Missing drift results for {missing.Count} story/case/direction pair(s).");
        return filtered;
    }
}
