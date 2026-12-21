namespace EtabsMcp.Server;

/// <summary>
/// Verified CSI ETABS OAPI enumerations and structural code presets (ETABSv1.dll v22/v23/v24,
/// ACI 318-19, IS 456:2000, IS 1893:2016, and IS 16700:2023).
/// </summary>
public static class EtabsConstants
{
    public const double Is1893DriftLimit = 0.004;

    public static readonly IReadOnlyDictionary<string, int> Units =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["lb_in_F"] = 1, ["lb_ft_F"] = 2, ["kip_in_F"] = 3, ["kip_ft_F"] = 4,
            ["kN_mm_C"] = 5, ["kN_m_C"] = 6, ["kgf_mm_C"] = 7, ["kgf_m_C"] = 8,
            ["N_mm_C"] = 9, ["N_m_C"] = 10, ["Ton_mm_C"] = 11, ["Ton_m_C"] = 12,
            ["kN_cm_C"] = 13, ["kgf_cm_C"] = 14, ["N_cm_C"] = 15, ["Ton_cm_C"] = 16,
        };

    public static readonly IReadOnlyDictionary<int, string> UnitsReverse =
        Units.ToDictionary(kv => kv.Value, kv => kv.Key);

    public static readonly IReadOnlyDictionary<string, int> ItemTypes =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Object"] = 0, ["Objects"] = 0, ["Group"] = 1, ["SelectedObjects"] = 2,
        };

    // Verified against ETABSv1.dll eItemTypeElm (required by cAnalysisResults methods):
    // ObjectElm = 0, Element = 1, GroupElm = 2, SelectionElm = 3.
    public static readonly IReadOnlyDictionary<string, int> ItemTypesElm =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Object"] = 0, ["ObjectElm"] = 0,
            ["Element"] = 1,
            ["Group"] = 2, ["GroupElm"] = 2,
            ["SelectedObjects"] = 3, ["SelectionElm"] = 3,
        };

    public static readonly IReadOnlyDictionary<string, int> MaterialTypes =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Steel"] = 1, ["Concrete"] = 2, ["NoDesign"] = 3, ["Aluminum"] = 4,
            ["ColdFormed"] = 5, ["Rebar"] = 6, ["Tendon"] = 7, ["Masonry"] = 8,
        };

    public static readonly IReadOnlyDictionary<int, string> MaterialTypesReverse =
        MaterialTypes.ToDictionary(kv => kv.Value, kv => kv.Key);

    // Verified against ETABSv1.dll & SAFEv1.dll: Membrane = 3 (NOT 5)
    public static readonly IReadOnlyDictionary<string, int> ShellTypes =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Shell-Thin"] = 1, ["ShellThin"] = 1,
            ["Shell-Thick"] = 2, ["ShellThick"] = 2,
            ["Membrane"] = 3,
            ["Shell-Layered"] = 6, ["Layered"] = 6,
        };

    public static readonly IReadOnlyDictionary<int, string> ShellTypesReverse =
        new Dictionary<int, string>
        {
            [1] = "Shell-Thin", [2] = "Shell-Thick", [3] = "Membrane", [6] = "Shell-Layered"
        };

    // Verified against SAFEv1.dll eSlabType: Slab=0, Drop=1, Stiff_DO_NOT_USE=2, Ribbed=3, Waffle=4, Mat=5, Footing=6
    public static readonly IReadOnlyDictionary<string, int> SlabTypes =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Slab"] = 0, ["Drop"] = 1, ["Stiff"] = 2, ["Ribbed"] = 3,
            ["Waffle"] = 4, ["Mat"] = 5, ["Raft"] = 5, ["Footing"] = 6,
        };

    public static readonly IReadOnlyDictionary<int, string> SlabTypesReverse =
        new Dictionary<int, string>
        {
            [0] = "Slab", [1] = "Drop", [2] = "Stiff", [3] = "Ribbed",
            [4] = "Waffle", [5] = "Mat", [6] = "Footing"
        };

    // Verified against official CSI OAPI documentation for PropAreaSpring.SetAreaSpringProp & PropLineSpring.SetLineSpringProp:
    // NonlinearOption: 0 = Linear (Tension & Compression), 1 = Compression Only, 2 = Tension Only
    public static readonly IReadOnlyDictionary<string, int> SpringNonlinearOptions =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Linear"] = 0,
            ["None"] = 0,
            ["CompressionOnly"] = 1,
            ["Compression-Only"] = 1,
            ["Compression"] = 1,
            ["TensionOnly"] = 2,
            ["Tension-Only"] = 2,
            ["Tension"] = 2,
        };

    public static readonly IReadOnlyDictionary<int, string> SpringNonlinearOptionsReverse =
        new Dictionary<int, string>
        {
            [0] = "Linear", [1] = "CompressionOnly", [2] = "TensionOnly"
        };

    public static readonly IReadOnlyDictionary<string, int> LoadPatternTypes =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Dead"] = 1, ["SuperDead"] = 2, ["Live"] = 3, ["ReduceLive"] = 4,
            ["Quake"] = 5, ["Wind"] = 6, ["Snow"] = 7, ["Other"] = 8,
            ["Move"] = 9, ["Temperature"] = 10, ["RoofLive"] = 11, ["Notional"] = 12,
            ["PatternLive"] = 13, ["Wave"] = 14, ["Braking"] = 15, ["Centrifugal"] = 16,
            ["Friction"] = 17, ["Ice"] = 18, ["WindOnLiveLoad"] = 19, ["HorizPress"] = 20,
            ["VertPress"] = 21, ["Proof"] = 22, ["Rain"] = 23, ["Dust"] = 24, ["Special"] = 25,
            // Additional CSI SAFE foundation & post-tensioning load patterns (verified from SAFEv1.dll eLoadPatternType)
            ["HorizontalEarthPressure"] = 20, ["VerticalEarthPressure"] = 21, ["EarthSurcharge"] = 22,
            ["Settlement"] = 27, ["Shrinkage"] = 28, ["Creep"] = 29, ["WaterloadPressure"] = 30,
            ["LiveLoadSurcharge"] = 31, ["Prestress"] = 34, ["Hyperstatic"] = 35, ["Buoyancy"] = 36,
            ["Bouyancy"] = 36, ["PassiveEarthPressure"] = 44, ["ActiveEarthPressure"] = 45,
        };

    public static readonly IReadOnlyDictionary<string, double> Is1893ZoneFactors =
        new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        {
            ["II"] = 0.10, ["III"] = 0.16, ["IV"] = 0.24, ["V"] = 0.36,
        };

    public static readonly IReadOnlyDictionary<int, string> AnalysisStatusNames =
        new Dictionary<int, string>
        {
            [1] = "Not Run", [2] = "Could Not Start", [3] = "Not Finished", [4] = "Finished"
        };

    public static readonly IReadOnlyDictionary<int, string> ObjectTypeNames =
        new Dictionary<int, string>
        {
            [1] = "Point", [2] = "Frame", [3] = "Cable", [4] = "Tendon",
            [5] = "Area", [6] = "Solid", [7] = "Link"
        };

    // Official ETABS FrameObj.SetModifiers 8-element layout:
    // [0] Area, [1] As2, [2] As3, [3] Torsion, [4] I22 (m2), [5] I33 (m3), [6] Mass, [7] Weight
    public static readonly IReadOnlyDictionary<string, double[]> FramePresets =
        new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["aci_beam"]                = new[] { 1.00, 1.00, 1.00, 0.20, 0.35, 0.35, 1.00, 1.00 },
            ["aci_beam_conservative"]   = new[] { 1.00, 1.00, 1.00, 0.10, 0.25, 0.25, 1.00, 1.00 },
            ["aci_column"]              = new[] { 1.00, 1.00, 1.00, 1.00, 0.70, 0.70, 1.00, 1.00 },
            ["aci_column_conservative"] = new[] { 1.00, 1.00, 1.00, 1.00, 0.50, 0.50, 1.00, 1.00 },
            ["aci_spandrel"]            = new[] { 1.00, 1.00, 1.00, 0.10, 0.20, 0.20, 1.00, 1.00 },
            ["aisc_beam"]               = new[] { 1.00, 1.00, 1.00, 1.00, 1.00, 1.00, 1.00, 1.00 },
            ["is456_beam"]              = new[] { 1.00, 1.00, 1.00, 0.10, 0.35, 0.35, 1.00, 1.00 },
            ["is456_column"]            = new[] { 1.00, 1.00, 1.00, 1.00, 0.70, 0.70, 1.00, 1.00 },
            ["is456_beam_seismic"]      = new[] { 1.00, 1.00, 1.00, 0.10, 0.25, 0.25, 1.00, 1.00 },
            ["is16700_beam_uls"]        = new[] { 1.00, 1.00, 1.00, 0.10, 0.35, 0.35, 1.00, 1.00 },
            ["is16700_beam_sls"]        = new[] { 1.00, 1.00, 1.00, 0.10, 0.70, 0.70, 1.00, 1.00 },
            ["is16700_column_uls"]      = new[] { 1.00, 1.00, 1.00, 1.00, 0.70, 0.70, 1.00, 1.00 },
            ["is16700_column_sls"]      = new[] { 1.00, 1.00, 1.00, 1.00, 0.90, 0.90, 1.00, 1.00 },
        };

    // Official ETABS AreaObj.SetModifiers 10-element layout:
    // [0] F11, [1] F22, [2] F12, [3] M11, [4] M22, [5] M12, [6] V13, [7] V23, [8] Mass, [9] Weight
    public static readonly IReadOnlyDictionary<string, double[]> AreaPresets =
        new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["aci_wall"]            = new[] { 0.70, 0.70, 0.70, 0.70, 0.70, 0.70, 1.00, 1.00, 1.00, 1.00 },
            ["aci_wall_cracked"]    = new[] { 0.35, 0.35, 0.35, 0.35, 0.35, 0.35, 1.00, 1.00, 1.00, 1.00 },
            ["aci_slab"]            = new[] { 1.00, 1.00, 1.00, 0.25, 0.25, 0.25, 1.00, 1.00, 1.00, 1.00 },
            ["aci_slab_joist"]      = new[] { 1.00, 1.00, 1.00, 0.50, 0.50, 0.50, 1.00, 1.00, 1.00, 1.00 },
            ["aci_drop_panel"]      = new[] { 1.00, 1.00, 1.00, 0.50, 0.50, 0.50, 1.00, 1.00, 1.00, 1.00 },
            ["steel_deck"]          = new[] { 1.00, 1.00, 1.00, 1.00, 1.00, 1.00, 1.00, 1.00, 1.00, 1.00 },
            ["is456_wall"]          = new[] { 0.70, 0.70, 0.70, 0.70, 0.70, 0.70, 1.00, 1.00, 1.00, 1.00 },
            ["is456_wall_cracked"]  = new[] { 0.35, 0.35, 0.35, 0.35, 0.35, 0.35, 1.00, 1.00, 1.00, 1.00 },
            ["is456_slab"]          = new[] { 1.00, 1.00, 1.00, 0.25, 0.25, 0.25, 1.00, 1.00, 1.00, 1.00 },
            ["is456_flat_slab"]     = new[] { 1.00, 1.00, 1.00, 0.35, 0.35, 0.35, 1.00, 1.00, 1.00, 1.00 },
            ["is456_ribbed_slab"]   = new[] { 1.00, 1.00, 1.00, 0.50, 0.50, 0.50, 1.00, 1.00, 1.00, 1.00 },
            ["is16700_wall_uls"]    = new[] { 0.70, 0.70, 0.70, 0.70, 0.70, 0.70, 1.00, 1.00, 1.00, 1.00 },
            ["is16700_wall_sls"]    = new[] { 0.90, 0.90, 0.90, 0.90, 0.90, 0.90, 1.00, 1.00, 1.00, 1.00 },
            ["is16700_slab_uls"]    = new[] { 0.25, 0.25, 0.25, 0.25, 0.25, 0.25, 1.00, 1.00, 1.00, 1.00 },
            ["is16700_slab_sls"]    = new[] { 0.35, 0.35, 0.35, 0.35, 0.35, 0.35, 1.00, 1.00, 1.00, 1.00 },
            ["aci_flat_slab"]       = new[] { 1.00, 1.00, 1.00, 0.25, 0.25, 0.25, 1.00, 1.00, 1.00, 1.00 },
            ["aci_mat_uls"]         = new[] { 1.00, 1.00, 1.00, 0.50, 0.50, 0.50, 1.00, 1.00, 1.00, 1.00 },
            ["aci_mat_sls"]         = new[] { 1.00, 1.00, 1.00, 0.70, 0.70, 0.70, 1.00, 1.00, 1.00, 1.00 },
            ["ec2_slab_cracked"]    = new[] { 1.00, 1.00, 1.00, 0.50, 0.50, 0.50, 1.00, 1.00, 1.00, 1.00 },
            ["uncracked"]           = new[] { 1.00, 1.00, 1.00, 1.00, 1.00, 1.00, 1.00, 1.00, 1.00, 1.00 },
        };
}
