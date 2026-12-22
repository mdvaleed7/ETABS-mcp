using System.Reflection;
using EtabsMcp.Server;
using Xunit;

namespace EtabsMcp.Tests;

public sealed class SafeTypedDispatchTests
{
    public enum MaterialFilter { All = 0, Concrete = 2 }

    public interface IMaterialApi
    {
        int GetNameList(ref int count, ref string[] names, MaterialFilter filter = MaterialFilter.All);
        int Choose(int required, int option = 1);
        int Choose(int required, bool option = true);
    }

    public sealed class MaterialApi : IMaterialApi
    {
        public int GetNameList(ref int count, ref string[] names, MaterialFilter filter)
        {
            count = 1;
            names = new[] { filter.ToString() };
            return 7;
        }

        public int Choose(int required, int option) => 0;
        public int Choose(int required, bool option) => 0;
    }

    [Theory]
    [InlineData(false, "All")]
    [InlineData(true, "Concrete")]
    public void TypedDispatchUsesOptionalDefaultsAndPreservesRefResults(bool explicitFilter, string expected)
    {
        object?[] args = explicitFilter ? new object?[] { 0, Array.Empty<string>(), 2 } : new object?[] { 0, Array.Empty<string>() };
        var invoke = typeof(ComEtabsAdapter).GetMethod("InvokeTyped", BindingFlags.NonPublic | BindingFlags.Static)!;
        Assert.Equal(7, invoke.Invoke(null, new object[] { typeof(IMaterialApi), new MaterialApi(), "GetNameList", args }));
        Assert.Equal(1, args[0]);
        Assert.Equal(new[] { expected }, Assert.IsType<string[]>(args[1]));
    }

    [Fact]
    public void TypedDispatchRejectsAmbiguousOptionalOverloads()
    {
        var invoke = typeof(ComEtabsAdapter).GetMethod("InvokeTyped", BindingFlags.NonPublic | BindingFlags.Static)!;
        var error = Assert.Throws<TargetInvocationException>(() =>
            invoke.Invoke(null, new object[] { typeof(IMaterialApi), new MaterialApi(), "Choose", new object?[] { 1 } }));
        Assert.IsType<AmbiguousMatchException>(error.InnerException);
    }
}