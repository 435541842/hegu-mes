namespace Hegu.MES.Infrastructure;

using Npgsql;
using IsolationLevel=System.Data.IsolationLevel;
using System.Text.Json;
using System.Text.Json.Nodes;

sealed class Overview(Db db):IOverview
{
    static readonly JsonSerializerOptions Wire=new(JsonSerializerDefaults.Web);
    static async Task<T[]> Rows<T>(Db db,string sql,object args)
        => JsonSerializer.Deserialize<T[]>(await db.Scalar("select coalesce(json_agg(x),'[]')::text from ("+sql+") x",args),Wire)!;

    const string Latest="""
        select distinct on(a.day,a.line,a.metric) a.*,e.actor,e.at from overview_actions a join events e on e.id=a.operation
        where a.day between @lo and @hi and (@line=0 or a.line=@line)
        order by a.day,a.line,a.metric,a.revision desc
        """;
    public static async Task<object> Read(NpgsqlDataSource pool,Staff staff,DateOnly? until,int span,int line,int page,CancellationToken ct)
    {
        if(span is <1 or >31 || line<0 || page is <0 or >100000)throw new Rule("请选择 1 至 31 天和有效产线");
        await using var conn=await pool.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        bool financial=staff.Role is "admin" or "viewer";
        if(staff.Role=="custom")
        {
            var profile=await ScopedAccess.Load(db,staff);
            financial=profile.Roles.Any(r=>r.Menus.Contains("profit"));
            if(!profile.Roles.Any(r=>r.Menus.Contains("overview")))throw AccessProfile.Denied();
        }
        else if(staff.Role is not ("admin" or "leader" or "viewer"))throw AccessProfile.Denied();
        var today=DateOnly.ParseExact(await db.Scalar("select to_char(production_date(now()),'YYYY-MM-DD')"),"yyyy-MM-dd");
        var hi=until??today;
        if(hi.Year<1900 || hi>today)throw new Rule("截止日期不可晚于当前生产日");
        var lo=hi.AddDays(1-span);
        var args=new{lo,hi,line,start=lo.AddDays(-span),offsetRows=page*30};
        var lines=await Rows<JsonObject>(db,"select id,name from lines order by id",args);
        if(line>0 && !lines.Any(l=>l.Int("id")==line))throw new Rule("产线不存在");
        var rows=await Rows<LineDay>(db,"select * from overview_daily(@start,@hi,@line) order by day,line",args);
        var rules=await Rows<OverviewLimit>(db,"select * from overview_limits where @line=0 or line=@line order by line,metric",args);
        var recent=await Rows<AlertStep>(db,"select x.*,x.rule_version as \"ruleVersion\" from ("+Latest+") x",args);
        var lookup=recent.ToDictionary(r=>(r.Day,r.Line,r.Metric));
        var byLine=rules.ToLookup(r=>r.Line);
        var alerts=new List<object>();
        foreach(var row in rows.Reverse().Where(x=>x.Day>=lo))
        foreach(var rule in byLine[row.Line].Where(x=>x.Triggered(row,today)))
        {
            var last=lookup.GetValueOrDefault((row.Day,row.Line,rule.Metric));
            var observed=row.Value(rule.Metric)!.Value;
            var status=AlertStep.Status(last,rule.Revision,observed);
            alerts.Add(new{row.Day,row.Line,rule.Metric,observed,rule.Threshold,status,
                ruleVersion=rule.Revision,revision=last?.Revision??0,actor=status=="待认领"?null:last?.Actor,
                note=status=="待认领"?null:last?.Note,canFinish=status=="处理中" && (last?.Actor==staff.Login || staff.Role=="admin")});
        }
        var history=await Rows<JsonObject>(db,"""
            select h.*,e.actor,e.at from (
              select a.operation,a.day,a.line,a.metric,a.observed,a.threshold,a.state,a.note,a.revision from overview_actions a
                where a.day between @lo and @hi and (@line=0 or a.line=@line)
              union all
              select r.operation,null,r.line,r.metric,null,r.threshold,case when enabled then '启用规则' else '停用规则' end,r.note,r.revision
                from overview_rules r where @line=0 or r.line=@line
            ) h join events e on e.id=h.operation order by e.at desc,h.operation limit 31 offset @offsetRows
            """,args);
        // Do not load financial values without the existing profit grant.
        var sales=financial?await Rows<JsonObject>(db,"""
            with latest as (select code from cost_runs order by created desc,code limit 1),
            deliveries as (
              select production_date(s.at) as day,o.line,d.sale,s.qty,
                ((case when d.exchange is null then s.qty else 0 end)-coalesce(ret.qty,0))*p.price revenue,
                c.actual*s.qty/nullif(c.qty,0) cost
              from shipments s join batches b on b.code=s.batch join orders o on o.code=b.wo
              left join sale_dispatch d on d.shipment=s.id
              left join sale_terms t on t.sale=d.sale
              left join selling_prices p on (p.customer,p.product,p.version)=(t.customer,t.product,t.version)
              left join lateral (select sum(qty) qty from sale_returns where shipment=s.id and kind='退货') ret on true
              left join cost_results c on c.batch=s.batch and c.run=(select code from latest)
              where s.at>=shift_at(@start,false) and s.at<least(shift_at(@hi+1,false),statement_timestamp())
                and (@line=0 or o.line=@line) and not (b.rules ? 'wipMaterial')
            )
            select day,line,coalesce(round(sum(revenue),2),0) revenue,
              count(sale) linked,count(*) filter(where sale is null) unlinked,
              count(*) filter(where sale is not null and cost is null) uncosted,
              case when count(sale)=count(cost) filter(where sale is not null) then
                 round(sum(revenue),2)-round(sum(cost) filter(where sale is not null),2) end profit
            from deliveries group by day,line order by day,line
            """,args):null;
        return new {at=DateTimeOffset.UtcNow,today,lo,hi,lines,rows,sales,rules,alerts,history=history.Take(30),more=history.Length>30};
    }

