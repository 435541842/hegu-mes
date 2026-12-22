namespace Hegu.MES.Infrastructure;

using System.Globalization;
using System.Text.Json.Nodes;
using Npgsql;

static class ProductionDay
{
    static DateOnly Parse(string day) =>
        DateOnly.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) &&
        d.Year is >= 2000 and <= 9998 ? d : throw new Rule("生产日格式应为 yyyy-MM-dd");

    public static async Task<string> Configure(Db db, Staff staff, JsonObject p)
    {
        var day = Parse(p.Need("effective"));
        var am = p.Need("morning"); var pm = p.Need("evening");
        bool Valid(string value, bool night) => TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) && (time.Hour >= 12) == night;
        if (!Valid(am, false) || !Valid(pm, true)) throw new Rule("白班须在上午开始，夜班须在中午或之后开始");
        var reason = p.Need("note");
        var revision = p.Str("revision") == "" ? 0 : p.Int("revision");
        if (!await db.Exists("select 1 where @day >= (now() at time zone 'Asia/Shanghai')::date+2", new { day }))
            throw new Rule("请至少从后天起调整，避免改变当班、下一班和已开批次");
        var args = new { day, am, pm, revision, actor = staff.Login };
        var count = revision == 0
          ? await db.Exec("insert into shift_schedules(effective,morning,evening,edited_by) values(@day,@am::time,@pm::time,@actor) on conflict do nothing", args)
          : await db.Exec("update shift_schedules set morning=@am::time,evening=@pm::time,revision=revision+1,edited_by=@actor where effective=@day and revision=@revision", args);
        if (count != 1) throw new Rule("排班已更新，请重新核对", 409);
        return $"{day:yyyy-MM-dd} 起 · 白班 {am} · 夜班 {pm} · {reason}";
    }

    internal const string Rollup = """
        with dates as (
          select production_date(now()) as today, coalesce(@chosen::date,production_date(now())) as d
        ), bounds as (
          select d,today,shift_at(d,false) as starts,shift_at(d,true) as middle,shift_at(d+1,false) as ends,
                 case when now()<shift_at(today,true) then '白班' else '夜班' end as current_shift
          from dates
        ), reports_by_batch as (
          select o.line, b.code batch, b.wo, b.product, p.name,
            case when r.occurred_at < (select middle from bounds) then '白班' else '夜班' end shift,
            coalesce(sum(r.qty) filter(where r.confirmed),0) confirmed,
            coalesce(sum(r.qty) filter(where not r.confirmed),0) pending,
            case when bool_and(r.scrap_kg is not null) filter(where r.confirmed)
              then sum(r.scrap_kg) filter(where r.confirmed) end scrap,
            case when bool_and(r.loose_kg is not null) filter(where r.confirmed)
              then sum(r.loose_kg) filter(where r.confirmed) end loose
          from reports r join batches b on b.code=r.batch join orders o on o.code=b.wo
          join products p on p.code=b.product
          where not r.voided and r.occurred_at>=(select starts from bounds) and r.occurred_at<(select ends from bounds)
          group by o.line,b.code,p.name,shift
        ), slots as (
          select l.id line,s.shift,coalesce(sum(r.confirmed),0) confirmed,coalesce(sum(r.pending),0) pending
          from lines l cross join (values ('白班'),('夜班')) s(shift)
          left join reports_by_batch r on r.line=l.id and r.shift=s.shift group by l.id,s.shift
        )
        """;

    public static async Task<string> Read(string? day, NpgsqlDataSource source)
    {
        DateOnly? chosen = day == null ? null : Parse(day);
        await using var conn = await source.OpenConnectionAsync();
        var data = await new Db(conn).Scalar(Rollup + """
            , working as materialized (
              select * from batches where code in (select batch from reports_by_batch)
            )
            """ + BatchWindow.Metrics + """

            select json_build_object('now',now(),'day',d,'current',today,
              'shift',current_shift,
              'plans',(select json_agg(t) from (select line,sum(plan) plan from orders where day=bounds.d group by line) t),
              'morning',to_char(starts at time zone 'Asia/Shanghai','HH24:MI'),
              'evening',to_char(middle at time zone 'Asia/Shanghai','HH24:MI'),
              'nextMorning',to_char(ends at time zone 'Asia/Shanghai','HH24:MI'),
              'details',coalesce((select json_agg(r order by line,batch,shift) from reports_by_batch r),'[]'),
              'totals',(select json_agg(t order by started desc,batch desc) from window_totals t),
              'usage',(select json_agg(u order by material,batch) from window_usage u),
              'issues',(select json_agg(distinct batch) from inspection_history where batch in (select code from working) and not passed and recheck is null),
              'slots',(select json_agg(s order by line,shift) from slots s),
              'handoffs',coalesce((select json_agg(h order by h.submitted_at desc) from shift_handoffs h
                where h.day=bounds.d or h.accepted_by is null),'[]')
            )::text from bounds
            """, new { chosen });
        return data;
    }

    public static async Task<string> Record(Db db, Staff staff, JsonObject p, bool accepting)
    {
        var day = Parse(p.Need("day"));
        var shift = p.Need("shift");
        if (shift is not ("白班" or "夜班")) throw new Rule("请选择白班或夜班");
        var line = p.Int("line");
        var note = p.Need("note");
        var login = staff.Login;
        var name = staff.Name;
        var label = $"{line} 号线 · {day:yyyy-MM-dd} {shift}";
        if (accepting)
        {
            var record = await db.Get("""
              select submitted_by,accepted_by from shift_handoffs
              where day=@day and shift=@shift and line=@line for update
              """, new { day, shift, line });
            if (record.Str("accepted_by") != "") throw new Rule("该班次已接班", 409);
            if (record.Str("submitted_by") == login) throw new Rule("需由另一账号核对接班", 403);
            await db.Exec("""
              update shift_handoffs set accepted_by=@login,accepted_name=@name,accepted_at=now(),receipt=@note
              where day=@day and shift=@shift and line=@line
              """, new { day, shift, line, login, name, note });
        }
        else
        {
            if (!await db.Exists("""
              select 1 where now()>=shift_at(@day,@shift='夜班')
              and now()<shift_at(@day+1,@shift='夜班')
              """, new { day, shift })) throw new Rule("只能登记当班或上一班的交班记录");
            var snapshot = await db.Get(Rollup + """
              select s.confirmed,s.pending,
                (select b.code from orders o join batches b on b.wo=o.code
                 where o.line=s.line and b.state='生产中') batch,
                (select count(*) from grants g join allocations a on g.allocation=a.id
                 join batches b on b.code=a.batch join orders o on o.code=b.wo
                 where g.active and o.line=s.line) grants
              from slots s where s.shift=@shift and s.line=@line
              """, new { chosen = day, line, shift });
            if (!JsonNode.DeepEquals(snapshot, p["snapshot"])) throw new Rule("报工、在产批次或离线授权有变化，请刷新核对", 409);
            if (await db.Exec("""
              insert into shift_handoffs(day,shift,line,submitted_by,submitted_name,summary,snapshot)
              values(@day,@shift,@line,@login,@name,@note,@snapshot::jsonb)
              on conflict do nothing
              """, new { day, shift, line, login, name, note, snapshot = snapshot.ToJsonString() }) != 1)
                throw new Rule("该班次已经交班", 409);
        }
        return $"{label} · {note}";
    }
}
