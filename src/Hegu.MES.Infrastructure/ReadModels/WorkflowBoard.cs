namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;
using Npgsql;

static partial class Workflow
{
    static string[] EligibleKinds(Person[] people, string actor) =>
        ApprovalRoute.Kinds.Where(kind=>people.Any(p=>p.Login==actor && Eligible(p,kind))).ToArray();

    public static async Task<string[]> AssignedKinds(Db db, bool demo, string actor) =>
        EligibleKinds(await PeopleList(db,demo),actor);

    public static async Task<object> Read(NpgsqlDataSource source,Staff user,bool demo,string tab,string query,int page,CancellationToken ct)
    {
        if(tab is not ("待我审批" or "我发起的" or "我经办的" or "全部流程") || page is <0 or >100000 || query.Length>96)
            throw new Rule("请核对审批筛选条件");
        var admin=user.Role=="admin";
        if(user.Role=="viewer" || tab=="全部流程" && !admin)throw AccessProfile.Denied();
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        if(user.Role=="custom" && !(await ScopedAccess.Load(db,user)).Roles.Any(r=>r.Menus.Contains("workflow")))
            throw AccessProfile.Denied();
        var actor=user.Login;
        var people=await PeopleList(db,demo);
        var eligible=EligibleKinds(people,actor);
        var args=new{actor,eligible,tab,q=query.Trim(),skip=page*20,admin};
        var board=await db.Get("""
          with visible as (
            select c.*,exists(select 1 from wf_tasks w where w.ticket=c.ticket and w.step=c.step and not w.voted and w.assignee=@actor)
               and c.status='待审批' and c.kind=any(@eligible) mine
            from wf_cases c
          ), selected as (
            select * from visible c where (case @tab
              when '待我审批' then mine when '我发起的' then requester=@actor
              when '我经办的' then kind=any(@eligible) and exists(select 1 from wf_history h where h.ticket=c.ticket and h.actor=@actor and h.owner<>'')
              else @admin end)
             and (@q='' or strpos(lower(concat_ws(' ',ticket,title,reference,requester,kind)),lower(@q))>0)
            order by (status='待审批') desc,due,created desc,ticket limit 21 offset @skip
          )
          select (select count(*) from visible where mine) pending,
            (select count(*) from visible where mine and due<=now()) overdue,
            (select count(*)>20 from selected) more,
            coalesce((select json_agg(r) from (
             select s.*,s.due<=now() and status='待审批' overdue,
              (select json_agg(w order by step,owner) from wf_tasks w where w.ticket=s.ticket) tasks,
              (select json_agg(h order by seq) from wf_history h where h.ticket=s.ticket) history
             from selected s order by (status='待审批') desc,due,created desc,ticket limit 20
            ) r),'[]') items,
            coalesce((select json_agg(x) from (
              select kind,version,enabled,case when @admin then branches end branches from wf_current order by kind
             ) x),'[]') templates,
            case when @admin then (select json_agg(y) from
              (select * from wf_templates order by created desc limit 50) y) end versions
          """,args);
        return new{admin,actor,board,kinds=ApprovalRoute.Kinds,people=admin || eligible.Length>0?people:[]};
    }
}

