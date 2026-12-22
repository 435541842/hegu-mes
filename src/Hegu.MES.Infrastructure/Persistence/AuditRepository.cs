namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;
sealed class AuditRepository(Db db) : IAuditRepository
{
    public Task<int> LockOperation(string id) =>
        db.Exec("select pg_advisory_xact_lock(hashtextextended(@id, 0))", new { id });
    public Task<JsonObject?> FindReceipt(string id) =>
        db.One("select actor,action,payload->>'hash' as hash,result from events where id=@id", new { id });
    public Task<bool> Reversed(string id) =>
        db.Exists("select 1 from events where action='undoFeed' and original_id=@id", new { id });
    public Task<int> Append(string id, string action, string actor, string fullName, string device, string sourceDevice, string wo, string batch, string lot, decimal qty, string note, string hash, string? original, string? receipt = null) =>
        db.Exec("""
              insert into events(id,action,actor,full_name,device,source_device,wo,batch,lot,qty,note,payload,original_id,result)
              values(@id,@action,@actor,@fullName,@device,@sourceDevice,nullif(@wo,''),nullif(@batch,''),nullif(@lot,''),@qty,@note,jsonb_build_object('hash',@hash::text),@original,coalesce(@receipt::jsonb,'{}'::jsonb))
              """, new { id, action, actor, fullName, device, sourceDevice, wo, batch, lot, qty, note, hash, original, receipt });
    public Task<int> UpdateDescription(string note, string id) =>
        db.Exec("update events set note=@note where id=@id", new { note, id });
    public Task<int> SaveReceipt(string id, string result) =>
        db.Exec("update events set result=@result::jsonb where id=@id", new { id, result });
}
