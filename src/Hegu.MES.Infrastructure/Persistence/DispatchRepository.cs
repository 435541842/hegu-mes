namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;
sealed class DispatchRepository(Db db) : IDispatchRepository
{
    public Task Enqueue(string operation, IDomainEvent message) =>
        db.Exec("insert into domain_outbox(operation,kind,payload) values(@operation,@kind,@payload::jsonb)",
            new { operation, kind = message.GetType().Name, payload = System.Text.Json.JsonSerializer.Serialize(message, message.GetType()) });
    public Task<bool> Quarantined(string batch) =>
        db.Exists("select 1 from recalls where batch=@batch and status<>'已排除'", new { batch });
    public Task<int> LockInputs(string batch) =>
        db.Exec("""
              select code from lots where code in
              (select lot from input_tree(@batch)) order by code for share
              """, new { batch });
    public async Task<LotBalance[]> InputBalances(string batch)
    {
        if(await db.Exists("select 1 from input_tree(@batch) where group_frozen(lot,true)",new{batch}))
            throw new Rule("投料的跨厂来源已冻结",409);
        var json = await db.Scalar("""
            select coalesce(json_agg(b order by b.lot),'[]')::text
            from input_tree(@batch) i
            cross join lateral lot_balance(i.lot) b
            """, new { batch });
        return System.Text.Json.JsonSerializer.Deserialize<LotBalance[]>(json, System.Text.Json.JsonSerializerOptions.Web)!;
    }
    public Task<int> StoreBatch(string batch) =>
        db.Exec("update batches set state='待放行' where code=@batch", new { batch });
    public Task<string> Printed(string batch) =>
        db.Scalar("select coalesce(sum(actual),0) from printjobs where batch=@batch", new { batch });
    public Task<int> Pack(string batch, int n) =>
        db.Exec("update batches set packed=packed+@n where code=@batch", new { batch, n });
    public Task<int> Label(int n, string batch) =>
        db.Exec("update batches set packed=greatest(packed,labeled+@n),labeled=labeled+@n where code=@batch", new { n, batch });
    public Task<string> PassedInspections(string batch) =>
        db.Scalar("select count(distinct kind) from inspections where batch=@batch and passed and (kind<>'巡检' or details ? 'grams')", new { batch });
    public Task<int> Release(string batch, int n) =>
        db.Exec("update batches set state='已放行',sample=@n,released=now() where code=@batch", new { batch, n });
    public Task<int> Ship(string id, string batch, int n, string customer, string slip) =>
        db.Exec("insert into shipments(id,batch,customer,qty,slip) values(@id,@batch,@customer,@n,@slip)", new { id, batch, n, customer, slip });
    public Task<int> IncreaseShipped(string batch, int n) =>
        db.Exec("update batches set shipped=shipped+@n where code=@batch", new { batch, n });
}
