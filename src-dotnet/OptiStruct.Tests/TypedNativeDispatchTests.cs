using OptiStruct.Etabs.Transport;
using Xunit;

namespace OptiStruct.Tests;
public class TypedNativeDispatchTests
{
    public enum VendorKind { Any = 0, Special = 2 }
    public interface IModel
    {
        string GetModelFilename(bool includePath = true);
        IBranch Branch { get; }
    }
    public interface IBranch { IInventory Nested { get; } }
    public interface IInventory { int GetNameList(ref int count, ref string[] names, VendorKind kind = VendorKind.Special); }
    private sealed class ExplicitModel : IModel
    {
        string IModel.GetModelFilename(bool includePath) => includePath ? @"C:\Synthetic\fixture.EDB" : "fixture.EDB";
        IBranch IModel.Branch => new ExplicitBranch();
    }
    private sealed class ExplicitBranch : IBranch { IInventory IBranch.Nested => new ExplicitInventory(); }
    private sealed class ExplicitInventory : IInventory
    {
        int IInventory.GetNameList(ref int count, ref string[] names, VendorKind kind)
        {
            count = kind == VendorKind.Special ? 2 : 1; names=kind == VendorKind.Special ? new[] {"A","B"} : new[] {"A"};return 0;
        }
    }

    [Fact]
    public void Explicit_interface_dispatch_uses_typed_nested_properties_optional_enum_and_byref_outputs()
    {
        using var transport=new WindowsEtabsComTransport();
        var model=new ExplicitModel();
        Assert.Null(model.GetType().GetMethod("GetModelFilename"));
        transport.AttachInProcessSapModel(model,typeof(IModel));
        Assert.Equal(@"C:\Synthetic\fixture.EDB",transport.Invoke("","GetModelFilename",Array.Empty<object?>()));
        Assert.Equal("fixture.EDB",transport.Invoke("","GetModelFilename",new object?[]{false}));
        Assert.True(transport.HasMethod("Branch.Nested","GetNameList"));
        Assert.False(transport.HasMethod("Branch.Nested","Unknown"));
        object?[] args={0,Array.Empty<string>()};
        Assert.Equal(0,transport.Invoke("Branch.Nested","GetNameList",args,new[]{0,1})); Assert.Equal(2,args[0]); Assert.Equal(new[]{"A","B"},args[1]);
        object?[] explicitArgs={0,Array.Empty<string>(),0};
        Assert.Equal(0,transport.Invoke("Branch.Nested","GetNameList",explicitArgs,new[]{0,1})); Assert.Equal(1,explicitArgs[0]);
        Assert.Throws<ArgumentException>(()=>transport.Invoke("Branch;wrong","GetNameList",args));
        transport.Detach(); Assert.False(transport.IsConnected);
    }
}
