using System.Globalization;

namespace EtabsMcp.Server;

public sealed partial class SafeToolHandlers
{
    // =========================================================================
    //  5. ANALYSIS, SLAB / FOUNDATION DESIGN & VERIFICATION CHECKS (13 tools)
    // =========================================================================

    public string RunAnalysis()
    {
        try
        {
            EnsureConnected();
            CheckRet(_safe.InvokeCom("Analyze", "RunAnalysis", Array.Empty<object?>()), "Analyze.RunAnalysis");
            return Ok(new { completed = true }, "CSI SAFE analysis completed successfully.");
        }
        catch (Exception ex) { return Err(ex.Message, "Ensure the .FDB model is saved and has valid supports or soil springs."); }
    }

    public string GetAnalysisStatus()
    {
        try
        {
            EnsureConnected();
            object?[] args = { 0, Array.Empty<string>(), Array.Empty<int>() };
            CheckRet(_safe.InvokeCom("Analyze", "GetCaseStatus", args, new[] { 0, 1, 2 }), "Analyze.GetCaseStatus");
            var names = ComEtabsAdapter.ToStringArray(args[1]);
            var stats = ComEtabsAdapter.ToIntArray(args[2]);
            var cases = names.Select((nm, i) => new
            {
                @case = nm,
                status = i < stats.Length ? EtabsConstants.AnalysisStatusNames.GetValueOrDefault(stats[i], "Unknown") : "Unknown"
            }).ToList();
            return Ok(cases, $"Found {cases.Count} analysis case(s).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string DeleteResults(string caseName = "", bool deleteAll = true)
    {
        try
        {
            EnsureConnected();
            CheckRet(_safe.InvokeCom("Analyze", "DeleteResults", new object?[] { caseName, deleteAll }), "Analyze.DeleteResults");
            return Ok(new { case_name = caseName, delete_all = deleteAll }, "Analysis results cleared and model unlocked.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string SetupResults(IReadOnlyList<string>? caseNames = null, IReadOnlyList<string>? comboNames = null)
    {
        try
        {
            EnsureConnected();
            CheckRet(_safe.InvokeCom("Results.Setup", "DeselectAllCasesAndCombosForOutput", Array.Empty<object?>()),
                "Results.Setup.DeselectAllCasesAndCombosForOutput");
            if (caseNames is not null)
                foreach (string c in caseNames) CheckRet(_safe.SetCaseSelectedForOutput(c, true), $"SetCaseSelectedForOutput({c})");
            if (comboNames is not null)
                foreach (string c in comboNames) CheckRet(_safe.SetComboSelectedForOutput(c, true), $"SetComboSelectedForOutput({c})");
            return Ok(new { cases = caseNames, combos = comboNames }, "Result output selection updated.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    /// <summary>
    /// Extracts vertical slab deflection or mat settlement (U3) from Results.JointDispl and checks
    /// against span/limit_divisor (e.g. L/240, L/250, L/360, L/480) or explicit max_allowable_deflection.
    /// Computes both peak downward deflection and differential settlement (max - min).
    /// </summary>
    public string CheckSlabDeflection(
        string name = "ALL", string itemType = "Group",
        string? caseOrCombo = null,
        double? spanLength = null, double? spanLimitDivisor = null,
        double? maxAllowableDeflection = null)
    {
        try
        {
            EnsureConnected();
            using var selection = CsiOutputScope.Select(_safe, caseOrCombo);

            // eItemTypeElm: ObjectElm=0, Element=1, GroupElm=2, SelectionElm=3
            int itElm = ResolveItemTypeElm(itemType);
            object?[] args =
            {
                name, itElm, 0,
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<double>(),
                Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
                Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>()
            };
            CheckRet(_safe.InvokeCom("Results", "JointDispl", args, new[] { 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13 }),
                "Results.JointDispl");

            int n = Convert.ToInt32(args[2], CultureInfo.InvariantCulture);
            if (n == 0) return Err("No joint displacement records returned. Ensure analysis has run and a case/combo is selected.");

            var objs = ComEtabsAdapter.ToStringArray(args[3]);
            var elms = ComEtabsAdapter.ToStringArray(args[4]);
            var lcs = ComEtabsAdapter.ToStringArray(args[5]);
            var u3 = ComEtabsAdapter.ToDoubleArray(args[10]);

            double minU3 = double.PositiveInfinity, maxU3 = double.NegativeInfinity;
            int minIdx = 0, maxIdx = 0;
            for (int i = 0; i < n; i++)
            {
                if (double.IsNaN(u3[i]) || double.IsInfinity(u3[i]))
                    return Err($"Non-finite displacement detected at record {i} ({elms[i]}).");
                if (u3[i] < minU3) { minU3 = u3[i]; minIdx = i; }
                if (u3[i] > maxU3) { maxU3 = u3[i]; maxIdx = i; }
            }

            double maxDownward = Math.Max(0.0, -minU3);
            double maxUpwardUplift = Math.Max(0.0, maxU3);
            double differential = maxU3 - minU3;

            double? limit = maxAllowableDeflection;
            string? limitBasis = limit.HasValue ? "Explicit max_allowable_deflection (current model length units)" : null;
            if (!limit.HasValue && spanLength.HasValue && spanLimitDivisor.HasValue && spanLength.Value > 0 && spanLimitDivisor.Value > 0)
            {
                limit = spanLength.Value / spanLimitDivisor.Value;
                limitBasis = $"L/{spanLimitDivisor.Value:0.##} (L={spanLength.Value:0.###} in current model length units)";
            }

            string? checkStatus = limit.HasValue ? (maxDownward <= limit.Value ? "PASS" : "FAIL") : null;
            double? utilization = limit.HasValue && limit.Value > 0 ? Math.Round(maxDownward / limit.Value, 4) : null;

            return Ok(new
            {
                records_evaluated = n,
                model_display_units = _safe.GetStatus().PresentUnits,
                requested_case_or_combination = caseOrCombo,
                max_downward_deflection = Math.Round(maxDownward, 6),
                governing_downward_point = new { @object = objs[minIdx], element = elms[minIdx], load_case = lcs[minIdx], u3 = minU3 },
                max_upward_uplift = Math.Round(maxUpwardUplift, 6),
                governing_upward_point = new { @object = objs[maxIdx], element = elms[maxIdx], load_case = lcs[maxIdx], u3 = maxU3 },
                differential_settlement = Math.Round(differential, 6),
                allowable_limit = limit,
                limit_basis = limitBasis,
                utilization_ratio = utilization,
                check_status = checkStatus
            }, checkStatus is not null
                ? $"Slab/foundation deflection check {checkStatus}: max downward={maxDownward:0.#####} vs limit={limit:0.#####}."
                : $"Extracted {n} vertical deflections: max downward={maxDownward:0.#####}, differential={differential:0.#####}.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    /// <summary>
    /// Extracts shell bending moments (M11, M22, M12, MMax, MMin), membrane forces (F11, F22), and shears (V13, V23, VMax)
    /// from Results.AreaForceShell (26 verified arguments in SAFEv1.dll).
    /// </summary>
    public string GetAreaForces(string name, string itemType = "Object", string? caseOrCombo = null, int maxRows = 200)
    {
        try
        {
            EnsureConnected();
            using var selection = CsiOutputScope.Select(_safe, caseOrCombo);

            int itElm = ResolveItemTypeElm(itemType);
            object?[] args =
            {
                name, itElm, 0,
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(),
                Array.Empty<string>(), Array.Empty<double>(),
                Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
                Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
                Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
                Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
                Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>()
            };
            CheckRet(_safe.InvokeCom("Results", "AreaForceShell", args, Enumerable.Range(2, 24).ToArray()),
                "Results.AreaForceShell");

            int n = Convert.ToInt32(args[2], CultureInfo.InvariantCulture);
            var obj = ComEtabsAdapter.ToStringArray(args[3]);
            var elm = ComEtabsAdapter.ToStringArray(args[4]);
            var pt = ComEtabsAdapter.ToStringArray(args[5]);
            var lc = ComEtabsAdapter.ToStringArray(args[6]);
            var f11 = ComEtabsAdapter.ToDoubleArray(args[9]);
            var f22 = ComEtabsAdapter.ToDoubleArray(args[10]);
            var m11 = ComEtabsAdapter.ToDoubleArray(args[16]);
            var m22 = ComEtabsAdapter.ToDoubleArray(args[17]);
            var m12 = ComEtabsAdapter.ToDoubleArray(args[18]);
            var mmax = ComEtabsAdapter.ToDoubleArray(args[19]);
            var mmin = ComEtabsAdapter.ToDoubleArray(args[20]);
            var v13 = ComEtabsAdapter.ToDoubleArray(args[22]);
            var v23 = ComEtabsAdapter.ToDoubleArray(args[23]);
            var vmax = ComEtabsAdapter.ToDoubleArray(args[24]);

            int take = Math.Min(n, Math.Max(1, maxRows));
            var rows = Enumerable.Range(0, take).Select(i => new
            {
                @object = obj[i], element = elm[i], point = pt[i], load_case = lc[i],
                F11 = f11[i], F22 = f22[i], M11 = m11[i], M22 = m22[i], M12 = m12[i],
                MMax = mmax[i], MMin = mmin[i], V13 = v13[i], V23 = v23[i], VMax = vmax[i]
            }).ToList();

            var envelope = n > 0
                ? new
                {
                    max_M11 = m11.Max(), min_M11 = m11.Min(),
                    max_M22 = m22.Max(), min_M22 = m22.Min(),
                    max_VMax = vmax.Max()
                }
                : null;

            return Ok(new { total_records = n, returned_records = take, model_display_units = _safe.GetStatus().PresentUnits,
                requested_case_or_combination = caseOrCombo, envelope, rows },
                $"Retrieved {take} of {n} shell force records.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    /// <summary>
    /// Extracts pile / support reactions (F1..M3) and optionally checks every pile against allowable compression
    /// and tension (uplift) capacities. Note: positive F3 = upward compression reaction supporting downward loads;
    /// negative F3 = downward tension pull on a pile.
    /// </summary>
    public string CheckPileReactions(
        string name = "ALL", string itemType = "Group",
        string? caseOrCombo = null,
        double? allowableCompression = null, double? allowableTension = null)
    {
        try
        {
            if (!ValidCapacity(allowableCompression))
                return Err("Pile allowable compression, when supplied, must be finite and positive.");
            if (allowableTension.HasValue && (!double.IsFinite(allowableTension.Value) || allowableTension.Value < 0))
                return Err("Pile allowable tension, when supplied, must be finite and nonnegative; zero permits no uplift.");
            EnsureConnected();
            using var selection = CsiOutputScope.Select(_safe, caseOrCombo);

            int itElm = ResolveItemTypeElm(itemType);
            object?[] args =
            {
                name, itElm, 0,
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<double>(),
                Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
                Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>()
            };
            CheckRet(_safe.InvokeCom("Results", "JointReact", args, new[] { 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13 }),
                "Results.JointReact");

            int n = Convert.ToInt32(args[2], CultureInfo.InvariantCulture);
            if (n <= 0)
                return Err("No pile/support reaction records were returned. Run analysis and verify the case and object selection.");
            if (args[3] is not string[] obj || args[5] is not string[] lc ||
                obj.Length != n || lc.Length != n)
                return Err("Pile reaction object/case arrays do not match the reported record count.");

            var components = args.Skip(8).Take(6).Select(value => value as double[]).ToArray();
            if (components.Any(values => values is null || values.Length != n || values.Any(value => !double.IsFinite(value))))
                return Err("Pile reaction force/moment arrays are missing, inconsistent, or non-finite.");
            var f1 = components[0]!;
            var f2 = components[1]!;
            var f3 = components[2]!;
            var m1 = components[3]!;
            var m2 = components[4]!;
            var m3 = components[5]!;

            // Absolute numerical noise floor in the model's present force/moment units.
            const double meshZeroTolerance = 1e-8;
            double maxComp = 0.0, maxTens = 0.0;
            int compFailures = 0, tensFailures = 0, excludedMeshRows = 0, unassessedRows = 0;
            var rows = new List<object>(n);
            for (int i = 0; i < n; i++)
            {
                if (string.IsNullOrWhiteSpace(obj[i]))
                {
                    if (components.All(values => Math.Abs(values![i]) <= meshZeroTolerance))
                    {
                        excludedMeshRows++;
                        continue;
                    }
                    return Err($"Pile reaction record {i + 1} has force or moment but no object identifier.");
                }
                if (string.IsNullOrWhiteSpace(lc[i]))
                    return Err($"Pile reaction record {i + 1} has no load case or combination identifier.");
                double comp = Math.Max(0.0, f3[i]);
                double tens = Math.Max(0.0, -f3[i]);
                if (comp > maxComp) maxComp = comp;
                if (tens > maxTens) maxTens = tens;

                bool compFail = allowableCompression.HasValue && comp > allowableCompression.Value;
                // A zero uplift limit still allows only the documented numerical noise floor.
                bool tensFail = allowableTension.HasValue &&
                    tens > (allowableTension.Value == 0.0 ? meshZeroTolerance : allowableTension.Value);
                if (compFail) compFailures++;
                if (tensFail) tensFailures++;

                bool hasLimits = allowableCompression.HasValue || allowableTension.HasValue;
                bool unassessed = hasLimits && ((!allowableCompression.HasValue && comp > meshZeroTolerance) ||
                    (!allowableTension.HasValue && tens > meshZeroTolerance));
                if (unassessed) unassessedRows++;
                rows.Add(new
                {
                    @object = obj[i], load_case = lc[i],
                    F1 = f1[i], F2 = f2[i], F3 = f3[i], M1 = m1[i], M2 = m2[i], M3 = m3[i],
                    compression = comp, tension_uplift = tens,
                    status = (compFail || tensFail) ? "FAIL" : (unassessed ? "NOT_CHECKED" : hasLimits ? "PASS" : "INFO")
                });
            }

            if (rows.Count == 0)
                return Err($"No object-level pile reaction records were returned ({excludedMeshRows} zero mesh-only records excluded).");
            string overall = (compFailures > 0 || tensFailures > 0) ? "FAIL"
                : unassessedRows > 0 ? "WARNING_UNCHECKED"
                : allowableCompression.HasValue || allowableTension.HasValue ? "PASS" : "INFO";

            return Ok(new
            {
                total_records = rows.Count,
                source_records = n,
                model_display_units = _safe.GetStatus().PresentUnits,
                requested_case_or_combination = caseOrCombo,
                excluded_zero_mesh_records = excludedMeshRows,
                zero_tension_noise_tolerance = meshZeroTolerance,
                not_checked_records = unassessedRows,
                max_compression = Math.Round(maxComp, 4),
                max_tension_uplift = Math.Round(maxTens, 4),
                allowable_compression = allowableCompression,
                allowable_tension = allowableTension,
                compression_failures = compFailures,
                tension_failures = tensFailures,
                overall,
                rows
            }, $"Evaluated {rows.Count} pile/support reaction(s): max compression={maxComp:0.##}, max uplift={maxTens:0.##} ({overall}).");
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
            CheckRet(_safe.InvokeCom("Results", "BaseReact", args, Enumerable.Range(0, 13).ToArray()), "Results.BaseReact");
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
            return Ok(rows, $"Retrieved {n} base reaction record(s).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    /// <summary>
    /// Queries CSI SAFE's Soil Pressures / Area Spring Forces database table, computes peak compressive
    /// soil bearing pressure, checks against allowable Safe Bearing Capacity (allowable_sbc), and detects
    /// uplift / tension separation zones.
    /// </summary>
    private static bool ValidCapacity(double? capacity) =>
        capacity is null || (double.IsFinite(capacity.Value) && capacity.Value > 0.0);

    public string CheckSoilBearing(double? allowableSbc = null, string tableKeyOverride = "", string groupName = "")
    {
        try
        {
            if (!ValidCapacity(allowableSbc)) return Err("allowable_sbc must be finite and positive.");
            EnsureConnected();
            string? resolvedKey = string.IsNullOrWhiteSpace(tableKeyOverride)
                ? FindMatchingTableKey(new[] { "Soil Pressures", "Soil Pressure", "Area Spring Forces" })
                : tableKeyOverride;
            if (string.IsNullOrWhiteSpace(resolvedKey))
                return Err("Could not locate a Soil Pressures table in this SAFE model.",
                    "Ensure analysis has run with soil subgrade springs assigned, or call safe_get_available_tables and pass table_key_override.");

            var (fields, rows) = ReadDisplayTable(resolvedKey, groupName);
            if (rows.Count == 0)
                return Err($"Soil table '{resolvedKey}' returned 0 rows. Run analysis and verify soil subgrade assignments.");

            string? pressureCol = fields.FirstOrDefault(f => f.Equals("SoilPressure", StringComparison.OrdinalIgnoreCase));
            if (!resolvedKey.Equals("Soil Pressures", StringComparison.OrdinalIgnoreCase) || pressureCol is null)
                return Ok(new { table_key = resolvedKey, fields, row_count = rows.Count, overall = "UNVERIFIED", sample_rows = rows.Take(20) },
                    $"Loaded ''{resolvedKey}'' but its pressure field, units or sign convention are not verified. No bearing check was performed.");
            double peakBearing = 0.0;
            double maxTension = 0.0;
            int upliftCount = 0;
            int exceedCount = 0;
            Dictionary<string, string?>? governingRow = null;

            foreach (var row in rows)
            {
                if (!TryParseDouble(row.GetValueOrDefault(pressureCol), out double p))
                    return Err($"Soil table ''{resolvedKey}'' contains a missing or non-finite pressure. No bearing check was performed.");
                // Verified SAFE 22 Soil Pressures / SoilPressure convention: compression is negative.
                double bearingMag = Math.Max(0.0, -p);
                double tensionMag = Math.Max(0.0, p);
                if (bearingMag > peakBearing) { peakBearing = bearingMag; governingRow = row; }
                if (tensionMag > maxTension) maxTension = tensionMag;
                if (Math.Abs(p) < 1e-9 || tensionMag > 1e-6) upliftCount++;
                if (allowableSbc.HasValue && bearingMag > allowableSbc.Value) exceedCount++;
            }

            string status = allowableSbc.HasValue
                ? (exceedCount > 0 ? "FAIL" : (maxTension > 1e-6 || peakBearing <= 0 ? "WARNING_UPLIFT" : "PASS"))
                : (maxTension > 1e-6 || peakBearing <= 0 ? "WARNING_UPLIFT" : "INFO");
            double? dc = allowableSbc.HasValue ? peakBearing / allowableSbc.Value : null;
            if (dc.HasValue && !double.IsFinite(dc.Value))
                return Err("Soil bearing utilization is non-finite. Verify pressure and allowable capacity units.");
            if (dc.HasValue) dc = Math.Round(dc.Value, 4);

            return Ok(new
            {
                table_key = resolvedKey,
                pressure_column = pressureCol,
                model_display_units = _safe.GetStatus().PresentUnits,
                total_records = rows.Count,
                peak_bearing_pressure = Math.Round(peakBearing, 4),
                allowable_sbc = allowableSbc,
                utilization_ratio = dc,
                exceedance_count = exceedCount,
                zero_or_tension_uplift_nodes = upliftCount,
                max_tension_pressure = Math.Round(maxTension, 4),
                overall = status,
                governing_record = governingRow
            }, allowableSbc.HasValue
                ? $"Soil bearing check {status}: peak={peakBearing:0.###} vs allowable SBC={allowableSbc:0.###} (D/C={dc:0.###}, uplift points={upliftCount})."
                : $"Soil pressure summary: peak={peakBearing:0.###}, uplift points={upliftCount} across {rows.Count} records.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    /// <summary>
    /// Queries CSI SAFE's Punching Shear Design database table, screens every column/drop-panel punching ratio
    /// against D/C <= 1.0 (or custom limit), and flags any FAIL or N/C (Not Calculated) locations.
    /// </summary>
    public string CheckPunchingShear(double maxAllowedRatio = 1.0, string tableKeyOverride = "", string groupName = "")
    {
        try
        {
            EnsureConnected();
            if (!ValidCapacity(maxAllowedRatio)) return Err("max_allowed_ratio must be finite and positive.");

            string? resolvedKey = string.IsNullOrWhiteSpace(tableKeyOverride)
                ? FindMatchingTableKey(new[] { "Concrete Slab Design - Punching Shear Data", "Concrete Slab Design - Punching Shear", "Punching Shear" },
                    IsPunchingOutputTable, prioritizeExact: true)
                : tableKeyOverride;
            if (string.IsNullOrWhiteSpace(resolvedKey))
                return Err("Could not locate a Punching Shear table in this SAFE model.",
                    "Run slab design (safe_run_slab_design) first, or call safe_get_available_tables and pass table_key_override.");

            if (!IsPunchingOutputTable(resolvedKey))
                return Err($"Punching shear table '{resolvedKey}' is not a recognized output table.");
            var (fields, rows) = ReadDisplayTable(resolvedKey, groupName);
            if (rows.Count == 0)
                return Err($"Punching shear table '{resolvedKey}' returned 0 rows. Run analysis and slab design first.");

            string? ratioCol = fields.FirstOrDefault(f =>
                f.Contains("Ratio", StringComparison.OrdinalIgnoreCase) ||
                f.Contains("D/C", StringComparison.OrdinalIgnoreCase) ||
                f.Contains("Util", StringComparison.OrdinalIgnoreCase));

            if (ratioCol is null)
                return Err($"Punching shear table '{resolvedKey}' has no identifiable D/C ratio field. No check was performed.");

            var evaluated = new List<object>(rows.Count);
            int failures = 0, notCalculated = 0;
            double maxRatio = 0.0;
            foreach (var row in rows)
            {
                string raw = row.GetValueOrDefault(ratioCol) ?? "";
                bool parsed = TryParseDouble(raw, out double ratio) && ratio >= 0.0;
                string status;
                if (!parsed)
                {
                    status = "NOT_CALCULATED";
                    notCalculated++;
                }
                else
                {
                    if (ratio > maxRatio) maxRatio = ratio;
                    status = ratio <= maxAllowedRatio ? "PASS" : "FAIL";
                    if (status == "FAIL") failures++;
                }
                evaluated.Add(new { ratio = parsed ? (double?)ratio : null, raw_ratio = raw, status, record = row });
            }

            string overall = failures > 0 ? "FAIL" : (notCalculated > 0 ? "WARNING_NC" : "PASS");
            return Ok(new
            {
                table_key = resolvedKey,
                ratio_column = ratioCol,
                ratio_units = "dimensionless",
                total_locations = rows.Count,
                max_punching_ratio = Math.Round(maxRatio, 4),
                limit = maxAllowedRatio,
                failures,
                not_calculated = notCalculated,
                overall,
                locations = evaluated
            }, $"Punching shear check {overall}: max D/C={maxRatio:0.###} (limit {maxAllowedRatio:0.##}, failures={failures}, N/C={notCalculated}).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    /// <summary>Runs concrete slab/mat/footing flexural & shear design (verified SAFEv1.dll: DesignConcreteSlab.StartSlabDesign).</summary>
    public string RunSlabDesign()
    {
        try
        {
            EnsureConnected();
            CheckRet(_safe.InvokeCom("DesignConcreteSlab", "StartSlabDesign", Array.Empty<object?>()),
                "DesignConcreteSlab.StartSlabDesign");
            return Ok(new { completed = true }, "CSI SAFE concrete slab/foundation design completed.");
        }
        catch (Exception ex) { return Err(ex.Message, "Run analysis first (safe_run_analysis) before running slab design."); }
    }

    /// <summary>
    /// Extracts concrete slab/mat/footing strip flexure and shear design results directly from
    /// verified SAFEv1.dll: DesignConcreteSlab.GetSummaryResultsFlexureAndShear (15 ref args).
    /// </summary>
    public string GetSlabDesignResults(int maxRows = 300)
    {
        try
        {
            EnsureConnected();
            object?[] args =
            {
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(),
                Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(),
                Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(),
                Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(),
                Array.Empty<string>(), Array.Empty<string>()
            };
            CheckRet(_safe.InvokeCom("DesignConcreteSlab", "GetSummaryResultsFlexureAndShear", args, Enumerable.Range(0, 15).ToArray()),
                "DesignConcreteSlab.GetSummaryResultsFlexureAndShear");

            var story = ComEtabsAdapter.ToStringArray(args[0]);
            var strip = ComEtabsAdapter.ToStringArray(args[1]);
            var span = ComEtabsAdapter.ToStringArray(args[2]);
            var loc = ComEtabsAdapter.ToStringArray(args[3]);
            var topCombo = ComEtabsAdapter.ToStringArray(args[4]);
            var topMom = ComEtabsAdapter.ToDoubleArray(args[5]);
            var topArea = ComEtabsAdapter.ToDoubleArray(args[6]);
            var botCombo = ComEtabsAdapter.ToStringArray(args[7]);
            var botMom = ComEtabsAdapter.ToDoubleArray(args[8]);
            var botArea = ComEtabsAdapter.ToDoubleArray(args[9]);
            var vCombo = ComEtabsAdapter.ToStringArray(args[10]);
            var vForce = ComEtabsAdapter.ToDoubleArray(args[11]);
            var vArea = ComEtabsAdapter.ToDoubleArray(args[12]);
            var status = ComEtabsAdapter.ToStringArray(args[13]);
            var layer = ComEtabsAdapter.ToStringArray(args[14]);

            int n = strip.Length;
            if (n == 0)
                return Err("No slab/foundation design strip results were returned. Verify design strip assignments and rerun slab design.");
            int take = Math.Min(n, Math.Max(1, maxRows));
            var rows = Enumerable.Range(0, take).Select(i => new
            {
                story = i < story.Length ? story[i] : "",
                strip = strip[i],
                layer = i < layer.Length ? layer[i] : "",
                span_id = i < span.Length ? span[i] : "",
                location = i < loc.Length ? loc[i] : "",
                top_combo = i < topCombo.Length ? topCombo[i] : "",
                top_moment = i < topMom.Length ? topMom[i] : 0.0,
                top_rebar_area = i < topArea.Length ? topArea[i] : 0.0,
                bot_combo = i < botCombo.Length ? botCombo[i] : "",
                bot_moment = i < botMom.Length ? botMom[i] : 0.0,
                bot_rebar_area = i < botArea.Length ? botArea[i] : 0.0,
                shear_combo = i < vCombo.Length ? vCombo[i] : "",
                shear_force = i < vForce.Length ? vForce[i] : 0.0,
                shear_rebar_area = i < vArea.Length ? vArea[i] : 0.0,
                status = i < status.Length ? status[i] : ""
            }).ToList();

            int issues = status.Count(s => !string.IsNullOrWhiteSpace(s) && !s.Equals("No Messages", StringComparison.OrdinalIgnoreCase) && !s.Equals("OK", StringComparison.OrdinalIgnoreCase));
            return Ok(new { total_records = n, returned_records = take, strips_with_messages = issues, rows },
                $"Retrieved {take} of {n} concrete slab/foundation design strip summary record(s).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    /// <summary>Lists all design strips and their geometry/widths via DesignConcreteSlab.DesignStrip (SAFEv1.dll).</summary>
    public string GetDesignStrips()
    {
        try
        {
            EnsureConnected();
            object?[] listArgs = { 0, Array.Empty<string>() };
            CheckRet(_safe.InvokeCom("DesignConcreteSlab.DesignStrip", "GetNameList", listArgs, new[] { 0, 1 }),
                "DesignConcreteSlab.DesignStrip.GetNameList");
            var names = ComEtabsAdapter.ToStringArray(listArgs[1]);
            var strips = new List<object>(names.Length);
            foreach (string nm in names)
            {
                try
                {
                    object?[] sArgs =
                    {
                        nm, 0, Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
                        Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<bool>()
                    };
                    CheckRet(_safe.InvokeCom("DesignConcreteSlab.DesignStrip", "GetDesignStrip_1", sArgs, Enumerable.Range(1, 10).ToArray()),
                        "DesignConcreteSlab.DesignStrip.GetDesignStrip_1");
                    strips.Add(new
                    {
                        name = nm,
                        design_type = Convert.ToInt32(sArgs[1], CultureInfo.InvariantCulture),
                        points = ComEtabsAdapter.ToStringArray(sArgs[2]),
                        x = ComEtabsAdapter.ToDoubleArray(sArgs[3]),
                        y = ComEtabsAdapter.ToDoubleArray(sArgs[4]),
                        width_start_left = ComEtabsAdapter.ToDoubleArray(sArgs[6]),
                        width_start_right = ComEtabsAdapter.ToDoubleArray(sArgs[7]),
                        width_end_left = ComEtabsAdapter.ToDoubleArray(sArgs[8]),
                        width_end_right = ComEtabsAdapter.ToDoubleArray(sArgs[9])
                    });
                }
                catch { strips.Add(new { name = nm }); }
            }
            return Ok(strips, $"Found {strips.Count} design strip(s).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string SetDesignCode(string codeName)
    {
        try
        {
            EnsureConnected();
            CheckRet(_safe.InvokeCom("DesignConcrete", "SetCode", new object?[] { codeName }), "DesignConcrete.SetCode");
            return Ok(new { code = codeName }, $"Concrete design code set to '{codeName}'.");
        }
        catch (Exception ex) { return Err(ex.Message, "Example code names: 'ACI 318-19', 'Indian IS 456:2000', 'Eurocode 2-2004', 'BS 8110 97'."); }
    }

    public string GetTendons()
    {
        try
        {
            EnsureConnected();
            object?[] listArgs = { 0, Array.Empty<string>() };
            CheckRet(_safe.InvokeCom("TendonObj", "GetNameList", listArgs, new[] { 0, 1 }), "TendonObj.GetNameList");
            var names = ComEtabsAdapter.ToStringArray(listArgs[1]);
            return Ok(names, $"Found {names.Length} post-tensioning tendon(s).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    // =========================================================================
    //  6. DATABASE TABLES & GUARDED RAW API ESCAPE HATCH (5 tools)
    // =========================================================================

    public string GetAvailableTables(string filterKeyword = "")
    {
        try
        {
            EnsureConnected();
            object?[] args = { 0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<int>(), Array.Empty<bool>() };
            CheckRet(_safe.InvokeCom("DatabaseTables", "GetAllTables", args, new[] { 0, 1, 2, 3, 4 }), "DatabaseTables.GetAllTables");
            int n = Convert.ToInt32(args[0], CultureInfo.InvariantCulture);
            var keys = ComEtabsAdapter.ToStringArray(args[1]);
            var names = ComEtabsAdapter.ToStringArray(args[2]);
            var itypes = ComEtabsAdapter.ToIntArray(args[3]);
            var empty = ComEtabsAdapter.ToBoolArray(args[4]);

            var tables = Enumerable.Range(0, n)
                .Select(i => new
                {
                    name = i < names.Length ? names[i] : "",
                    key = i < keys.Length ? keys[i] : "",
                    import_type = i < itypes.Length ? (int?)itypes[i] : null,
                    is_empty = i < empty.Length ? (bool?)empty[i] : null
                })
                .Where(t => string.IsNullOrWhiteSpace(filterKeyword) ||
                            t.name.Contains(filterKeyword, StringComparison.OrdinalIgnoreCase) ||
                            t.key.Contains(filterKeyword, StringComparison.OrdinalIgnoreCase))
                .ToList();
            return Ok(tables, $"Found {tables.Count} CSI SAFE database table(s).");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    internal string GetTableData(string tableKey, string groupName, System.Text.Json.Nodes.JsonObject? response) =>
        response is null ? GetTableData(tableKey, groupName) : McpTableProjection.Read(_safe, "SAFE", tableKey, groupName, response);

    public string GetTableData(string tableKey, string groupName = "")
    {
        try
        {
            EnsureConnected();
            var (fields, rows) = ReadDisplayTable(tableKey, groupName);
            return Ok(new { table_key = tableKey, fields, rows },
                rows.Count == 0 ? "Table is empty." : $"Retrieved {rows.Count} rows from '{tableKey}'.");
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
            CheckRet(_safe.InvokeCom("DatabaseTables", "SetTableForEditingArray", args, new[] { 1, 2, 4 }),
                "DatabaseTables.SetTableForEditingArray");
            return Ok(new { table_key = tableKey, rows_added = dataRows.Count },
                "SAFE table edits staged. Call safe_apply_table_edits to apply.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string ApplyTableEdits(bool fillImportLog = true)
    {
        try
        {
            EnsureConnected();
            object?[] args = { fillImportLog, 0, 0, 0, 0, "" };
            CheckRet(_safe.InvokeCom("DatabaseTables", "ApplyEditedTables", args, new[] { 1, 2, 3, 4, 5 }),
                "DatabaseTables.ApplyEditedTables");
            int fatal = Convert.ToInt32(args[1], CultureInfo.InvariantCulture);
            int errs = Convert.ToInt32(args[2], CultureInfo.InvariantCulture);
            int warns = Convert.ToInt32(args[3], CultureInfo.InvariantCulture);
            int info = Convert.ToInt32(args[4], CultureInfo.InvariantCulture);
            string log = Convert.ToString(args[5]) ?? "";
            return Ok(new { fatal_errors = fatal, errors = errs, warnings = warns, info_messages = info, import_log = log },
                fatal > 0 || errs > 0 ? $"Table edits applied with {errs} errors and {fatal} fatal errors." : "SAFE table edits applied.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    public string CallRawApi(string interfacePath, string methodName, object?[]? arguments = null)
    {
        try
        {
            ComEtabsAdapter.ValidateRawApiTarget(interfacePath, methodName);
            EnsureConnected();
            var raw = _safe.InvokeRawApi(interfacePath, methodName, arguments ?? Array.Empty<object?>());
            return Ok(new { raw_return = raw }, $"Called {(string.IsNullOrEmpty(interfacePath) ? "SapModel" : interfacePath)}.{methodName} successfully.");
        }
        catch (Exception ex) { return Err(ex.Message); }
    }

    // =========================================================================
    //  7. NATIVE CSI SAFE PLUGIN AUTHORING & SDK INTROSPECTION (5 tools)
    // =========================================================================

    public string InspectOapiDll(string typeFilter = "cPlugin", string methodFilter = "", string? version = null, string? dllPath = null, int maxTypes = 20, int maxMethodsPerType = 40, string? query = null, string library = "product", int offset = 0) =>
        _pluginBuilder.InspectOapiDll(typeFilter, methodFilter, version, dllPath, maxTypes, maxMethodsPerType, query, library, offset);

    public string InspectTableSchema(string tableKey, bool includeSampleRows = true, int sampleRowCount = 5) =>
        _pluginBuilder.InspectTableSchema(tableKey, includeSampleRows, sampleRowCount);

    public string ScaffoldNativePlugin(string pluginName, string outputDir, string description = "", string uiFramework = "NativeWpf", bool includeStandaloneLauncher = true, string? targetVersion = null, bool overwrite = false, string template = "summary") =>
        _pluginBuilder.ScaffoldNativePlugin(pluginName, outputDir, description, uiFramework, includeStandaloneLauncher, targetVersion, overwrite, template);

    public string BuildAndVerifyPlugin(string projectPath, string configuration = "Release", string? apiDllPath = null, string? targetVersion = null) =>
        _pluginBuilder.BuildAndVerifyPlugin(projectPath, configuration, apiDllPath, targetVersion);

    public string GetPluginDevGuide() => _pluginBuilder.GetPluginDevGuide();

    public string WpfUiListControls(string categoryFilter = "", string searchQuery = "") =>
        WpfUiCatalogTools.ListControls(categoryFilter, searchQuery);

    public string WpfUiGetSnippet(string patternName) =>
        WpfUiCatalogTools.GetSnippet(patternName, "SAFE");

    // =========================================================================
    //  INTERNAL HELPERS
    // =========================================================================

    private static bool IsPunchingOutputTable(string key) =>
        key.Contains("Punching", StringComparison.OrdinalIgnoreCase) &&
        !key.Contains("Overwrite", StringComparison.OrdinalIgnoreCase) &&
        !key.Contains("Input", StringComparison.OrdinalIgnoreCase) &&
        !key.Contains("Preference", StringComparison.OrdinalIgnoreCase);

    private string? FindMatchingTableKey(string[] preferredSubstrings,
        Func<string, bool>? filter = null, bool prioritizeExact = false)
    {
        object?[] args = { 0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<int>(), Array.Empty<bool>() };
        int ret = Convert.ToInt32(_safe.InvokeCom("DatabaseTables", "GetAllTables", args, new[] { 0, 1, 2, 3, 4 }), CultureInfo.InvariantCulture);
        if (ret != 0) return null;

        var keys = ComEtabsAdapter.ToStringArray(args[1]);
        var names = ComEtabsAdapter.ToStringArray(args[2]);
        var empty = ComEtabsAdapter.ToBoolArray(args[4]);
        if (prioritizeExact)
            foreach (string sub in preferredSubstrings)
                foreach (string key in keys)
                    if ((filter is null || filter(key)) && key.Equals(sub, StringComparison.OrdinalIgnoreCase))
                        return key;

        foreach (string sub in preferredSubstrings)
        {
            // Prefer non-empty exact/substring matches first
            for (int i = 0; i < keys.Length; i++)
            {
                bool isEmpty = i < empty.Length && empty[i];
                if (isEmpty) continue;
                string nm = i < names.Length ? names[i] : "";
                if (filter is not null && (!filter(keys[i]) || (!string.IsNullOrEmpty(nm) && !filter(nm)))) continue;
                if (keys[i].Contains(sub, StringComparison.OrdinalIgnoreCase) || nm.Contains(sub, StringComparison.OrdinalIgnoreCase))
                    return keys[i];
            }
        }
        foreach (string sub in preferredSubstrings)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                string nm = i < names.Length ? names[i] : "";
                if (filter is not null && (!filter(keys[i]) || (!string.IsNullOrEmpty(nm) && !filter(nm)))) continue;
                if (keys[i].Contains(sub, StringComparison.OrdinalIgnoreCase) || nm.Contains(sub, StringComparison.OrdinalIgnoreCase))
                    return keys[i];
            }
        }
        return null;
    }

    private (string[] Fields, List<Dictionary<string, string?>> Rows) ReadDisplayTable(string tableKey, string groupName)
    {
        object?[] args = { tableKey, Array.Empty<string>(), groupName, 0, Array.Empty<string>(), 0, Array.Empty<string>() };
        CheckRet(_safe.InvokeCom("DatabaseTables", "GetTableForDisplayArray", args, new[] { 1, 3, 4, 5, 6 }),
            "DatabaseTables.GetTableForDisplayArray");
        var fields = ComEtabsAdapter.ToStringArray(args[4]);
        int numRecs = Convert.ToInt32(args[5], CultureInfo.InvariantCulture);
        var data = ComEtabsAdapter.ToStringArray(args[6]);

        if (numRecs < 0 || (numRecs > 0 && fields.Length == 0) ||
            data.LongLength != (long)numRecs * fields.Length ||
            fields.Any(string.IsNullOrWhiteSpace) ||
            fields.Distinct(StringComparer.OrdinalIgnoreCase).Count() != fields.Length)
            throw new InvalidOperationException($"SAFE display table '{tableKey}' returned an inconsistent field/record shape.");
        var rows = new List<Dictionary<string, string?>>(numRecs);
        if (numRecs == 0) return (fields, rows);
        for (int r = 0; r < numRecs; r++)
        {
            var dict = new Dictionary<string, string?>(fields.Length, StringComparer.OrdinalIgnoreCase);
            for (int c = 0; c < fields.Length; c++)
            {
                int idx = r * fields.Length + c;
                dict[fields[c]] = idx < data.Length ? data[idx] : null;
            }
            rows.Add(dict);
        }
        return (fields, rows);
    }

    private static int ResolveItemTypeElm(string itemType) => itemType.Trim().ToLowerInvariant() switch
    {
        "object" or "objectelm" => 0,
        "element" => 1,
        "group" or "groupelm" => 2,
        "selected" or "selectedobjects" or "selectionelm" => 3,
        _ => 0
    };

    private static bool TryParseDouble(string? raw, out double value)
    {
        value = 0.0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        return double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
