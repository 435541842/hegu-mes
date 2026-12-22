namespace Hegu.MES.Infrastructure;

// Callers lock the source lot or production batch before changing a pallet.
// Lock the destination bin before reading occupancy in a fresh statement.
sealed partial class Storage(Db db):IStorage
{
    public async Task Configure(BinRequest r,string actor)
    {
        var args=new {code=r.Bin.Trim(),warehouse=r.Warehouse.Trim(),r.Zone,area=r.Area.Trim(),
            rack=r.Rack.Trim(),r.Slots,r.Route,r.Cycle,r.Enabled,r.Revision,actor};
        if(r.Revision!=0)
        {
            await db.Get("select code from storage_bins where code=@code for update",args);
            if(await db.Exists("select 1 from wh_bins where code=@code and (held>0 or (replenishing and not @enabled))",args))
                throw new Rule("请先处理在途任务或停用补货规则",409);
        }
        if(await db.Exec(r.Revision==0?"""
            insert into storage_bins(code,warehouse,zone,area,rack,slots,route,cycle,enabled,revision,editor)
            values(@code,@warehouse,@zone,@area,@rack,@slots,@route,@cycle,@enabled,1,@actor)
            on conflict do nothing
            """:"""
            update storage_bins set slots=@slots,route=@route,cycle=@cycle,enabled=@enabled,revision=revision+1,editor=@actor
            where code=@code and revision=@revision and (warehouse,zone,area,rack)=(@warehouse,@zone,@area,@rack)
            and (select count(*) from storage_pallets where bin=@code and qty>0)<=case when @enabled then @slots else 0 end
            """,args)!=1)throw new Rule("库位码重复、版本已变更或现有托盘超出目标容量，停用须先清空",409);
    }

    public async Task CheckAvailable(string lot,string batch,decimal remaining)
    {
        var filter=lot!=""?"lot=@lot":"batch=@batch";
        if(remaining<0 || await db.Exists($"select 1 where @remaining<(select coalesce(sum(qty),0) from storage_pallets where {filter} and qty>0)",
            new {lot,batch,remaining}))
            throw new Rule("暂存区数量不足，请核对库存或先将托盘下架",409);
    }

    public async Task<Pallet> Lock(string code,string lot,string batch)
    {
        var row=await db.Get("""
            select bin,qty,revision from storage_pallets where code=@code
            and (lot=@lot or batch=@batch) and qty>0 for update
            """,new {code,lot,batch});
        return new Pallet(code,row.Str("bin"),row.Num("qty"),row.Int("revision"));
    }

    public async Task Save(string id,string action,string code,string lot,string batch,string origin,string destination,
        decimal before,decimal after,decimal? counted)
    {
        var args=new {id,code,lot,batch,origin,destination,before,after,counted,
            checkDone=action=="review" || counted==before};
        if(destination!="")
        {
            var bin=await db.Get("select zone,enabled from storage_bins where code=@destination for update",args);
            var usage=await db.Get("select available,material,replenishing from wh_bins where code=@destination",args);
            if(usage.Flag("replenishing") && usage.Str("material")!=await db.Scalar("select material from lots where code=@lot",args))
                throw new Rule("专用拣货位只允许对应物料");
            var zone=lot==""?"成品库":await db.Scalar("select zone from lots where code=@lot",args);
            Pallet.ValidateBin(zone,bin.Str("zone"),(int)usage.Num("available"),bin.Flag("enabled"));
        }
        if(await db.Exec(action=="wmsPut"?"""
            insert into storage_pallets(code,bin,lot,batch,qty)
            values(@code,@destination,nullif(@lot,''),nullif(@batch,''),@after) on conflict do nothing
            """:"""
            update storage_pallets set qty=@after,revision=revision+1,bin=coalesce(nullif(@destination,''),bin),
            checked=case when @checkDone then current_date else checked end
            where code=@code and bin=@origin and qty=@before
            """,args)!=1)throw new Rule("托盘码已使用或库存已变化",409);
        await db.Exec("""
            insert into storage_moves(operation,pallet,origin,destination,before_qty,after_qty,counted)
            values(@id,@code,nullif(@origin,''),nullif(@destination,''),@before,@after,@counted)
            """,args);
    }

    public async Task Review(StockCount pending,string decision,string actor,string operation)
    {
        var row=await db.One("""
            select m.pallet,m.origin,m.before_qty,m.counted,e.actor from storage_moves m
            join events e on e.id=m.operation where m.operation=@id
            """,new {id=pending.Id});
        if(row!=null)
        {
            if(row.Str("actor")==actor)throw new Rule("托盘差异须由另一人复核",403);
            if(decision=="通过")
            {
                var current=await Lock(row.Str("pallet"),pending.Lot,"");
                if(current.Bin!=row.Str("origin")||current.Quantity!=row.Num("before_qty"))
                    throw new Rule("托盘已变更，请驳回后重盘",409);
                await Save(operation,"review",current.Code,pending.Lot,"",current.Bin,"",current.Quantity,row.Num("counted"),null);
            }
        }
        if(decision=="通过")await CheckAvailable(pending.Lot,"",pending.Counted);
    }
}
