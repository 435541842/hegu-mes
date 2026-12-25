namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;
sealed partial class StockRepository(Db db) : IStockRepository
{
    public async Task<MaterialLot> LockLot(string lot, bool shared)
    {
        var row = await db.One("""
            select material,qty,frozen,expires<current_date as expired,
                exists(select 1 from wip_lots w where w.lot=@lot) as internal
            from lots where code=@lot
            """ + (shared ? " for share" : " for update"), new { lot });
        if (row == null) throw new Rule("无法识别此批号");
        if(await db.Exists("select 1 where group_frozen(@lot,true)",new{lot}))
            throw new Rule("跨厂来源已冻结，禁止使用",409);
        if (row.Flag("internal"))
        {
            if (await db.Exists("select 1 from wip_lots where lot=@lot and missing_net_input(batch)", new { lot }))
                throw new Rule("半成品来源批次必需物料净耗不足，禁止使用");
            var blocked = await db.Exists("""
                with locked as materialized (
                    select l.frozen from wip_ancestors a join lots l on l.code=a.ancestor
                    where a.lot=@lot order by l.code for share of l)
                select 1 from locked where frozen
                """, new { lot });
            if (blocked) throw new Rule("半成品的上游物料已冻结，禁止使用");
        }
        return new MaterialLot(row.Str("material"), row.Flag("expired"), row.Flag("frozen"), row.Num("qty"));
    }
    public Task<int> Receive(string lot, string mat, string supplier, DateOnly made, decimal qty, string zone) =>
        db.Exec("""
                  insert into lots(code,material,supplier,made,expires,received,qty,zone,received_at)
                  select @lot,@mat,@supplier,@made,@made+days,@qty,@qty,@zone,now() from materials where code=@mat and @made<=current_date
                  """, new { lot, mat, supplier, made, qty, zone });
    public async Task<int> SetFrozen(string lot, bool value)
    {
        if(!value)
        {
            await db.Exec("select 1 from lots where code=@lot for update",new{lot});
            if(await db.Exists("""
                select 1 where group_frozen(@lot,true) or exists(
                    select 1 from q_tasks where stage='IQC' and target=@lot and status<>'合格')
                """,new{lot})) throw new Rule("来源冻结或 IQC 未合格，暂不可解冻",409);
        }
        return await db.Exec("update lots set frozen=@value where code=@lot", new { lot, value });
    }
    Task<int> BlockGrants(string lot) =>
        db.Exec("update grants set blocked=true where active and allocation in (select id from allocations where lot=@lot or lot in (select lot from wip_ancestors where ancestor=@lot))", new { lot });
    public async Task<long?> Stop(string lot, string actor, string note, string operation, bool emergency, int minutes)
    {
        await BlockGrants(lot);
        return await FreezeDesk.Issue(db,lot,actor,note,operation,emergency,minutes);
    }

    public Task ReviewStop(string lot, string actor, string note, string operation, long ticket, int revision) =>
        FreezeDesk.Release(db,lot,actor,note,operation,ticket,revision);

