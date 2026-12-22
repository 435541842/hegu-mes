namespace Hegu.MES.Infrastructure;

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Text;
using Npgsql;

sealed class Scheduling(Db db):IScheduling
{
    static readonly JsonSerializerOptions Wire=new(JsonSerializerDefaults.Web);
    static string Json<T>(T value)=>JsonSerializer.Serialize(value,Wire);
    Task SerializeWrites()=>db.Exec("select pg_advisory_xact_lock(280000001)");
    public async Task Configure(ScheduleLine config,string operation)
    {
        await SerializeWrites();
        var args=new {config.Line,config.Revision,config.Products,config.Machine,operation,posts=config.RequiredStations??[],
            config=Json(config with { Revision=config.Revision+1 })};
        if(!await db.Exists("""
          select 1 from lines where id=@line
            and not exists(select from unnest(@posts::text[]) t where not exists(select from hr_stations where line=@line and station=t))
            and (select count(*) from products where code=any(@products))=cardinality(@products)
            and (@machine='' or exists(select 1 from machines where code=@machine and line=@line and unit='箱'))
          """,args))throw new Rule("请核对产线、产品及本线按箱计量的设备");
        if(await db.Exec("""
          insert into aps_lines(line,revision,config,operation)
          select @line,@revision+1,@config::jsonb,@operation
          where coalesce((select revision from aps_current where line=@line),0)=@revision
          """,args)!=1)throw new Rule("产线资源已变更，请刷新",409);
    }

