namespace Hegu.MES.Infrastructure;

// Fixed SQL fragments only. Count and reference samples share the same predicate and statement snapshot.
static class LaunchSignals
{
    static readonly (string Key,string Reference,string Source)[] Signals =
    [
        ("grants", "id", "grants where active"),
        ("recalls", "batch||' · '||status", "recalls where status in ('隔离中','召回中')"),
        ("issues", "batch||' · '||kind", "open_issues"),
        ("labels", "batch||' · '||id", "printjobs where state in ('待恢复','待核实')"),
        ("mismatches", "client||' · '||id::text", "erp_messages where status in ('有差异','待处理')"),
        ("frozen", "lot||' · #'||id", "stop_orders where released is null"),
        ("paused", "line||' 号线 · #'||id", "line_cases where resumed is null"),
        ("downtime", "machine||' · '||code", "machine_stops where ended is null"),
        ("urgent", "'#'||id||' · '||title", "ops_alerts where rehearsal=@demo and active and severity='严重'"),
        ("syncing", "client||' · '||id::text", "erp_messages where status in ('待发送','待重试','发送中')"),
        ("overdue", "ticket", "wf_cases where status='待审批' and due<=statement_timestamp()"),
        ("inspections", "lot", "incoming_lots where verdict='待检'"),
        ("late", "code", "purchase_orders where status in ('已批准','部分到货') and due<current_date"),
        ("calls", "'#'||id||' · '||kind||' · '||state", "andon_calls where closed is null"),
        ("repairs", "ticket||' · '||machine||' · '||status", "repair_jobs where status<>'已验收'"),
        ("firsts", "batch||' · '||device||' · '||r.state", "sop_runs r join batches b on b.code=r.batch where r.state in ('待首件','退回') and b.state='生产中'"),
        ("archives", "r.batch||' · V'||r.version||' · '||r.state", """
            ebr_reviews r where r.state in ('待质审','待终审','退回')
              and not exists(select 1 from ebr_reviews n where n.batch=r.batch and n.version=r.version and n.step>r.step)
              and not exists(select 1 from ebr_versions v where v.batch=r.batch and v.version>r.version)
            """)
    ];

    internal static readonly string Columns =
        string.Join(", ",Signals.Select(s=>$"(select count(*) from {s.Source}) {s.Key}")) +
        ", jsonb_build_object(" + string.Join(", ",Signals.Select(s=>
            $"'{s.Key}',array(select left(({s.Reference})::text,150) from {s.Source} order by 1 limit 5)")) + ") refs";
}
