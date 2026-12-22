namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;

sealed partial class FreezeDesk(NpgsqlDataSource source, bool demo)
{
    // The caller holds the source lot exclusively. Feeding, reserving and moving
    // allocations also lock the ancestor, so this snapshot cannot miss a new use.
    internal static async Task<long?> Issue(Db db,string lot,string actor,string note,string operation,bool emergency,int minutes)
    {
        if (await db.Exists("select 1 from stop_orders where lot=@lot and released is null",new {lot}))
            throw new Rule("该物料已有现场冻结单，请查看签收进度",409);
        var id=await db.Scalar("""
            with affected as materialized (
                select a.*,o.line,b.config from allocations a join batches b on b.code=a.batch
                join orders o on o.code=b.wo
                where (a.lot=@lot or a.lot in (select lot from wip_ancestors where ancestor=@lot))
                  and (b.state='生产中' or exists(select from grants g where g.active and g.allocation=a.id))
            ), issued as (
                insert into stop_orders(lot,actor,reason,due)
                select @lot,@actor,@note,clock_timestamp()+make_interval(mins=>@minutes)
                where @emergency or exists(select from affected) returning id
            ), tasks as (
                insert into stop_tasks(ticket,allocation,batch,line,station,device,material_lot,owner_login,reserved_ids)
                select i.id,a.id,a.batch,a.line,coalesce((
                    select trim(split_part(part,'=',1)) from unnest(string_to_array(a.config->>'stations','|')) part
                    where exists(select from unnest(string_to_array(split_part(part,'=',2),',')) d where trim(d)=a.device)
                    limit 1),'待核实'),a.device,a.lot,
                    coalesce((select owner_login from grants g where active and g.allocation=a.id limit 1),''),
                    array(select g.id from grants g where active and g.allocation=a.id)
                from affected a cross join issued i
            )
            insert into stop_events(ticket,operation,action,actor,note,revision)
            select id,'issue/'||@operation,'下发冻结',@actor,@note,1 from issued returning ticket
            """,new {lot,actor,note,operation,emergency,minutes});
        return id=="" ? null : long.Parse(id);
    }

    static StopPolicy Policy(JsonObject row) => new((int)row.Num("pending"),(int)row.Num("unsettled"),row.Str("applicant"));

    internal static async Task Release(Db db,string lot,string actor,string note,string operation,long ticket,int revision)
    {
        var args=new {lot,actor,note,operation,ticket,revision};
        await db.Exec("select 1 from lots where code=@lot for update",args);
        await db.Exec("select 1 from stop_orders where lot=@lot and released is null for update",args);
        var row=await db.One("select * from stop_progress where lot=@lot and released is null",args);
        if (row==null && ticket==0) return; // warehouse-only freeze
        if (row==null || row.Num("id")!=ticket || row.Int("revision")!=revision)
            throw new Rule("请在现场冻结单中按当前版本复核解冻",409);
        Policy(row).CanReview(actor);
        await db.Exec("""
            update stop_orders set released=clock_timestamp(),reviewer=@actor,revision=revision+1 where id=@ticket;
            insert into stop_events(ticket,operation,action,actor,note,revision)
            values(@ticket,'release/'||@operation,'复核解冻',@actor,@note,@revision+1)
            """,args);
    }

    // Called both before a late signature and by the sampler. The deadline is
    // never reset by transfers. A late signature between two scans stays auditable.
    internal static Task<int> Escalate(Db db,long ticket=0) => db.Exec("""
        with overdue as (insert into stop_events(ticket,action,actor,note,revision)
        select s.id,'签收超时','系统','到期未签收 '||s.pending||' 项，立即电话通知并现场确认',s.revision
        from stop_progress s where s.released is null and s.due<=clock_timestamp() and s.pending>0
          and (@ticket=0 or s.id=@ticket) and not s.escalated
        on conflict do nothing returning ticket)
        insert into stop_signals(ticket) select ticket from overdue
        """,new {ticket});

    internal static async Task Collect(Db db,Dictionary<string,OperationSignal> signals)
    {
        await Escalate(db);
        var rows=JsonNode.Parse(await db.Scalar("""
            with first_seen as (delete from stop_signals returning ticket)
            select coalesce(json_agg(r),'[]')::text from (
              select s.id,s.lot from stop_orders s join first_seen f on f.ticket=s.id
              union
              select s.id,s.lot from stop_orders s where s.released is null
                and exists(select from stop_tasks t where t.ticket=s.id and t.signed_at is null)
                and exists(select from stop_events e where e.ticket=s.id and e.action='签收超时')
            ) r
            """))!.AsArray();
        foreach (var item in rows)
        {
            var s=item!.AsObject();
            var code="stop-"+s.Str("id");
            signals.Add(code,new(code,$"冻结签收超时 · #{s.Str("id")} {s.Str("lot")}","严重",
                "请立即电话联系现场负责人，核对逐台停投签收记录。运维认领不替代现场签收。"));
        }
    }
}
