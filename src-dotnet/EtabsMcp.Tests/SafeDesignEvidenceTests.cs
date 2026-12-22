using System.Text.Json;
using EtabsMcp.Server;
using Xunit;

namespace EtabsMcp.Tests;

public sealed class SafeDesignEvidenceTests
{
    [Fact]
    public void PileReactionRequiresRecordsAndIgnoresOnlyZeroMeshRows()
    {
        var fake = new FakeEtabsAdapter();
        var h = new SafeToolHandlers(fake);
        AssertError(h.CheckPileReactions(allowableCompression: 100), "No pile");
        AssertError(h.CheckPileReactions(allowableCompression: 0), "finite and positive");
        AssertError(h.CheckPileReactions(allowableTension: double.NaN), "finite and nonnegative");
        AssertError(h.CheckPileReactions(allowableTension: -1), "finite and nonnegative");

        double mesh = 0;
        double actual = 5;
        bool truncate = false;
        fake.ComHandlers["Results.JointReact"] = args =>
        {
            args[2] = 2;
            args[3] = new[] { "PILE1", null };
            args[5] = new[] { "QA_LOAD", "QA_LOAD" };
            for (int i = 8; i <= 13; i++) args[i] = new[] { 0d, 0d };
            args[10] = truncate ? new[] { actual } : new[] { actual, mesh };
            return 0;
        };
        using var valid = JsonDocument.Parse(h.CheckPileReactions(allowableCompression: 100));
        var data = valid.RootElement.GetProperty("data");
        Assert.Equal("PASS", data.GetProperty("overall").GetString());
        Assert.Equal(1, data.GetProperty("total_records").GetInt32());
        Assert.Equal(1, data.GetProperty("excluded_zero_mesh_records").GetInt32());
        actual = -1e-9;  // noise: no meaningful uplift
        using var noUplift = JsonDocument.Parse(h.CheckPileReactions(allowableCompression: 100, allowableTension: 0));
        Assert.Equal("PASS", noUplift.RootElement.GetProperty("data").GetProperty("overall").GetString());
        actual = -0.01;
        using var uplift = JsonDocument.Parse(h.CheckPileReactions(allowableCompression: 100, allowableTension: 0));
        var upliftData = uplift.RootElement.GetProperty("data");
        Assert.Equal("FAIL", upliftData.GetProperty("overall").GetString());
        Assert.Equal(1, upliftData.GetProperty("tension_failures").GetInt32());
        actual = 5;
        mesh = 1;
        AssertError(h.CheckPileReactions(allowableCompression: 100), "no object identifier");
        mesh = 0;
        actual = double.PositiveInfinity;
        AssertError(h.CheckPileReactions(allowableCompression: 100), "non-finite");
        truncate = true;
        actual = 5;
        AssertError(h.CheckPileReactions(allowableCompression: 100), "inconsistent");
    }

    [Fact]
    public void SoilBearingRequiresFinitePressureAndVerifiedSign()
    {
        var fake = new FakeEtabsAdapter();
        var h = new SafeToolHandlers(fake);
        string[] records = { "-5" };
        string field = "SoilPressure";
        fake.ComHandlers["DatabaseTables.GetTableForDisplayArray"] = args =>
        {
            args[4] = new[] { field };
            args[5] = records.Length;
            args[6] = records;
            return 0;
        };
        string Read(string table = "Soil Pressures", double allowable = 100) =>
            h.CheckSoilBearing(allowableSbc: allowable, tableKeyOverride: table);

        using var normal = JsonDocument.Parse(Read());
        var ok = normal.RootElement.GetProperty("data");
        Assert.Equal("PASS", ok.GetProperty("overall").GetString());
        Assert.Equal(0.05, ok.GetProperty("utilization_ratio").GetDouble());
        AssertError(Read(allowable: double.PositiveInfinity), "finite and positive");

        records = new[] { "-5", "NaN" };
        AssertError(Read(), "No bearing check was performed");
        records = new[] { "" };
        AssertError(Read(), "No bearing check was performed");
        records = new[] { "5" };
        using var positive = JsonDocument.Parse(Read());
        var uplift = positive.RootElement.GetProperty("data");
        Assert.Equal("WARNING_UPLIFT", uplift.GetProperty("overall").GetString());
        Assert.Equal(0.0, uplift.GetProperty("peak_bearing_pressure").GetDouble());
        Assert.Equal(5.0, uplift.GetProperty("max_tension_pressure").GetDouble());
        using var alternate = JsonDocument.Parse(Read("Area Spring Forces"));
        Assert.Equal("UNVERIFIED", alternate.RootElement.GetProperty("data").GetProperty("overall").GetString());
        field = "F3";
        using var unknownField = JsonDocument.Parse(Read());
        Assert.Equal("UNVERIFIED", unknownField.RootElement.GetProperty("data").GetProperty("overall").GetString());
    }

    [Fact]
    public void PunchingPrefersExactOutputAndDoesNotPassEmptyOrInvalidResults()
    {
        var fake = new FakeEtabsAdapter();
        var h = new SafeToolHandlers(fake);
        const string output = "Concrete Slab Design - Punching Shear Data";
        const string input = "Concrete Slab Design Overwrites - Punching Shear - General";
        fake.ComHandlers["DatabaseTables.GetAllTables"] = args =>
        {
            args[0] = 2;
            args[1] = args[2] = new[] { input, output };
            args[4] = new[] { false, true };
            return 0;
        };
        string ratio = "";
        fake.ComHandlers["DatabaseTables.GetTableForDisplayArray"] = args =>
        {
            Assert.Equal(output, args[0]);
            args[4] = new[] { "Ratio" };
            args[5] = ratio.Length > 0 ? 1 : 0;
            args[6] = ratio.Length > 0 ? new[] { ratio } : Array.Empty<string>();
            return 0;
        };
        AssertError(h.CheckPunchingShear(), "0 rows");
        AssertError(h.CheckPunchingShear(tableKeyOverride: input), "not a recognized output");
        AssertError(h.CheckPunchingShear(double.NaN), "finite and positive");
        ratio = "-0.5";
        using var invalid = JsonDocument.Parse(h.CheckPunchingShear());
        Assert.Equal("WARNING_NC", invalid.RootElement.GetProperty("data").GetProperty("overall").GetString());
        AssertError(h.GetSlabDesignResults(), "No slab");
    }

    private static void AssertError(string result, string message)
    {
        using var doc = JsonDocument.Parse(result);
        Assert.Equal("error", doc.RootElement.GetProperty("status").GetString());
        Assert.Contains(message, doc.RootElement.GetProperty("error").GetString()!);
    }
}
