namespace Hegu.MES.Infrastructure;

sealed partial class Storage
{
    public async Task SetRule(string operation,ReplenishRequest rule)
    {
        var args=new {operation,bin=rule.Bin.Trim(),material=rule.Material.Trim(),rule.Revision,rule.Minimum,rule.Target,rule.Enabled};
        var b=await db.Get("select zone,enabled from storage_bins where code=@bin for update",args);
        if(!b.Flag("enabled") || b.Str("zone")=="成品库")throw new Rule("请选择启用的物料库位");
        var kind=await db.Scalar("select kind from materials where code=@material",args);
        if(kind=="")throw new Rule("物料编码不存在");
        WarehousePolicy.Zone(b.Str("zone"),kind);
        if(await db.Exists("""
            select 1 from wh_bins where code=@bin and (rule_revision<>@revision or held>0)
            union all select 1 from storage_pallets p join lots l on l.code=p.lot
            where @enabled and p.bin=@bin and p.qty>0 and l.material<>@material
            """,args))throw new Rule("规则已变化、存在在途托盘或混放其他物料",409);
        await db.Exec("""
            insert into wh_rules(bin,revision,material,minimum,target,enabled,operation)
            values(@bin,@revision+1,@material,@minimum,@target,@enabled,@operation)
            """,args);
    }

    // The source inventory and pallet are already locked by the application.
    public async Task Dispatch(string id,string channel,Pallet pallet,string destination,decimal qty)
    {
        var args=new {id,channel,pallet=pallet.Code,pallet.Revision,origin=pallet.Bin,destination,qty};
        if(await db.Exists("select 1 from wh_status where pallet=@pallet and active",args))
            throw new Rule("托盘已有未结任务",409);
        var warehouse=await db.Scalar("select warehouse from storage_bins where code=@origin",args);
        if(!StorageGateway.Configured(warehouse,channel))throw new Rule("该仓库未配置对应网关，请使用人工作业");
        if(channel=="AGV")
        {
            await db.Get("select code from storage_bins where code=@destination for update",args);
            if(!await db.Exists("""
                select 1 from wh_bins b join storage_bins a on a.code=@origin
                join storage_pallets p on p.code=@pallet left join lots l on p.lot=l.code
                where b.code=@destination and b.enabled and b.available>0 and a.warehouse=b.warehouse and a.zone=b.zone
                  and (b.replenishing is not true or b.material=l.material)
                """,args))throw new Rule("AGV 目标须在同仓同仓区、有空位且适配物料",409);
        }
        await db.Exec("""
            insert into wh_tasks(task,kind,pallet,revision,origin,destination,qty)
            values(@id,@channel,@pallet,@revision,@origin,nullif(@destination,''),@qty)
            """,args);
    }

    public async Task Complete(string operation,string action,string pallet,string task,string destination,decimal qty)
    {
        var args=new {operation,pallet,task};
        if(task=="")
        {
            if(await db.Exists("select 1 from wh_status where pallet=@pallet and active",args))
                throw new Rule("托盘已锁定，请从仓储任务中确认",409);
            return;
        }
        await db.Get("select task from wh_tasks where task=@task and pallet=@pallet for update",args);
        var row=await db.Get("select kind,status,destination,qty from wh_status where task=@task and active",args);
        StorageAutomation.Match(row.Str("kind"),action,row.Str("status"),row.Str("destination"),destination,row.Num("qty"),qty);
        // Release this task's own reserved slot in the same transaction as the scanned movement.
        await db.Exec("insert into wh_steps(task,stage,operation,detail) values(@task,'结案',@operation,'已确认')",args);
    }

    public async Task Cancel(string operation,string task)
    {
        var args=new {operation,task};
        await db.Get("select task from wh_tasks where task=@task for update",args);
        if(await db.Exec("""
            insert into wh_steps(task,stage,operation,detail)
            select task,'结案',@operation,'已撤销' from wh_status where task=@task and active
            """,args)!=1)throw new Rule("任务已结案",409);
    }
}
