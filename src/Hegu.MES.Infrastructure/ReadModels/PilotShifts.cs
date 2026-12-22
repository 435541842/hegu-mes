namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Text;

// Use production-day boundaries (including the next morning) rather than 12-hour offsets.
internal static class PilotShifts
{
    internal static async Task<JsonObject> Read(Db db, int line, long pilot)
    {
        // Normalise timestamptz JSON across nodes for the duration of this query's transaction.
        await db.Exec("set local time zone 'Asia/Shanghai'");
        var window = await db.Get("""
            with anchor as (
              select created, production_date(statement_timestamp()) today
              from launch_history where seq=@pilot and item='单线试点' and decision='签核'
            ), slots as (
              select d as day, case when night then '夜班' else '白班' end as shift,
                shift_at(d,night) starts, case when night then shift_at(d+1,false) else shift_at(d,true) end ends
              from anchor cross join generate_series(0,3) n
              cross join lateral (select today-n d) cal cross join (values(true),(false)) as s(night)
              where shift_at(d,night)>=created
            ), periods as materialized (
              select * from slots where ends<=statement_timestamp() order by ends desc limit 6
            ), stats as (
              select p.*, h.submitted_by,h.accepted_by,h.submitted_at,h.accepted_at,
                h.accepted_at>=p.ends and h.accepted_at>=h.submitted_at and h.accepted_by<>h.submitted_by as handed,
                (h.snapshot->>'confirmed')::bigint captured,
                (h.snapshot->>'grants')::bigint grants,
                (h.snapshot->>'pending')::bigint waiting,
                r.*,f.*,
                (select count(*) from andon_calls c where c.line=@line and c.opened<p.ends
                  and c.closed is null) calls,
                (select count(*) from line_cases c where c.line=@line and c.opened<p.ends
                  and c.resumed is null) stops
              from periods p left join shift_handoffs h on h.line=@line and h.day=p.day and h.shift=p.shift
              cross join lateral (
                select count(distinct b.code) filter(where not (b.rules ? 'wipMaterial')) batches,
                  coalesce(sum(r.qty) filter(where r.confirmed and not (b.rules ? 'wipMaterial')),0) finished,
                  encode(sha256(convert_to(string_agg(jsonb_build_array(r.id,r.revision,r.batch,
                    r.qty,r.confirmed,r.occurred_at)::text,',' order by r.id),'UTF8')),'hex') report_ids,
                  coalesce(sum(r.qty) filter(where r.confirmed),0) confirmed,
                  coalesce(sum(r.qty) filter(where not r.confirmed),0) pending,
                  count(distinct b.code) filter(where not (b.rules ? 'wipMaterial') and (b.state<>'已放行' or b.released is null or
                    exists(select 1 from recalls x where x.batch=b.code and x.status<>'已排除'))) unreleased
                from reports r join batches b on b.code=r.batch join orders o on o.code=b.wo
                where r.occurred_at>=p.starts and r.occurred_at<p.ends and not r.voided
                  and o.line=@line
              ) r
              cross join lateral (
                select count(*) feeds, encode(sha256(convert_to(string_agg(jsonb_build_array(
                  e.id,e.batch,e.device,e.lot,e.action,e.qty,e.at)::text,',' order by e.id),'UTF8')),'hex') feed_ids,
                  count(*) filter(where e.action='sync') synced
                from events e join batches b on b.code=e.batch join orders o on o.code=b.wo
                where e.at>=p.starts and e.at<p.ends and e.action in ('feed','sync')
                  and e.qty>0 and o.line=@line and not (b.rules ? 'wipMaterial')
              ) f
            )
            select @line line, @pilot pilot, coalesce(jsonb_agg(to_jsonb(s) order by ends desc),'[]') shifts
            from stats s
            """, new {line,pilot});
        var rows = window["shifts"]!.AsArray();
        foreach (var node in rows)
        {
            var row = node!.AsObject();
            var matches = row["captured"] != null && row.Num("captured")==row.Num("confirmed")
                && row["grants"] != null && row.Num("grants")==0 && row["waiting"] != null && row.Num("waiting")==0;
            var assessment = new ShiftAssessment((long)row.Num("feeds"),(long)row.Num("finished"),
                (long)row.Num("pending"),row.Flag("handed"),matches,(long)row.Num("unreleased"),
                (long)row.Num("calls"),(long)row.Num("stops"));
            var gaps = assessment.Gaps();
            row["gaps"] = new JsonArray(gaps.Select(g=>(JsonNode)JsonValue.Create(g)!).ToArray());
        }
        window["eligible"] = rows.Count>0 && rows[0]!["gaps"]!.AsArray().Count==0;
        window["token"] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(window.ToJsonString())));
        return window;
    }
}
