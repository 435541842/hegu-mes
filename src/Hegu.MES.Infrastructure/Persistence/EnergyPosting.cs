namespace Hegu.MES.Infrastructure;

sealed partial class Finance
{
    async Task<EnergyQuery.Preview> Reviewed(DateOnly period,string fingerprint)
    {
        await db.Exec("select 1 from energy_generation order by meter for update");
        var preview=await EnergyQuery.Calculate(connection,period,true,CancellationToken.None);
        if(!preview.Ready || preview.Fingerprint!=fingerprint)
            throw new Rule("能源数据已变化或不完整，请先复核能源费用",409);
        return preview;
    }

    async Task VerifyEnergy(DateOnly period)
    {
        var fingerprint=await db.Scalar("select energy->>'fingerprint' from current_pools where period=@period",new{period});
        if(fingerprint!="")await Reviewed(period,fingerprint);
        else if(await db.Exists("""
            select 1 from meter_current where billing and starts<=@period and (ends is null or ends>=@period)
            """,new{period}))throw new Rule("本月启用了计费表，请先在能源管理确认关联成本",409);
    }

    public async Task LinkEnergy(DateOnly period,EnergyPostRequest input,string actor)
    {
        await Fence();
        var preview=await Reviewed(period,input.Fingerprint);
        decimal? Fee(string kind)=>preview.Fees.TryGetValue(kind,out var amount)?amount:null;
        if(await db.Exec("""
            insert into cost_pools(period,revision,basis,labor,depreciation,water,power,gas,steam,energy,operation,actor,note)
            select @period,@revision+1,coalesce(p.basis,'产量'),coalesce(p.labor,0),coalesce(p.depreciation,0),
              coalesce(@water,case when p.energy->'fees' ? '水' then 0 else p.water end,0),
              coalesce(@power,case when p.energy->'fees' ? '电' then 0 else p.power end,0),coalesce(@gas,0),coalesce(@steam,0),
              @snapshot::jsonb,@id,@actor,@note
            from (select 1) seed left join current_pools p on p.period=@period
            where coalesce(p.revision,0)=@revision and (p.energy->>'fingerprint') is distinct from @fingerprint
              and not exists(select 1 from cost_periods where period=@period and kind='结转')
            """,new{period,input.Revision,water=Fee("水"),power=Fee("电"),gas=Fee("燃气"),steam=Fee("蒸汽"),
                snapshot=preview.Snapshot,id=input.Id.Trim(),actor,input.Note,input.Fingerprint})!=1)
            throw new Rule("能源费用已确认、已结转或分摊版本已变化",409);
    }
}
