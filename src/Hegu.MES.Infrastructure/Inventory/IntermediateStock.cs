namespace Hegu.MES.Infrastructure;

sealed class IntermediateStock(Db db) : IIntermediateStock
{
    public async Task<(string Unit, decimal Kg, bool Circular)> Output(string material, string[] bom)
    {
        // Two simultaneous formula changes cannot introduce a cycle together.
        await db.Exec("select pg_advisory_xact_lock(44477900702)");
        var row = await db.One("""
            with recursive dependencies(code) as (
              select unnest(@bom::text[])
              union
              select unnest(p.bom) from dependencies d join products p on p.rules->>'wipMaterial'=d.code
            )
            select unit,kg,exists(select 1 from dependencies where code=@material) circular
            from materials where code=@material and kind='半成品' for share
            """, new { material, bom }) ?? throw new Rule("产出物料必须是已建档半成品");
        return (row.Str("unit"), row.Num("kg"), row.Flag("circular"));
    }

    public async Task Stage(string operation, string batch, string lot, string material, decimal units, string zone)
    {
        if (await db.Exec("""
            insert into lots(code,material,supplier,made,expires,received,qty,zone,received_at,frozen)
            select @lot,m.code,'自制 · '||b.code,b.started::date,b.started::date+m.days,@units,@units,@zone,now(),true
            from batches b join materials m on m.code=@material and m.kind='半成品'
            where b.code=@batch and b.started::date+m.days>=current_date
            """, new { lot, material, batch, units, zone }) != 1)
            throw new Rule("半成品已超过从开工日起算的暂存期限，请隔离核查");
        await db.Exec("insert into wip_lots(batch,lot,operation) values(@batch,@lot,@operation)", new { batch, lot, operation });
        await db.Exec("insert into wip_ancestors(lot,ancestor) select @lot,i.lot from input_tree(@batch) i", new { lot, batch });
    }

    public async Task<(string Lot, int Checks)> LockStaged(string batch)
    {
        var row = await db.Get("""
            select w.lot,(select count(distinct kind) from inspections where batch=@batch
                and kind in ('清场','巡检','终检') and passed and (kind<>'巡检' or details ? 'grams')) as checks
            from wip_lots w join lots l on l.code=w.lot where w.batch=@batch for update of l
            """, new { batch });
        return (row.Str("lot"), (int)row.Num("checks"));
    }

    public Task<bool> Internal(string lot) =>
        db.Exists("select 1 from wip_lots where lot=@lot", new { lot });
    public Task<bool> Pending(string lot) =>
        db.Exists("select 1 from wip_lots w join batches b on b.code=w.batch where lot=@lot and b.state<>'已放行'", new { lot });
}