    public Task<decimal> UsedAmount(string batch, string lot, string target) =>
        db.Quantity("""
                    select coalesce(sum(case when action='remainder' then -qty else qty end),0)
                    from events where batch=@batch and lot=@lot and action in ('feed','sync','correct','reconcile','remainder','undoFeed')
                    and (source_device=@target or (source_device is null and
                      ((action in ('feed','sync') and device=@target) or action='remainder')))
                    """, new { batch, lot, target });
    public Task<bool> WasIssued(string batch, string target, string lot) =>
        db.Exists("select 1 from allocations where device=@target and lot=@lot and batch=@batch", new { batch, target, lot });
    public Task<int> ReturnToWarehouse(string lot, decimal qty) =>
        db.Exec("update lots set qty=qty+@qty where code=@lot", new { lot, qty });
    public Task<bool> IsAssignedElsewhere(string batch, string lot, string target) =>
        db.Exists("select 1 from allocations where batch=@batch and lot=@lot and device<>@target and qty>0", new { batch, lot, target });
    public Task<int> DeductWarehouse(string lot, decimal qty) =>
        db.Exec("update lots set qty=qty-@qty where code=@lot", new { lot, qty });
    public Task<int> Issue(string id, string batch, string lot, string target, decimal qty) =>
        db.Exec("""
                  insert into allocations(id,batch,lot,device,qty) values(@id,@batch,@lot,@target,@qty)
                  on conflict(batch,lot,device) do update set qty=allocations.qty+excluded.qty
                  """, new { id, batch, lot, target, qty });
    public async Task<StockAllocation> LockAllocation(string batch, string lot, string target)
    {
        var row = await db.One("select id,qty,reserved from allocations where batch=@batch and lot=@lot and device=@target for update", new { batch, lot, target });
        if (row == null) throw new Rule("该设备未领用此批物料");
        return new StockAllocation(row.Str("id"), row.Num("qty"), row.Num("reserved"));
    }
    public Task<bool> Blocked(string aid) =>
        db.Exists("select 1 from grants where allocation=@aid and active and blocked", new { aid });
    public Task<bool> ActiveGrant(string aid) =>
        db.Exists("select 1 from grants where allocation=@aid and active", new { aid });
    public Task<string> OpenGrant(string id, string aid, int n, string lot, string actor, string batch, string terminal) =>
        db.Scalar("""
                      insert into grants(id,allocation,qty,owner_login,terminal,expires) select @id,@aid,@n,@actor,@terminal,
                        least(nullif(current_setting('mes.access_until',true),'')::timestamptz,now()+offline_minutes*interval '1 min',(l.expires+1)::timestamptz,(select due from batches where code=@batch and rules->>'strict'='true'))
                        from settings cross join lots l where l.code=@lot returning expires::text
                      """, new { id, aid, n, lot, actor, batch, terminal });
    public async Task Save(StockAllocation allocation)
    {
        if (await db.Exec("update allocations set reserved=@reserved,qty=@qty where id=@id", new { id = allocation.Id, qty = allocation.Quantity, reserved = allocation.Reserved }) != 1)
            throw new Rule("领用记录不存在", 409);
    }
    public Task<JsonObject> LockGrant(string grant, string batch, string device, bool supervisor) =>
        db.Get("""
                    select g.*,a.lot,a.device as source_device,c.grant_id is not null cutoff,c.filled_at
                    from grants g join allocations a on a.id=g.allocation
                    left join grant_cutoffs c on c.grant_id=g.id
                    where g.id=@grant and g.active and a.batch=@batch and (a.device=@device or @supervisor) for update of g,a
                    """, new { grant, batch, device, supervisor });
    public Task<int> Reconcile(string aid, decimal qty, decimal balance) =>
        db.Exec("update allocations set reserved=reserved-@balance,qty=qty-@qty where id=@aid", new { aid, qty, balance });
    public Task<int> CloseGrant(string grant) =>
        db.Exec("update grants set active=false where id=@grant", new { grant });
    public Task<int> Hold(string grant) =>
        db.Exec("update grants set blocked=true where id=@grant", new { grant });
    public Task<int> UseGrant(string grant) =>
        db.Exec("update grants set qty=qty-1 where id=@grant", new { grant });
    public Task<int> ConsumeReserved(string aid) =>
        db.Exec("update allocations set reserved=reserved-1,qty=qty-1 where id=@aid", new { aid });
    public Task<int> ReturnReserved(string aid, decimal qty) =>
        db.Exec("update allocations set reserved=reserved-@qty where id=@aid", new { aid, qty });
    public Task<JsonObject> LockReportGrant(string grant, string batch, string device, string actor, string terminal) =>
        db.Get("""
                      select g.* from grants g join allocations a on a.id=g.allocation
                      where g.id=@grant and g.active and not g.blocked and a.batch=@batch and a.device=@device
                      and g.owner_login=@actor and g.terminal=@terminal for update
                      """, new { grant, batch, device, actor, terminal });
    public Task<bool> OutstandingGrant(string batch) =>
        db.Exists("select 1 from grants g join allocations a on g.allocation=a.id where g.active and a.batch=@batch", new { batch });
    public Task<bool> RemainingStock(string batch) =>
        db.Exists("select 1 from allocations where batch=@batch and qty>0", new { batch });
}
