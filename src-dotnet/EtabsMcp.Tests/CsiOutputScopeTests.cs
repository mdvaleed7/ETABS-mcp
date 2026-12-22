using System.Text.Json;
using EtabsMcp.Server;
using Xunit;

namespace EtabsMcp.Tests;

public sealed class CsiOutputScopeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SafeResultReadRestoresPreviousCaseAndCombinationWhenReadSucceedsOrFails(bool fail)
    {
        var adapter = new FakeEtabsAdapter
        {
            Cases = new[] { "TRACE", "EXISTING" },
            Combos = new[] { "CURRENT_COMBO" }
        };
        adapter.CaseSelected["EXISTING"] = true;
        adapter.ComboSelected["CURRENT_COMBO"] = true;
        adapter.ComHandlers["Results.JointDispl"] = args =>
        {
            Assert.True(adapter.CaseSelected["TRACE"]);
            Assert.False(adapter.CaseSelected["EXISTING"]);
            Assert.False(adapter.ComboSelected["CURRENT_COMBO"]);
            if (fail) return 2;
            args[2] = 1;
            args[3] = new[] { "P1" };
            args[4] = new[] { "P1" };
            args[5] = new[] { "TRACE" };
            args[10] = new[] { -0.005 };
            return 0;
        };

        using var reply = JsonDocument.Parse(new SafeToolHandlers(adapter).CheckSlabDeflection(caseOrCombo: "TRACE"));
        Assert.Equal(fail ? "error" : "ok", reply.RootElement.GetProperty("status").GetString());
        Assert.False(adapter.CaseSelected["TRACE"]);
        Assert.True(adapter.CaseSelected["EXISTING"]);
        Assert.True(adapter.ComboSelected["CURRENT_COMBO"]);
        if (!fail)
        {
            var data = reply.RootElement.GetProperty("data");
            Assert.Equal(0.005, data.GetProperty("max_downward_deflection").GetDouble());
            Assert.Equal("TRACE", data.GetProperty("requested_case_or_combination").GetString());
            Assert.Equal("kN_m_C", data.GetProperty("model_display_units").GetString());
        }
    }

    [Fact]
    public void MissingOrAmbiguousResultNameDoesNotAlterSelections()
    {
        var adapter = new FakeEtabsAdapter
        {
            Cases = new[] { "DUPLICATE" },
            Combos = new[] { "DUPLICATE" }
        };
        var handler = new SafeToolHandlers(adapter);
        using var both = JsonDocument.Parse(handler.CheckPileReactions(caseOrCombo: "DUPLICATE"));
        using var missing = JsonDocument.Parse(handler.CheckPileReactions(caseOrCombo: "MISSING"));
        Assert.Equal("error", both.RootElement.GetProperty("status").GetString());
        Assert.Equal("error", missing.RootElement.GetProperty("status").GetString());
        Assert.Empty(adapter.SelectionCalls);
        Assert.Empty(adapter.ComCalls);
    }
}
