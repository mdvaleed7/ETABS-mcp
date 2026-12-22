using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace EtabsMcp.Server;

// Opt-in projection of raw CSI table data. No cache, model edits, normalization, or inferred units.
internal static class McpTableProjection
{
    internal static string Read(IEtabsAdapter adapter, string product, string key, string group, JsonObject opts)
    {
        try
        {
            var mode = opts["mode"]?.GetValue<string>() ?? "rows";
            var offset = opts["offset"]?.GetValue<int>() ?? 0;
            var limit = opts["limit"]?.GetValue<int>() ?? 50;
            var cursor = opts["snapshot"]?.GetValue<string>();
            var fieldsWanted = (opts["fields"] as JsonArray)?.Select(x => x!.GetValue<string>()).ToArray();
            if (opts.Any(x => x.Key is not ("mode" or "offset" or "limit" or "fields" or "snapshot")) ||
                mode is not ("rows" or "summary") || offset < 0 || limit is < 1 or > 250 ||
                (offset > 0 && cursor is null) || (mode == "summary" && opts.Any(x => x.Key != "mode")) ||
                (fieldsWanted is not null && (fieldsWanted.Length is < 1 or > 50 || fieldsWanted.Any(string.IsNullOrWhiteSpace)
                 || fieldsWanted.Distinct(StringComparer.Ordinal).Count() != fieldsWanted.Length)))
                return Err("Invalid table_response options. Use summary alone or rows with 1–250 limit; continuation requires snapshot.");

            var before = adapter.GetStatus();
            if (!before.Connected || string.IsNullOrWhiteSpace(before.PresentUnits))
                return Err("Compact response requires a connected CSI product and readable present units.");
            object?[] a = { key, Array.Empty<string>(), group, 0, Array.Empty<string>(), 0, Array.Empty<string>() };
            RequireOk(adapter.InvokeCom("DatabaseTables", "GetTableForDisplayArray", a, [1, 3, 4, 5, 6]), "Read table");
            var keys = ComEtabsAdapter.ToStringArray(a[4]);
            var flat = ComEtabsAdapter.ToStringArray(a[6]);
            int n = Convert.ToInt32(a[5], CultureInfo.InvariantCulture);
            if (n < 0 || (n > 0 && keys.Length == 0) || (long)n * keys.Length != flat.LongLength ||
                keys.Any(string.IsNullOrWhiteSpace) || keys.Distinct(StringComparer.Ordinal).Count() != keys.Length)
                return Err("CSI returned malformed, duplicated, or truncated table data.");

            object?[] aMeta = { key, 0, 0, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<bool>() };
            string?[] units = new string?[keys.Length];
            string unitsStatus = "unavailable";
            object? metaRet = adapter.InvokeCom("DatabaseTables", "GetAllFieldsInTable", aMeta, [1, 2, 3, 4, 5, 6, 7]);
            if (metaRet is int and 0)
            {
                var metaKeys = ComEtabsAdapter.ToStringArray(aMeta[3]);
                var metaUnits = ComEtabsAdapter.ToStringArray(aMeta[6]);
                if (metaKeys.Length == metaUnits.Length && metaKeys.Length == Convert.ToInt32(aMeta[2], CultureInfo.InvariantCulture)
                    && !metaKeys.Any(string.IsNullOrWhiteSpace) && metaKeys.Distinct(StringComparer.Ordinal).Count() == metaKeys.Length)
                {
                    var map = metaKeys.Select((k,i) => (k, unit: metaUnits[i])).ToDictionary(x => x.k, x => x.unit, StringComparer.Ordinal);
                    units = keys.Select(k => map.TryGetValue(k, out var u) && !string.IsNullOrWhiteSpace(u) ? u : null).ToArray();
                    unitsStatus = "vendor_schema_null_unspecified";
                }
            }

            var after = adapter.GetStatus();
            if (!after.Connected || before.ModelFile != after.ModelFile || before.PresentUnits != after.PresentUnits ||
                before.EtabsVersion != after.EtabsVersion || before.ModelIsLocked != after.ModelIsLocked)
                return Err("CSI model, units, or lock state changed during the table read. Retry from offset 0.");

            var shown = fieldsWanted ?? keys;
            var columns = shown.Select(k => Array.IndexOf(keys, k)).ToArray();
            if (columns.Any(c => c < 0)) return Err("Requested field is not in the current table. Inspect mode=summary for exact field keys.");
            if (offset > n) return Err("Offset exceeds current table row count.");
            var fingerprint = Fingerprint(product, key, group, before, a[3], keys, units, flat);
            if (cursor is not null && !string.Equals(cursor, fingerprint, StringComparison.Ordinal))
                return Err("Table snapshot changed. Restart at offset 0; do not merge pages.");
            int returned = mode == "rows" ? Math.Min(limit, n - offset) : 0;
            var data = new
            {
                table_key = key, group_name = group, product, model = before.ModelFile,
                model_identity = string.IsNullOrWhiteSpace(before.ModelFile) ? "unsaved_or_unknown" : "session_path",
                csi_version = before.EtabsVersion, model_locked = before.ModelIsLocked, present_units = before.PresentUnits,
                field_units_status = unitsStatus,
                fields = shown, field_units = columns.Select(i => units[i]).ToArray(),
                omitted_field_count = keys.Length - shown.Length, total_rows = n,
                row_offset = offset, returned_rows = returned, truncated = returned < n || shown.Length < keys.Length,
                next_offset = mode == "rows" && offset + returned < n ? (int?)(offset + returned) : null,
                snapshot = fingerprint,
                rows = Enumerable.Range(offset, returned).Select(r => columns.Select(c => flat[r * keys.Length + c]).ToArray()).ToArray()
            };
            return JsonSerializer.Serialize(new { status = "ok", data });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException) { return Err(ex.GetBaseException().Message); }
    }

    private static string Fingerprint(string product, string key, string group, EtabsStatus status, object? version,
        string[] keys, string?[] units, string[] flat)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Put(string? s)
        {
            var bytes = s is null ? null : Encoding.UTF8.GetBytes(s);
            Span<byte> len = stackalloc byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(len, bytes?.Length ?? -1);
            hash.AppendData(len);
            if (bytes is not null) hash.AppendData(bytes);
        }
        foreach (var s in new[] { product, key, group, status.ModelFile, status.PresentUnits, status.EtabsVersion, status.ConnectionMode,
            status.ModelIsLocked?.ToString(), Convert.ToString(version, CultureInfo.InvariantCulture), keys.Length.ToString(CultureInfo.InvariantCulture),
            flat.Length.ToString(CultureInfo.InvariantCulture) }) Put(s);
        foreach (var k in keys) Put(k);
        foreach (var u in units) Put(u);
        foreach (var value in flat) Put(value);
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static void RequireOk(object? ret, string what)
    {
        if (ret is not int code || code != 0) throw new InvalidOperationException(what + " failed in CSI.");
    }

    private static string Err(string message) => JsonSerializer.Serialize(new { status = "error", error = message });
}