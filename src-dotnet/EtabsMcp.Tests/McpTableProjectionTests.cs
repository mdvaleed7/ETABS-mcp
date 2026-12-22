using System.Globalization;
using System.Text;
using System.Text.Json;
using EtabsMcp.Server;
using Xunit;
using Xunit.Abstractions;

namespace EtabsMcp.Tests;

public sealed class McpTableProjectionTests(ITestOutputHelper log)
{
    private static JsonElement Parse(string x) => JsonSerializer.Deserialize<JsonElement>(x);

    [Theory]
    [InlineData("etabs")]
    [InlineData("safe")]
    public void CompactFitsAndExactlyReconstructsRequestedRows(string name)
    {
        var (call, adapter, values) = Fixture(name);
        var legacy = call(Call(name));
        var summary = call(Call(name, new { mode = "summary" }));
        var original = Body(legacy).GetProperty("data");
        Assert.Equal(1000, original.GetProperty("rows").GetArrayLength());
        var header = Body(summary).GetProperty("data");
        Assert.True(header.GetProperty("truncated").GetBoolean());
        Assert.Equal(1000, header.GetProperty("total_rows").GetInt32());
        Assert.Equal(0, header.GetProperty("rows").GetArrayLength());
        Assert.Equal("kPa", header.GetProperty("field_units")[3].GetString());
        Assert.Equal("kN_m_C", header.GetProperty("present_units").GetString());
        var keys = new[] { "Element", "Pressure", "LoadCase" };
        var one = call(Call(name,new { fields = keys, limit = 50 }));
        int row = 0, nCalls = 0, nBytes = 0;
        int? next = 0;
        while (next is int position)
        {
            nCalls++;
            string response = call(Call(name, new { fields = keys, offset = position, limit = 250, snapshot = header.GetProperty("snapshot").GetString() }));
            nBytes += Encoding.UTF8.GetByteCount(response);
            var data = Body(response).GetProperty("data");
            Assert.Equal(3,data.GetProperty("omitted_field_count").GetInt32());
            foreach (var item in data.GetProperty("rows").EnumerateArray())
            {
                Assert.Equal(keys.Select(k => original.GetProperty("rows")[row].GetProperty(k).GetString()), item.EnumerateArray().Select(x => x.GetString()));
                row++;
            }
            var v = data.GetProperty("next_offset");
            next = v.ValueKind == JsonValueKind.Null ? null : v.GetInt32();
        }
        Assert.Equal(1000, row);
        Assert.Equal(4,nCalls);
        Assert.Equal(7,adapter.ComCalls.Count(x => x.Method == "GetTableForDisplayArray"));
        int b = Encoding.UTF8.GetByteCount(legacy), sm = Encoding.UTF8.GetByteCount(summary), o = Encoding.UTF8.GetByteCount(one);
        Assert.True(sm < b / 20 && o < b / 5 && nBytes < b * .65);
        log.WriteLine($"{name}: wire bytes/approx tokens @4 B per token (not measured tokenizer): legacy {b}/{b/4}; summary {sm}/{sm/4}; 50 projected rows {o}/{o/4}; all projected rows {nBytes}/{nBytes/4} in {nCalls} live-read-equivalent calls.");
        values[3] = "changed since previous page";
        var changed = call(Call(name, new { fields = keys, offset = 50, limit = 50, snapshot = header.GetProperty("snapshot").GetString() }));
        Assert.True(Parse(changed).GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Contains("Restart", Body(changed).GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("etabs")]
    [InlineData("safe")]
    public void MalformedUnknownFieldsAndDisconnectedFailClosed(string name)
    {
        var (call, adapter, _) = Fixture(name);
        Assert.Equal("error", Body(call(Call(name, new { fields = new[] { "unknown" } }))).GetProperty("status").GetString());
        Assert.Equal("error", Body(call(Call(name, new { offset = 2 }))).GetProperty("status").GetString());
        Assert.Equal("error", Body(call(Call(name, new { limit = 0 }))).GetProperty("status").GetString());
        Assert.Equal("error", Body(call(Call(name, new { mode = "summary", limit = 1 }))).GetProperty("status").GetString());
        adapter.ComHandlers["DatabaseTables.GetTableForDisplayArray"] = a => { a[4] = new[] {"Id","Pressure"}; a[5] = 2; a[6] = new[] { "A","0","B" }; return 0; };
        Assert.Contains("malformed", Body(call(Call(name, new { mode = "summary" }))).GetProperty("error").GetString());
        adapter.IsConnected = false;
        Assert.Equal("error", Body(call(Call(name, new { mode = "summary" }))).GetProperty("status").GetString());
    }

    static JsonElement Body(string wire) => Parse(Parse(wire).GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!);
    static string Call(string name, object? options = null) => JsonSerializer.Serialize(new {jsonrpc="2.0", method="tools/call", id=1,
        @params=new {name=name+"_get_table_data", arguments=options is null ? (object)new { table_key="Synthetic" } : new { table_key="Synthetic", table_response=options } } });

    private static (Func<string,string> call, FakeEtabsAdapter adapter, string[] values) Fixture(string name)
    {
        var adapter = new FakeEtabsAdapter();
        string[] fields = ["Element","XCoordinate","YCoordinate","Pressure","LoadCase","StepType"];
        var values = Enumerable.Range(0,1000).SelectMany(i => new[]
        {
            $"A{i:00000}", (i * .125).ToString("F3",CultureInfo.InvariantCulture), (i % 15 * .125).ToString("F3",CultureInfo.InvariantCulture),
            (-i * .052).ToString("F3",CultureInfo.InvariantCulture), "QA_SLS_CASE", "Step By Step"
        }).ToArray();
        adapter.ComHandlers["DatabaseTables.GetTableForDisplayArray"] = a => { a[3]=1; a[4]=fields; a[5]=1000; a[6]=values; return 0; };
        adapter.ComHandlers["DatabaseTables.GetAllFieldsInTable"] = a => { a[1]=1; a[2] = fields.Length; a[3]=fields; a[6]=new[]{"","m","m","kPa","",""}; return 0; };
        var e=new McpStdioServer(new EtabsToolHandlers(adapter));var s=new SafeMcpStdioServer(new SafeToolHandlers(adapter));
        return (json => (name == "safe" ? s.HandleMessage(json) : e.HandleMessage(json))!, adapter, values);
    }
}