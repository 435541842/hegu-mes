namespace Hegu.MES.Infrastructure;

using System.Text.Json;
using System.Text.Json.Nodes;

sealed partial class MasterDataStore
{
    // One revision check for the whole batch, repeated under the factory lock at approval.
    static async Task Check(Db db,string json)
    {
        var problem=await db.One("""
           with proposed as (select * from jsonb_to_recordset(@json::jsonb)
            as x(kind text,code text,version int,name text,category text,local text,redirect text,"targetVersion" int)),
           issues as (
            select x.code,case
              when x.version<>coalesce(v.version,0) then '标准版本已变化'
              when x.local<>'' and s.local is null then '本厂来源不存在'
              when v.local<>'' and x.local<>v.local then '已关联档案不能换绑'
              when m.code is not null and m.code<>x.code then '来源已经关联其他标准'
              when v.origin<>'' and (x.name<>v.name or x.category<>v.category or x.redirect<>'') then '总部标准只能通过分发更新'
              when x.redirect<>'' and (v.redirect<>'' or v.local<>x.local or v.name<>x.name or v.category<>x.category
                or t.code is null or t.redirect<>'' or t.version<>x."targetVersion" or t.category<>x.category
                or lower(regexp_replace(normalize(t.name,NFKC),'[[:space:]·_-]+','','g'))<>
                   lower(regexp_replace(normalize(x.name,NFKC),'[[:space:]·_-]+','','g'))
                or exists(select 1 from mdm_live a where a.kind=v.kind and a.redirect=v.code))
                then '仅允许同类同名的有效标准合并，禁止多级合并'
              when x.redirect<>'' and x.kind='物料' and exists(
                select from materials a,materials b where a.code=v.local and b.code=t.local
                  and (a.kind,a.unit,a.kg,a.days) is distinct from (b.kind,b.unit,b.kg,b.days)) then '物料规格不一致'
              when x.redirect<>'' and x.kind='产品' and exists(
                select from products a,products b where a.code=v.local and b.code=t.local and (a.bom,a.rules) is distinct from (b.bom,b.rules))
                then '产品配方不一致'
              when v.code is not null and (x.name,x.category,x.local,x.redirect)=(v.name,v.category,v.local,v.redirect) then '与当前标准相同'
              end problem
            from proposed x left join mdm_live v using(kind,code)
            left join mdm_sources s on s.kind=x.kind and s.local=x.local
            left join mdm_current m on x.local<>'' and m.kind=x.kind and m.local=x.local
            left join mdm_live t on t.kind=x.kind and t.code=x.redirect)
           select * from issues where problem is not null limit 1
           """,new{json});
        if(problem!=null)throw new Rule(problem.Str("code")+" · "+problem.Str("problem"),409);
    }

    static Task<int> Publish(Db db,string json,Guid id,string login,string origin="",int upstream=0)=>db.Exec("""
        with written as (
          insert into mdm_versions(kind,code,version,name,category,local,redirect,ticket,actor,origin,upstream)
          select x.kind,x.code,x.version+1,x.name,x.category,x.local,x.redirect,@id,@login,
            coalesce(v.origin,@origin),case when @upstream>0 then @upstream else coalesce(v.upstream,0) end
          from jsonb_to_recordset(@json::jsonb) as x(kind text,code text,version int,name text,category text,local text,redirect text)
            left join mdm_live v using(kind,code)
          returning kind,code,version,local
        )
        insert into mdm_current(kind,code,version,local) select * from written
        on conflict(kind,code) do update set version=excluded.version,local=excluded.local
        """,new{json,id,login,origin,upstream});

