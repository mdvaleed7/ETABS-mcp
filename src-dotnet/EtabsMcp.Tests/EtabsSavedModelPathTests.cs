using EtabsMcp.Server;
using Xunit;

namespace EtabsMcp.Tests;

public sealed class EtabsSavedModelPathTests
{
    [Fact]
    public void RequiresAllVendorFieldsAndExistingMatchingSavedFile()
    {
        var temp = Directory.CreateTempSubdirectory("etabs-saved-path-");
        try
        {
            const string name = "Fixture.mcp-copy.EDB";
            string working = Path.Combine(temp.FullName, "Fixture.mcp-copy.$et");
            string saved = Path.Combine(temp.FullName, name);
            Assert.Equal(working, EtabsSavedModelPath.Corroborate(working, name, temp.FullName));
            File.WriteAllText(saved, "fixture");
            Assert.Equal(saved, EtabsSavedModelPath.Corroborate(working, name, temp.FullName));
            Assert.Equal(working, EtabsSavedModelPath.Corroborate(working, "Other.mcp-copy.EDB", temp.FullName));
            Assert.Equal(working, EtabsSavedModelPath.Corroborate(working, saved, temp.FullName));
            Assert.Equal(working, EtabsSavedModelPath.Corroborate(working, name, Path.GetTempPath()));
            Assert.Equal(saved, EtabsSavedModelPath.Corroborate(saved, name, temp.FullName));
            Assert.NotNull(McpSafetyPolicy.FromArguments(new[] { "--write-model-copy", saved }, false)
                .AuthorizeWrite(() => new EtabsStatus(true, working, false)));
        }
        finally { temp.Delete(recursive: true); }
    }
}
