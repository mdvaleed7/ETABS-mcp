namespace OptiStruct.Core.Interop;

/// <summary>
/// Canonical CSI ETABS / SAFE OAPI enumerations directly verified against ETABS 24 ETABSv1.dll
/// (eLoadPatternType, eMatType, eShellType, eItemType, eItemTypeElm, eLoadCaseType, eUnits).
/// Shared across OptiStruct.Etabs, EtabsMcp.Server, and SafeMcp.Server to eliminate duplicate tables.
/// </summary>
public static class CsiOapiConstants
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

    // Verified against ETABSv1.dll eMatType (1..9).
    public static readonly IReadOnlyDictionary<string, int> MaterialTypes =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Steel"] = 1, ["Concrete"] = 2, ["NoDesign"] = 3, ["Aluminum"] = 4,
            ["ColdFormed"] = 5, ["Rebar"] = 6, ["Tendon"] = 7, ["Masonry"] = 8, ["Soil"] = 9,
        };

    public static readonly IReadOnlyDictionary<int, string> MaterialTypesReverse =
        MaterialTypes.ToDictionary(kv => kv.Value, kv => kv.Key);

    // Verified against ETABSv1.dll & SAFEv1.dll eShellType: Membrane = 3 (NOT 5).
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

    // Verified against SAFEv1.dll eSlabType: Slab=0, Drop=1, Stiff_DO_NOT_USE=2, Ribbed=3, Waffle=4, Mat=5, Footing=6.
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

    // NonlinearOption: 0 = Linear (Tension & Compression), 1 = Compression Only, 2 = Tension Only.
    public static readonly IReadOnlyDictionary<string, int> SpringNonlinearOptions =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Linear"] = 0, ["None"] = 0,
            ["CompressionOnly"] = 1, ["Compression-Only"] = 1, ["Compression"] = 1,
            ["TensionOnly"] = 2, ["Tension-Only"] = 2, ["Tension"] = 2,
        };

    public static readonly IReadOnlyDictionary<int, string> SpringNonlinearOptionsReverse =
        new Dictionary<int, string>
        {
            [0] = "Linear", [1] = "CompressionOnly", [2] = "TensionOnly"
        };

    // Verified against ETABSv1.dll eLoadPatternType (includes aliases preserved for backward compatibility).
    public static readonly IReadOnlyDictionary<string, int> LoadPatternTypes =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Dead"] = 1, ["SuperDead"] = 2, ["Live"] = 3, ["ReduceLive"] = 4,
            ["Quake"] = 5, ["Wind"] = 6, ["Snow"] = 7, ["Other"] = 8,
            ["Move"] = 9, ["Temperature"] = 10, ["RoofLive"] = 11, ["Notional"] = 12,
            ["PatternLive"] = 13, ["Wave"] = 14, ["Braking"] = 15, ["Centrifugal"] = 16,
            ["Friction"] = 17, ["Ice"] = 18, ["WindOnLiveLoad"] = 19,
            ["HorizPress"] = 20, ["HorizontalEarthPressure"] = 20,
            ["VertPress"] = 21, ["VerticalEarthPressure"] = 21,
            ["Proof"] = 22, ["EarthSurcharge"] = 22,
            ["Rain"] = 23, ["Dust"] = 24, ["Special"] = 25,
            ["Settlement"] = 27, ["Shrinkage"] = 28, ["Creep"] = 29, ["WaterloadPressure"] = 30,
            ["LiveLoadSurcharge"] = 31, ["Prestress"] = 34, ["Hyperstatic"] = 35,
            ["Buoyancy"] = 36, ["Bouyancy"] = 36, ["Construction"] = 39,
            ["PassiveEarthPressure"] = 44, ["ActiveEarthPressure"] = 45,
        };

    public static readonly IReadOnlyDictionary<int, string> LoadPatternTypesReverse =
        new Dictionary<int, string>
        {
            [1] = "Dead", [2] = "SuperDead", [3] = "Live", [4] = "ReduceLive",
            [5] = "Quake", [6] = "Wind", [7] = "Snow", [8] = "Other",
            [9] = "Move", [10] = "Temperature", [11] = "RoofLive", [12] = "Notional",
            [13] = "PatternLive", [14] = "Wave", [15] = "Braking", [16] = "Centrifugal",
            [17] = "Friction", [18] = "Ice", [19] = "WindOnLiveLoad",
            [20] = "HorizontalEarthPressure", [21] = "VerticalEarthPressure", [22] = "EarthSurcharge",
            [23] = "Rain", [24] = "Dust", [25] = "Special",
            [27] = "Settlement", [28] = "Shrinkage", [29] = "Creep", [30] = "WaterloadPressure",
            [31] = "LiveLoadSurcharge", [34] = "Prestress", [35] = "Hyperstatic",
            [36] = "Buoyancy", [39] = "Construction",
            [44] = "PassiveEarthPressure", [45] = "ActiveEarthPressure",
        };

    // Verified against ETABSv1.dll eLoadCaseType (1..14).
    public static readonly IReadOnlyDictionary<int, string> CaseTypeNames =
        new Dictionary<int, string>
        {
            [1] = "LinearStatic", [2] = "NonlinearStatic", [3] = "Modal", [4] = "ResponseSpectrum",
            [5] = "LinearHistory", [6] = "NonlinearHistory", [7] = "LinearDynamic", [8] = "NonlinearDynamic",
            [9] = "MovingLoad", [10] = "Buckling", [11] = "SteadyState", [12] = "PowerSpectralDensity",
            [13] = "LinearStaticMultiStep", [14] = "HyperStatic"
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
}