    public async Task<int> Record(IOperationRequest input,string id,Staff staff)
    {
        int line=input is OverviewRuleRequest rule?rule.Line:((OverviewActionRequest)input).Line;
        await db.Exec("select pg_advisory_xact_lock(300000001,@line)",new{line});
        if(input is OverviewRuleRequest r)
        {
            var changed=await db.Exec("""
                insert into overview_rules(line,metric,revision,enabled,threshold,operation,note)
                select line,metric,revision+1,@enabled,@threshold,@id,@note from overview_limits
                where line=@line and metric=@metric and revision=@revision
                """,new{r.Line,r.Metric,r.Revision,r.Enabled,r.Threshold,id,r.Note});
            if(changed!=1)throw new Rule("规则已更新或产线不存在，请刷新",409);
            return r.Revision+1;
        }
        var a=(OverviewActionRequest)input;
        var args=new{line,a.Metric,lo=a.Day,hi=a.Day};
        var limit=(await Rows<OverviewLimit>(db,"select * from overview_limits where line=@line and metric=@metric",args)).SingleOrDefault();
        if(limit==null || limit.Revision!=a.RuleVersion)throw new Rule("预警规则已变化，请刷新",409);
        var row=(await Rows<LineDay>(db,"select * from overview_daily(@lo,@hi,@line)",args)).Single();
        var today=DateOnly.ParseExact(await db.Scalar("select to_char(production_date(now()),'YYYY-MM-DD')"),"yyyy-MM-dd");
        if(!limit.Triggered(row,today) || row.Value(a.Metric)!=a.Observed)throw new Rule("指标已更新或预警已解除，请刷新",409);
        var last=(await Rows<AlertStep>(db,"select x.*,x.rule_version as \"ruleVersion\" from ("+Latest+") x where metric=@metric",args)).SingleOrDefault();
        if((last?.Revision??0)!=a.Revision)throw new Rule("已有其他人处理，请刷新",409);
        var state=AlertStep.Next(AlertStep.Status(last,a.RuleVersion,a.Observed!.Value),a.Decision,
            last?.Actor==staff.Login || staff.Role=="admin");
        await db.Exec("""
            insert into overview_actions(day,line,metric,revision,rule_version,threshold,observed,state,operation,note)
            values(@day,@line,@metric,@revision+1,@ruleVersion,@threshold,@observed,@state,@id,@note)
            """,new{a.Day,line,a.Metric,a.Revision,a.RuleVersion,limit.Threshold,a.Observed,state,id,a.Note});
        return a.Revision+1;
    }
}
