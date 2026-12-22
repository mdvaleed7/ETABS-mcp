using OptiStruct.Application.Audit;
using OptiStruct.Application.Commands;
using OptiStruct.Application.Services;
using OptiStruct.Desktop.ViewModels;
using OptiStruct.Etabs.Gateway;
using Xunit;

namespace OptiStruct.Tests;

public class DesktopDashboardTests
{
    [Theory]
    [InlineData(false, false, false, "[FAILED]")]
    [InlineData(false, true, false, "[FAILED]")]
    [InlineData(true, true, false, "[DRY-RUN]")]
    [InlineData(true, false, false, "[NOT APPLIED]")]
    [InlineData(true, false, true, "[APPLIED]")]
    public void Write_status_reports_observed_outcome(bool ok, bool dryRun, bool applied, string prefix)
    {
        var result = new ModificationResult(ok, dryRun, applied, "LoadPattern", "SI", "test outcome", Array.Empty<string>(), "mock");
        Assert.StartsWith(prefix, DashboardViewModel.FormatModificationStatus(result));
    }

    [Fact]
    public async Task Failed_refresh_clears_snapshot_and_disarms_live_writes()
    {
        var transport = new MockCsiComTransport();
        var audit = new AuditLogger();
        using var gateway = new EtabsApiGateway(transport, audit);
        var vm = new DashboardViewModel(new OptiStructWorkspaceService(gateway, audit));
        await vm.InitializeIfConnectedAsync();
        Assert.True(vm.HasCurrentSnapshot);
        Assert.True(vm.CanEnableLiveWrites);
        vm.JointCount = 27;
        vm.AnalysisStatusSummary = "Previous analysis";
        vm.DryRunWrites = false;
        transport.Handlers["GetModelFilename"] = _ => throw new InvalidOperationException("Synthetic COM read failure");

        await vm.InitializeIfConnectedAsync();

        Assert.False(vm.HasCurrentSnapshot);
        Assert.False(vm.CanEnableLiveWrites);
        Assert.True(vm.DryRunWrites);
        Assert.Equal(0, vm.JointCount);
        Assert.Equal("Unavailable", vm.InventoryText);
        Assert.Equal("No verified counts", vm.InventoryDetails);
        Assert.Equal("Not queried", vm.AnalysisStatusSummary);
        Assert.Equal("", vm.ActiveModelPath);
        Assert.False(vm.AssignAreaLoadCommand.CanExecute(null));
        Assert.Contains("Synthetic COM read failure", vm.StatusMessage);
    }

    [Fact]
    public async Task Detach_invalidates_inventory_and_report_but_does_not_exit_host()
    {
        var transport = new MockCsiComTransport();
        var audit = new AuditLogger();
        using var gateway = new EtabsApiGateway(transport, audit);
        var vm = new DashboardViewModel(new OptiStructWorkspaceService(gateway, audit));
        await vm.InitializeIfConnectedAsync();
        vm.FrameCount = 15;
        Assert.True(vm.DisconnectCommand.CanExecute(null));

        // The mock gateway supplies completed tasks; the command reaches completion inline.
        vm.DisconnectCommand.Execute(null);

        Assert.True(transport.Detached);
        Assert.False(vm.HasCurrentSnapshot);
        Assert.Equal(0, vm.FrameCount);
        Assert.Equal("—", vm.PresentUnits);
        Assert.Equal("# No current model report", vm.ActiveReportMarkdown);
        Assert.DoesNotContain(transport.Calls, c => c.Method == "ApplicationExit");
    }
    [Fact]
    public async Task Partial_snapshot_warning_hides_fallback_counts_and_disarms_writes()
    {
        var transport = new MockCsiComTransport();
        var audit = new AuditLogger();
        using var gateway = new EtabsApiGateway(transport, audit);
        var vm = new DashboardViewModel(new OptiStructWorkspaceService(gateway, audit));
        await vm.InitializeIfConnectedAsync();
        Assert.True(vm.HasCurrentSnapshot);
        transport.Handlers["PointObj.Count"] = _ => throw new InvalidOperationException("Seeded missing count");
        await vm.InitializeIfConnectedAsync();
        Assert.False(vm.HasCurrentSnapshot);
        Assert.False(vm.CanEnableLiveWrites);
        Assert.Equal("Unavailable", vm.InventoryText);
        Assert.Equal("No verified counts", vm.InventoryDetails);
        Assert.Equal("Not queried", vm.AnalysisStatusSummary);
        Assert.Empty(vm.Stories);
        Assert.Contains("Seeded missing count", vm.StatusMessage);
        Assert.False(vm.AssignAreaLoadCommand.CanExecute(null));
    }
}