    public async Task<object> Change(Staff staff,MasterChange input,CancellationToken ct)
    {
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn);
        var rights=await Access(db,staff,true);
        var site=await Site(db);
        var hub=site.Str("hub");
        var head=site.Flag("head");
        var op=input.Op;
        var label=op switch{
            "preview"=>"清洗预览","submit"=>"提交变更","approve"=>"批准发布","reject"=>"驳回申请",
            "send"=>"分发标准","accept"=>"接收标准","decline"=>"退回标准",_=>throw new Rule("不支持的主数据操作")};
        if(input.Id==Guid.Empty)throw new Rule("缺少操作编号");
        var note=op=="preview"?"":GovernancePolicy.Reason(input.Note);
        var args=new{input.Id,input.Code,input.Kind,input.Version,input.Destination,staff.Login,note,site=site.Str("site")};
        if(op!="preview")await db.Exec("select pg_advisory_xact_lock(hashtextextended(current_schema()||'.mdm',0))");
        int count=1;
        if(op is "preview" or "submit")
        {
            if(!rights.submit)throw AccessProfile.Denied();
            var clean=MasterRecord.Batch(input.Rows);
            var json=JsonSerializer.Serialize(clean,Wire);
            count=clean.Length;
            var type=clean[0].Redirect!=""?"合并":count>1?"批量变更":clean[0].Version==0?"新增":"修订";
            await Check(db,json);
            if(op=="preview")return new{rows=clean,count,type};
            if(await db.Exec("""
               insert into mdm_requests(id,actor,note,operation,entries)
               values(@id,@login,audit_mask(@note),@type,@json::jsonb) on conflict do nothing
               """,new{input.Id,staff.Login,note,type,json})!=1)throw Stale();
        }
        else if(op is "approve" or "reject")
        {
            if(!rights.review)throw AccessProfile.Denied();
            var r=await db.Get("""
              select actor,entries from mdm_requests r where id=@id and not exists(select 1 from mdm_decisions where id=r.id)
              """,args);
            if(r.Str("actor")==staff.Login)throw new Rule("提交人不能审核自己的变更",403);
            var approved=op=="approve";
            count=r["entries"]!.AsArray().Count;
            if(approved)
            {
                var json=r["entries"]!.ToJsonString();
                await Check(db,json);
                if(await Publish(db,json,input.Id,staff.Login)!=count)throw Stale();
            }
            await db.Exec("insert into mdm_decisions values(@id,@login,@approved,audit_mask(@note),clock_timestamp())",
                new{input.Id,staff.Login,approved,note});
        }
        else if(op=="send")
        {
            if(!head || staff.Role!="admin")throw AccessProfile.Denied();
            if(await db.Exec("""
                insert into mdm_distribution(id,destination,kind,code,version,actor,note)
                select @id,n.code,v.kind,v.code,v.version,@login,audit_mask(@note)
                from group_nodes n cross join mdm_live v
                where n.space is not null and n.code=@destination and n.code<>@site
                  and v.kind=@kind and v.code=@code and v.version=@version and v.redirect=''
                  and not exists(select 1 from mdm_distribution p left join mdm_receipts a on a.id=p.id
                    where p.destination=n.code and p.kind=v.kind and p.code=v.code and p.version=v.version
                      and a.accepted is distinct from false)
                on conflict do nothing
                """,args)!=1)throw Stale();
        }
        else
        {
            if(head || staff.Role!="admin")throw AccessProfile.Denied();
            var d=await db.Get($"""
              select s.kind,s.code,s.version,v.name,v.category,c.version current,v.redirect,
                 l.version prior,l.local,l.origin,l.upstream
              from {hub}.mdm_distribution s join {hub}.mdm_versions v using(kind,code,version)
              join {hub}.mdm_current c on c.kind=s.kind and c.code=s.code
              left join mdm_live l on l.kind=s.kind and l.code=s.code
              where s.id=@id and s.destination=@site and not exists(select from {hub}.mdm_receipts where id=s.id)
              for share of c
              """,args);
            var accepted=op=="accept";
            if(accepted)
            {
                var prior=d["prior"]?.GetValue<int>()??0;
                var local=input.Local??"";
                if(d.Int("version")!=d.Int("current") || d.Str("redirect")!="" || prior!=input.Version ||
                    prior>0 && (d.Str("origin")!="MAIN" || d.Int("upstream")>=d.Int("version") ||
                      d.Str("local")!="" && local!=d.Str("local")))throw Stale();
                var row=new MasterRecord(d.Str("kind"),d.Str("code"),d.Str("name"),d.Str("category"),local,prior).Standard();
                if(local!="" && !await db.Exists("""
                    select 1 from mdm_sources s left join mdm_current m on s.kind=m.kind and s.local=m.local
                    where s.kind=@kind and s.local=@local and (m.code is null or m.code=@code)
                    """,new{row.Kind,row.Code,local}))throw Stale();
                if(await Publish(db,JsonSerializer.Serialize(new[]{row},Wire),input.Id,staff.Login,"MAIN",d.Int("version"))!=1)
                    throw Stale();
            }
            await db.Exec($"insert into {hub}.mdm_receipts values(@id,@accepted,@login,audit_mask(@note),clock_timestamp())",
                new{input.Id,accepted,staff.Login,note});
        }
        await db.Exec("""
            insert into audit_trail(actor,kind,subject,target,reason,current_value)
            values(@login,'变更','主数据 · '||@label,@id::text,audit_mask(@note),jsonb_build_object('count',@count::int))
            """,new{staff.Login,label,input.Id,note,count});
        await tx.CommitAsync(ct);
        return new{input.Id,label,count};
    }
}

