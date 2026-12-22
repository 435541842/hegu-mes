namespace Hegu.MES.Infrastructure;

using System.Text.Json;

sealed partial class Finance
{
    // One writer per cost book. The fence row also rejects stale repeatable-read snapshots.
    Task Fence()=>BookLock(db);
    internal static async Task BookLock(Db db)
    {
        if(!await db.Exists("select 1 where pg_try_advisory_xact_lock(21220038)"))
            throw new Rule("正在处理其他成本单据，请稍后重试",409);
        await db.Exec("""
            insert into cost_fence values(true,1)
            on conflict(singleton) do update set generation=cost_fence.generation+1
            """);
    }

    public async Task Pool(DateOnly period,CostPoolRequest input,string actor,string reason)
    {
        await Fence();
        if(await db.Exec("""
            insert into cost_pools(period,revision,basis,labor,depreciation,water,power,operation,actor,note,gas,steam,energy)
            select @period,@revision+1,@basis,@labor,@depreciation,@water,@power,@operation,@actor,@reason,
              coalesce(p.gas,0),coalesce(p.steam,0),p.energy
            from (select 1) seed left join current_pools p on p.period=@period
            where (p.energy is null or ((not (p.energy->'fees' ? '水') or p.water=@water)
                   and (not (p.energy->'fees' ? '电') or p.power=@power)))
            and @revision=coalesce((select revision from current_pools where period=@period),0)
            and not exists(select 1 from cost_periods where period=@period and kind='结转')
            """,new {period,input.Revision,input.Basis,input.Labor,input.Depreciation,input.Water,input.Power,
                operation=input.Id.Trim(),actor,reason})!=1)
            throw new Rule("费用版本已更新、已关联能源或已结转，请刷新",409);
    }

    public async Task Journal(string id,DateOnly period,int revision,string reviewed,string run,string voucher,bool reopen,string actor,string reason)
    {
        await Fence();
        var args=new {period,reviewed,run};
        var current=await db.One("select * from cost_periods where period=@period",args);
        if((current?.Int("revision")??0)!=revision || (current?.Str("kind")=="结转")!=reopen)
            throw new Rule("月结状态已变更，请刷新后核对",409);
        if(await db.Exists("select 1 from cost_periods where period>@period and kind='结转'",args))
            throw new Rule("存在更晚的已结期间，请按月份倒序反结",409);
        CostLine[] lines;
        string? reversal=null;
        if(reopen)
        {
            if(current==null || current.Str("run")!=reviewed)throw new Rule("反结版本不符",409);
            reversal=current.Str("voucher");
            lines=CostPeriod.Reverse(current["lines"]!.Deserialize<CostLine[]>(JsonSerializerOptions.Web)!);
        }
        else
        {
            await VerifyEnergy(period);
            if(reviewed!=await db.Scalar("select code from cost_runs order by created desc,code limit 1"))
                throw new Rule("请先执行核算并复核最新版本",409);
            await Calculate(run,actor,"月结复算 · "+period.ToString("yyyy-MM"));
            if(await db.Exists("""
                with old as (select batch,wo,product,qty,closed,actual,standard,detail from cost_results
                              where run=@reviewed and cost_month(closed)=@period),
                     fresh as (select batch,wo,product,qty,closed,actual,standard,detail from cost_results
                              where run=@run and cost_month(closed)=@period)
                (table old except table fresh) union all (table fresh except table old)
                """,args))throw new Rule("批次或费用已变化，请重新执行核算并复核",409);
            var total=await db.Get(PeriodQuery.Summary,args);
            if(total.Num("batches")==0 || total.Num("missing")!=0 || total.Num("invalid")!=0)
                throw new Rule("本月无已结批次、实际成本不完整或有零产出批次，请先核对");
            lines=CostPeriod.Transfer(total.Num("finished"),total.Num("intermediate"),total.Num("materials"),
                total.Num("labor"),total.Num("overhead"),total.Num("depreciation"),total.Num("water"),total.Num("power"),total.Num("gas"),total.Num("steam"));
        }
        await db.Exec("""
            insert into cost_journal(period,revision,kind,voucher,reversal_of,run,operation,amount,lines,actor,note)
            values(@period,@revision+1,@kind,@voucher,@reversal,@run,@id,@amount,@lines::jsonb,@actor,@reason)
            """,new {period,revision,kind=reopen?"反结":"结转",voucher,reversal,run,id,
                amount=lines.Sum(x=>x.Debit),lines=JsonSerializer.Serialize(lines,JsonSerializerOptions.Web),actor,reason});
    }
}
