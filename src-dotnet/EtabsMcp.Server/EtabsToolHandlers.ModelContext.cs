namespace EtabsMcp.Server;
public sealed partial class EtabsToolHandlers
{
    public string GetModelContext(int sampleLimit=12,IReadOnlyList<string>? frameIds=null,string? expectedSnapshot=null)
    {
        try{return Ok(new EngineeringModelContext(_etabs).Read(sampleLimit,frameIds,expectedSnapshot),"Read-only context; engineering status NOT_CHECKED.");}
        catch(Exception ex){return Err(ex.Message,"Confirm explicit connection and exact model; do not assume unavailable fields are zero.");}
    }
}
