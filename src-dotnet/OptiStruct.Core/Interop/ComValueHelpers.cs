using System.Globalization;

namespace OptiStruct.Core.Interop;

/// <summary>
/// Shared invariant-culture COM SAFEARRAY and scalar conversion helpers
/// used across OptiStruct.Etabs, EtabsMcp.Server, and SharedTransportEtabsAdapter.
/// </summary>
public static class ComValueHelpers
{
    public static int ToInt(object? value) => Convert.ToInt32(value ?? 0, CultureInfo.InvariantCulture);

    public static double ToDouble(object? value) => Convert.ToDouble(value ?? 0.0, CultureInfo.InvariantCulture);

    public static bool ToBool(object? value) => Convert.ToBoolean(value ?? false, CultureInfo.InvariantCulture);

    public static string[] ToStringArray(object? raw) => raw switch
    {
        string[] sa => sa,
        Array arr => arr.Cast<object?>().Select(x => Convert.ToString(x) ?? "").ToArray(),
        _ => Array.Empty<string>()
    };

    public static double[] ToDoubleArray(object? raw) => raw switch
    {
        double[] da => da,
        Array arr => arr.Cast<object?>().Select(x => Convert.ToDouble(x, CultureInfo.InvariantCulture)).ToArray(),
        _ => Array.Empty<double>()
    };

    public static int[] ToIntArray(object? raw) => raw switch
    {
        int[] ia => ia,
        Array arr => arr.Cast<object?>().Select(x => Convert.ToInt32(x, CultureInfo.InvariantCulture)).ToArray(),
        _ => Array.Empty<int>()
    };

    public static bool[] ToBoolArray(object? raw) => raw switch
    {
        bool[] ba => ba,
        Array arr => arr.Cast<object?>().Select(x => Convert.ToBoolean(x, CultureInfo.InvariantCulture)).ToArray(),
        _ => Array.Empty<bool>()
    };

    public static int ParseItemType(string itemType) => itemType.Trim().ToLowerInvariant() switch
    {
        "group" => 1,
        "selectedobjects" or "selected" => 2,
        _ => 0
    };

    public static int ParseItemTypeElm(string itemTypeElm) => itemTypeElm.Trim().ToLowerInvariant() switch
    {
        "element" => 1,
        "group" or "groupelm" => 2,
        "selectedobjects" or "selectionelm" or "selected" => 3,
        _ => 0
    };
}
