namespace Hegu.MES.Infrastructure;

using Npgsql;

sealed partial class Finance(Db db,NpgsqlConnection connection) : IFinance
{
    public Task<string?> Post(string id,string po,long statement,long revision,string kind,decimal amount,string reference,
        DateOnly booked,DateOnly? due,string actor,string note) =>
        PostChecked(id,po,statement,revision,kind,amount,reference,booked,due,actor,note,false);

    internal async Task<string?> PostChecked(string id,string po,long statement,long revision,string kind,decimal amount,string reference,
        DateOnly booked,DateOnly? due,string actor,string note,bool reviewed)
    {
        // Serialize against receipt / reconciliation and existing lot returns, including replacements.
        await db.Get("select code from purchase_orders where code=@po for update",new {po});
        await db.Exec("""
            select l.code from lots l join incoming_lots i on i.lot=l.code
            where i.po=@po order by l.code for share of l
            """,new {po});
        var row=await db.Get("select * from ap_balances where code=@po",new {po});
        if(row.Num("statement")!=statement || statement<=0 || row.Num("revision")!=revision)
            throw new Rule("对账单或凭证已变化，请刷新",409);
        var ledger=new AccountsPayable(row.Flag("matched"),row.Flag("current_bill"),row.Num("posted"),row.Num("paid"),row.Num("invoiced"));
        ledger.Validate(kind,amount);
        if(kind is "付款" or "退款" && !reviewed)
        {
            if(await db.Exists("select 1 from wf_cases where reference=@po and kind in ('付款','退款') and status='待审批'",new{po}))
                throw new Rule("该应付单已有待审批的付款或退款，请先处理原申请",409);
            if(await db.Exists("select 1 from ap_entries where kind=@kind and lower(reference)=lower(@reference)",new{kind,reference}))
                throw new Rule("凭证号已登记",409);
            var ticket=await Workflow.Start(db,kind,actor,po+" · "+reference,amount,po,new{statement,revision,reference,booked,note});
            if(ticket!=null)return ticket;
        }
        if(kind=="确认")
        {
            reference=row.Str("reference");
            amount=row.Num("payable");
        }
        if(await db.Exec("""
            insert into ap_entries(po,operation,check_id,kind,amount,reference,booked,due,actor,note)
            values(@po,@id,@statement,@kind,@amount,@reference,@booked,@due,@actor,@note) on conflict do nothing
            """,new {po,id,statement,kind,amount,reference,booked,due,actor,note})!=1)
            throw new Rule("已登记相同单据或凭证号",409);
        return null;
    }

    public async Task SetCost(string kind,string target,int revision,decimal price,decimal labor,decimal overhead,string actor,string note)
    {
        await Fence();
        if(kind=="加工费" && await db.Exists("select 1 from locked_costs where batch=@target",new {target}))
            throw new Rule("批次已结转，请先反结对应期间",409);
        await db.Exec("select pg_advisory_xact_lock(hashtextextended(@target,222021))",new {target});
        var check=kind switch
        {
            "标准价"=>"select 1 from materials where code=@target",
            "加工费"=>"select 1 from batches where code=@target and closed is not null",
            _=>"""
            select 1 from lots l left join incoming_lots i on i.lot=l.code
            left join purchase_orders p on p.code=i.po
            where l.code=@target and p.price is null and not exists(select 1 from wip_lots where lot=l.code)
            """
        };
        if(!await db.Exists(check,new {target}))throw new Rule("仅可维护已结批费用、物料标准价或无采购单价的外购批号");
        if(await db.Exec("""
            insert into cost_inputs(kind,target,revision,price,labor,overhead,actor,note)
            select @kind,@target,@revision+1,@price,@labor,@overhead,@actor,@note
            where @revision=(select coalesce(max(revision),0) from cost_inputs where kind=@kind and target=@target)
            """,new {kind,target,revision,price,labor,overhead,actor,note})!=1)
            throw new Rule("成本资料已更新，请刷新",409);
    }
}