    // One statement yields a stable, ordered set of inputs for simulation and revalidation.
    const string Inputs="""
      with enabled as (select line from aps_current where (config->>'enabled')::boolean),
      jobs as materialized (
        select o.code,o.product,o.line,o.plan boxes,o.day,coalesce(s.due,t.due,o.day) due,s.code sale
        from orders o join enabled l using(line) left join sales_plans sp on sp.wo=o.code
        left join sales_orders s on s.code=sp.sale left join aps_targets t on t.code=o.code
        where o.state='待开工' and o.day<current_date+@days order by o.day,o.code limit 501
      ), relevant as (select distinct product from jobs),
      running as (
        select o.line,b.code,b.bom,b.rules,
          greatest(0,o.plan-(select sum(qty) from batches where wo=o.code)) remaining
        from orders o join batches b on b.wo=o.code and b.state='生产中' where o.state='生产中'
      ), needs as (
        select r.code,m.material,(r.rules->'rates'->>m.material)::numeric*r.remaining demand
        from running r cross join lateral unnest(r.bom) m(material) where r.remaining>0
      ), food as (
        select distinct unnest(p.bom) material from products p join relevant j on j.product=p.code
      ), blocked as (
        select lot from stock_counts where status='待确认'
        union select a.lot from wip_ancestors a join stock_counts c on c.lot=a.ancestor where c.status='待确认'
      ), available as (
        select l.material,least(l.expires,current_date+@days) expires,sum(l.qty) qty
        from lots l join food f on f.material=l.material
        where l.qty>0 and not l.frozen and l.expires>=current_date and not upstream_frozen(l.code)
          and not exists(select from blocked where lot=l.code)
          and not exists(select from incoming_lots where lot=l.code and verdict in ('待检','不合格'))
          and not exists(select from q_tasks where stage='IQC' and target=l.code and status<>'合格')
        group by 1,2
      )
      select jsonb_build_object(
        'today',current_date,'days',@days,
        'minute',ceil(extract(epoch from localtime)/900)::int*15,
        'revision',coalesce((select max(revision) from aps_runs),0),
        'profiles',coalesce((select jsonb_agg(case when (a.config->>'useRoster')::boolean then
          a.config||jsonb_build_object('staffing',array(
             select jsonb_build_object('day',current_date+n,'people',case when
               coalesce(a.config->'requiredStations','[]') <@ coalesce(jsonb_agg(r.station) filter(where r.station is not null),'[]')
               then count(distinct r.employee) else 0 end)
             from generate_series(0,@days-1) n left join hr_roster r on r.line=a.line
               and r.day between current_date+n-1 and current_date+n and r.qualified and r.status in ('排班','出勤')
               and coalesce(r.arrival,r.starts)<=current_date+n+(a.config->>'start')::int*interval '1 minute'
               and coalesce(r.departure,r.ends)>=current_date+n+(a.config->>'end')::int*interval '1 minute'
             group by n order by n)) else a.config end order by a.line) from aps_current a),'[]'),
        'machines',array(select jsonb_build_object('code',m.code,'name',m.name,'line',m.line,'unit',m.unit,
          'ideal',m.ideal,'enabled',m.enabled,'down',
          exists(select from machine_stops where machine=m.code and ended is null)
          or exists(select from repair_jobs where machine=m.code and status<>'已验收')) from machines m order by code),
        'products',array(select jsonb_build_object('code',p.code,'name',p.name,'bom',p.bom,
          'version',p.rules->'plmVersion','rates',coalesce(p.rules->'rates','{}'),
          'allergens',p.rules->'allergens','stopped',coalesce(p.rules->>'plmStopped','false')='true',
          'changed',exists(select from jsonb_array_elements(d.components) x join plm_materials m
              on m.code=x->'material'->>'code' where m.kind<>'包材' and
              (m.kg is distinct from (x->'material'->>'kg')::numeric or
               not coalesce(to_jsonb(m.allergens) @> (x->'material'->'allergens') and
                          to_jsonb(m.allergens) <@ (x->'material'->'allergens'),false))))
          from products p join relevant j on j.product=p.code
          left join plm_designs d on d.product=p.code and d.version=(p.rules->>'plmVersion')::int order by p.code),
        'jobs',array(select to_jsonb(j) from jobs j order by j.code),
        'stock',array(select to_jsonb(a) from available a order by material,expires),
        'limits',array(select to_jsonb(c) from line_capacity c where day>=current_date and day<current_date+@days order by line,day),
        'busy',array(select line from orders where state='生产中' order by line),
        'tails',array(select distinct on(o.line) jsonb_build_object('line',o.line,'product',b.product,
          'version',b.rules->'plmVersion','allergens',b.rules->'allergens')
          from orders o join batches b on b.wo=o.code join enabled l on l.line=o.line order by o.line,b.started desc,b.code desc),
        'holds',array(select jsonb_build_object('material',n.material,'qty',
          case when bool_and(n.demand is not null) then sum(greatest(0,n.demand-coalesce(a.assigned,0))) end)
          from needs n join food f using(material) left join lateral (
             select sum(x.qty) assigned from allocations x join lots l on l.code=x.lot
             where x.batch=n.code and l.material=n.material and not l.frozen and l.expires>=current_date
              and not upstream_frozen(l.code) and not exists(select from blocked where lot=l.code)
          ) a on true group by n.material order by n.material)
      )::text
      """;
    async Task<(ScheduleData Data,string Token)> Snapshot(int days,string urgent)
    {
        var json=await db.Scalar(Inputs,new {days});
        var data=JsonSerializer.Deserialize<ScheduleData>(json,Wire)!;
        var token=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json+"\n"+urgent)));
        return (data,token);
    }
    public async Task<(int,int)> Publish(PublishRequest r)
    {
        await SerializeWrites();
        await db.Exec("""
            select code from orders o join aps_current a on a.line=o.line
            where (a.config->>'enabled')::boolean and o.state='待开工' and o.day<current_date+@days
            order by code limit 501 for update of o
            """,new {r.Days});
        var (data,token)=await Snapshot(r.Days,r.Urgent);
        if(token!=r.Token)throw new Rule("工单、资源、库存或时间窗口已变化，请重新模拟",409);
        var plan=FiniteSchedule.Build(data,r.Strategy,r.Urgent);
        if(plan.Slots.Length==0)throw new Rule("没有可排工单");
        if(plan.Waiting.Length>0 && !r.AcceptWaiting)throw new Rule("请确认未排工单保留原计划");
        int revision=data.Revision+1;
        var args=new {revision,r.Id,r.Days,r.Urgent,token,plan=Json(plan),
            resources=Json(new {data.Today,data.Minute,data.Profiles,data.Machines,data.Limits,data.Busy,data.Holds})};
        await db.Exec("""
            insert into aps_runs(revision,operation,days,urgent,plan,signature,resources)
            values(@revision,@id,@days,@urgent,@plan::jsonb,@token,@resources::jsonb)
            """,args);
        await db.Exec("""
            insert into aps_targets(code,due,revision)
            select x->'job'->>'code',(x->'job'->>'due')::date,@revision from jsonb_array_elements(@plan::jsonb->'slots') x
            on conflict do nothing
            """,args);
        var count=await db.Exec("""
            update orders o set line=(x->>'line')::int,day=(x->>'day')::date
            from jsonb_array_elements(@plan::jsonb->'slots') x
            where o.code=x->'job'->>'code' and o.state='待开工' and o.line=(x->'job'->>'line')::int
              and o.day=(x->'job'->>'day')::date and o.product=x->'job'->>'product' and o.plan=(x->'job'->>'boxes')::int
            """,args);
        if(count!=plan.Slots.Length)throw new Rule("排期已变化，未发布",409);
        return (revision,count);
    }
    public static async Task<object> Read(NpgsqlDataSource source,Staff staff,int days,string urgent,int revision,CancellationToken ct)
    {
        if(days is <1 or >14 || urgent.Length>100 || revision<0)throw new Rule("请选择 1 至 14 天的排期");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn);
        if(staff.Role=="custom"){
            var access=await ScopedAccess.Load(db,staff);
            if(!access.Roles.Any(r=>r.Menus.Contains("aps")))throw AccessProfile.Denied();
        }else if(staff.Role is not ("admin" or "leader" or "viewer"))throw AccessProfile.Denied();
        if(revision>0)return await db.Get("""
            select a.revision,a.published,a.urgent,a.days,a.plan,a.resources,e.actor,e.note,
              array(select x->'job'->>'code' from jsonb_array_elements(a.plan->'slots') x
               join orders o on o.code=x->'job'->>'code' join products p on p.code=o.product
               where o.state<>'待开工' or o.line<>(x->>'line')::int or o.day<>(x->>'day')::date
               or o.product<>x->'job'->>'product' or o.plan<>(x->'job'->>'boxes')::int
               or p.rules->>'plmVersion' is distinct from x->>'version') changed
            from aps_runs a join events e on e.id=a.operation where a.revision=@revision
            """,new {revision});
        var (data,token)=await new Scheduling(db).Snapshot(days,urgent);
        var lists=await db.Get("""
          select array(select to_jsonb(l) from (select id,name,array(select distinct station from hr_stations where line=id order by station) stations from lines order by id) l) lines,
            array(select to_jsonb(p) from (select code,name from products order by code) p) catalog,
            array(select to_jsonb(h) from (select a.revision,a.published,e.actor,a.plan->>'strategy' strategy,
              jsonb_array_length(a.plan->'slots') total,a.urgent from aps_runs a join events e on e.id=a.operation
              order by a.revision desc limit 30) h) history
          """);
        var overflow=data.Jobs.Length>500;
        var plans=overflow?Array.Empty<ScheduleResult>():FiniteSchedule.Strategies.Select(s=>FiniteSchedule.Build(data,s,urgent)).ToArray();
        return new {data.Today,data.Minute,data.Days,data.Revision,data.Profiles,data.Machines,data.Limits,data.Busy,
            blocks=data.Profiles.Select(l=>new {l.Line,reason=FiniteSchedule.Block(data,l)}),
            data.Jobs,lists,plans,token,overflow};
    }
}
