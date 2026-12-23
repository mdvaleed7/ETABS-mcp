namespace EtabsMcp.Server;
public sealed partial class SafeToolHandlers
{
    public string GetModelContext(int sampleLimit=12,IReadOnlyList<string>? areaIds=null,string? expectedSnapshot=null)
    {
        try{return Ok(new SafeEngineeringContext(_safe).Read(sampleLimit,areaIds,expectedSnapshot),"Read-only SAFE22 context; engineering NOT_CHECKED.");}
        catch(Exception ex){return Err(ex.Message,"Verify intended saved SAFE22 model and explicit connection before further reads.");}
    }
}
