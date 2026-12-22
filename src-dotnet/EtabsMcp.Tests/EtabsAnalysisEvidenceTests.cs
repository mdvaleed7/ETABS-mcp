using System.Text.Json;
using EtabsMcp.Server;
using Xunit;

namespace EtabsMcp.Tests;

public sealed class EtabsAnalysisEvidenceTests
{
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, true)]
    public void ApiZeroIsNotProofRequestedCasesFinished(int statusCode, bool expectedCompleted)
    {
        var fake = new FakeEtabsAdapter();
        fake.ComHandlers["Analyze.GetRunCaseFlag"] = args =>
        {
            args[0] = 2;
            args[1] = new[] { "QA", "IGNORED" };
            args[2] = new[] { true, false };
            return 0;
        };
        fake.ComHandlers["Analyze.RunAnalysis"] = _ => 0;
        fake.ComHandlers["Analyze.GetCaseStatus"] = args =>
        {
            args[0] = 2;
            args[1] = new[] { "QA", "IGNORED" };
            args[2] = new[] { statusCode, 1 };
            return 0;
        };
        using var result = JsonDocument.Parse(new EtabsToolHandlers(fake).RunAnalysis());
        Assert.Equal(expectedCompleted ? "ok" : "error", result.RootElement.GetProperty("status").GetString());
        var evidence = result.RootElement.GetProperty("data");
        Assert.Equal(expectedCompleted, evidence.GetProperty("completed").GetBoolean());
        Assert.Equal(statusCode, Assert.Single(evidence.GetProperty("requested_cases").EnumerateArray()).GetProperty("status_code").GetInt32());
    }

    [Fact]
    public void MissingRunFlagsDoNotStartSolver()
    {
        var fake = new FakeEtabsAdapter();
        fake.ComHandlers["Analyze.GetRunCaseFlag"] = args =>
        {
            args[0] = 1;
            args[1] = new[] { "QA" };
            args[2] = new[] { false };
            return 0;
        };
        using var result = JsonDocument.Parse(new EtabsToolHandlers(fake).RunAnalysis());
        Assert.Equal("error", result.RootElement.GetProperty("status").GetString());
        Assert.DoesNotContain(fake.ComCalls, call => call.Method == "RunAnalysis");
    }
}
