using OptiStruct.Core.Interop;

namespace EtabsMcp.Server;

/// <summary>
/// Compatibility facade delegating canonical CSI ETABS / SAFE OAPI enumerations to
/// <see cref="CsiOapiConstants"/> in OptiStruct.Core alongside structural modifier presets.
/// </summary>
public static class EtabsConstants
{
    public const double Is1893DriftLimit = CsiOapiConstants.Is1893DriftLimit;

    public static readonly IReadOnlyDictionary<string, int> Units = CsiOapiConstants.Units;
    public static readonly IReadOnlyDictionary<int, string> UnitsReverse = CsiOapiConstants.UnitsReverse;
    public static readonly IReadOnlyDictionary<string, int> ItemTypes = CsiOapiConstants.ItemTypes;
    public static readonly IReadOnlyDictionary<string, int> ItemTypesElm = CsiOapiConstants.ItemTypesElm;
    public static readonly IReadOnlyDictionary<string, int> MaterialTypes = CsiOapiConstants.MaterialTypes;
    public static readonly IReadOnlyDictionary<int, string> MaterialTypesReverse = CsiOapiConstants.MaterialTypesReverse;
    public static readonly IReadOnlyDictionary<string, int> ShellTypes = CsiOapiConstants.ShellTypes;
    public static readonly IReadOnlyDictionary<int, string> ShellTypesReverse = CsiOapiConstants.ShellTypesReverse;
    public static readonly IReadOnlyDictionary<string, int> SlabTypes = CsiOapiConstants.SlabTypes;
    public static readonly IReadOnlyDictionary<int, string> SlabTypesReverse = CsiOapiConstants.SlabTypesReverse;
    public static readonly IReadOnlyDictionary<string, int> SpringNonlinearOptions = CsiOapiConstants.SpringNonlinearOptions;
    public static readonly IReadOnlyDictionary<int, string> SpringNonlinearOptionsReverse = CsiOapiConstants.SpringNonlinearOptionsReverse;
    public static readonly IReadOnlyDictionary<string, int> LoadPatternTypes = CsiOapiConstants.LoadPatternTypes;
    public static readonly IReadOnlyDictionary<int, string> AnalysisStatusNames = CsiOapiConstants.AnalysisStatusNames;
    public static readonly IReadOnlyDictionary<int, string> ObjectTypeNames = CsiOapiConstants.ObjectTypeNames;

    public static readonly IReadOnlyDictionary<string, double> Is1893ZoneFactors =
        new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        {
            ["II"] = 0.10, ["III"] = 0.16, ["IV"] = 0.24, ["V"] = 0.36,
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
