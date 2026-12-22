namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;

static class PurchaseQuery
{
    public static async Task<JsonObject> Inbox(NpgsqlDataSource source,Staff staff,CancellationToken ct)
    {
        await using var conn=await source.OpenConnectionAsync(ct);
        var db=new Db(conn, ct);
        string[] zones=["原料库","包材库","冷库"];
        bool workflow=staff.Role!="viewer";
        var approve=staff.Role is "admin" or "leader";
        var finance=staff.Role=="admin";
        var receive=staff.Role is "admin" or "warehouse";
        if(staff.Role=="custom")
        {
            var access=await ScopedAccess.Load(db,staff);
            if(!access.Roles.Any(r=>r.Menus.Contains("pda") && (r.Until==null || r.Until>DateTimeOffset.UtcNow)))
                throw AccessProfile.Denied();
            workflow=access.Roles.Any(r=>r.Menus.Contains("workflow"));
            zones=access.Zones;
            bool Can(string key)=>access.Roles.Any(r=>r.Menus.Contains("purchase") && r.Actions.Contains(key) &&
                (r.Until==null || r.Until>DateTimeOffset.UtcNow));
            finance=access.Roles.Any(r=>r.Menus.Contains("finance") && r.Actions.Contains("payment"));
            approve=Can("poApprove"); receive=Can("poReceive");
        }
        return await db.Get("""
            select count(*) filter(where @approve and status='待审批' and requester<>@login
                 and not exists(select 1 from wf_cases c where c.kind='采购' and c.reference=purchase_orders.code)) pending,
              (select count(*) from wf_tasks t join wf_cases c on c.ticket=t.ticket and c.step=t.step
                where @workflow and t.assignee=@login and not t.voted and c.status='待审批'
                and (c.kind<>'采购' or @approve) and (c.kind not in ('付款','退款') or @finance)) workflows,
              (select count(*) from wf_tasks t join wf_cases c on c.ticket=t.ticket and c.step=t.step
                where @workflow and t.assignee=@login and not t.voted and c.status='待审批' and c.due<=now()
                and (c.kind<>'采购' or @approve) and (c.kind not in ('付款','退款') or @finance)) overdue,
              count(*) filter(where @receive and status in ('已批准','部分到货')) arriving
            from purchase_orders where zone=any(@zones) and status in ('待审批','已批准','部分到货')
            """,new{zones,approve,receive,staff.Login,workflow,finance});
    }

    public static async Task<JsonObject> Read(NpgsqlDataSource source, Staff staff, string query, string status, int page, CancellationToken ct)
    {
        if (query.Length > 100 || status.Length > 20 || page is < 0 or > 1000000) throw new Rule("请检查查询条件");
        await using var conn = await source.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var db = new Db(conn, ct);
        string[] zones = ["原料库", "包材库", "冷库"];
        if (staff.Role == "custom")
        {
            var access = await ScopedAccess.Load(db, staff);
            if (!access.Roles.Any(r => r.Menus.Contains("purchase"))) throw AccessProfile.Denied();
            zones = access.Zones;
        }
        else if (staff.Role is not ("admin" or "warehouse" or "leader" or "viewer")) throw AccessProfile.Denied();
        return await db.Get("""
          with scoped as materialized (
             select p.*,m.unit,m.name, p.status in ('已批准','部分到货') as open,
               case when p.status in ('已批准','部分到货') then p.qty-p.received else 0 end remaining
             from purchase_orders p join materials m on m.code=p.material
             where p.zone=any(@zones) and (@query='' or strpos(lower(concat_ws(' ',p.code,p.supplier,p.material,m.name,p.requester)),lower(@query))>0
                or exists(select 1 from purchase_history h where h.po=p.code and h.lot=@query))
          ), filtered as (
             select * from scoped where case @status when '' then true when '待收货' then open
               when '已逾期' then open and due<current_date else status=@status end
             order by created desc,code offset @skip limit 51
          ), slice as (select * from filtered order by created desc,code limit 50)
          select current_date today, (select count(*)>50 from filtered) more,
            (select count(*) from scoped where status='待审批') pending,
            (select count(*) from scoped where open) arriving,
            (select count(*) from scoped where open and due<current_date) late,
            (select count(*) from scoped where status='已收齐') complete,
            (select json_agg(r order by r.created desc,r.code) from (
             select s.*,(select ticket from wf_cases where kind='采购' and reference=s.code) workflow,(select json_agg(t order by revision desc) from (
              select h.revision,h.status,h.lot,i.verdict,e.action,e.qty,e.actor,e.note,e.at from purchase_history h
              join events e on e.id=h.operation left join incoming_lots i on i.lot=h.lot where h.po=s.code order by h.revision desc limit 100) t) history
             from slice s) r) orders,
            (select json_agg(m order by m.code) from (select code,name,kind,unit from materials where kind<>'半成品') m) materials,
            (select json_agg(name order by name) from (select name from partners where kind='供应商' union select supplier from purchase_orders where zone=any(@zones)) s) suppliers,
            to_jsonb(@zones) zones
          """, new { query = query.Trim(), status, skip = page * 50, zones });
    }
}
