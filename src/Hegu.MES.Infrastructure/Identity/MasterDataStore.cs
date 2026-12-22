namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json;
using System.Text.Json.Nodes;

sealed partial class MasterDataStore(NpgsqlDataSource source,bool demo)
{
    static readonly JsonSerializerOptions Wire=new(JsonSerializerDefaults.Web);
    static Rule Stale()=>new("版本已变化、重复操作或来源冲突，请刷新并重新核对",409);
    static Task<JsonObject> Site(Db db)=>db.Get("select site,quote_ident(hub) hub,hub=current_schema() head from group_identity");

    async Task<(bool submit,bool review)> Access(Db db,Staff staff,bool write)
    {
        if(!await staff.Valid(db,demo,write))throw AccessProfile.Denied();
        var profile=staff.Role=="custom"?await ScopedAccess.Load(db,staff):null;
        var now=DateTimeOffset.UtcNow;
        if(!WorkspaceMenu.Visible("mdm",staff.Role,profile,now))throw AccessProfile.Denied();
        bool Can(string action)
        {
            if(staff.Role=="admin")return true;
            if(profile==null)return AccessPolicy.Rules.Single(x=>x.Code==action).Roles.Contains(staff.Role);
            try{profile.Authorize(action,now);return true;}
            catch(Rule e) when(e.Status==403){return false;}
        }
        return (Can("mdmSubmit"),Can("mdmReview"));
    }

    public async Task<object> Read(Staff staff,string? kind,string? q,string? filter,int page,string? code,
        string? local,Guid? ticket,CancellationToken ct)
    {
        if(page is <0 or >100000 || q?.Length>160 || code?.Length>32 || local?.Length>160 ||
            !string.IsNullOrEmpty(kind) && !MasterRecord.Kinds.Contains(kind) ||
            filter is not (null or "" or "异常" or "重复" or "未纳管" or "标准" or "别名" or "审批" or "分发"))
            throw new Rule("查询条件无效");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn);
        var rights=await Access(db,staff,false);
        var admin=staff.Role=="admin";
        var site=await Site(db);
        var hub=site.Str("hub");
        var head=site.Flag("head");
        var args=new{kind=kind??"",q=q?.Trim()??"",filter=filter??"",skip=page*20,code=code??"",local=local??"",site=site.Str("site"),head};
        if(ticket!=null)
        {
            return await db.Get("""
                select r.*,d.actor reviewer,d.approved,d.note decision,d.decided,
                 (select jsonb_agg(to_jsonb(v)) from mdm_versions v join jsonb_to_recordset(r.entries)
                   as x(kind text,code text,version int) using(kind,code,version)) previous
                from mdm_requests r left join mdm_decisions d using(id) where r.id=@ticket
                """,new{ticket});
        }
        if(args.code!="" || args.local!="")return await Lineage(db,args);
        var result=await db.Get("""
            with all_rows as materialized (select * from mdm_quality where @kind='' or kind=@kind),
            selected as (select * from all_rows where (@q='' or strpos(lower(concat_ws(' ',code,local,name,original,category,redirect)),lower(@q))>0
                or fingerprint=lower(regexp_replace(normalize(@q,NFKC),'[[:space:]·_-]+','','g')))
              and case @filter when '异常' then score<100 when '重复' then peers>1 and redirect=''
                when '未纳管' then version=0 when '标准' then version>0 and redirect='' when '别名' then redirect<>'' else true end)
            select count(*) total,coalesce(round(avg(score)),0) score,count(*) filter(where score<100) problems,
              count(*) filter(where peers>1 and redirect='') duplicates,count(*) filter(where version>0 and redirect='') governed,
              (select count(*) from mdm_requests r where not exists(select from mdm_decisions d where d.id=r.id)) pending,
              (select count(*) from selected) matched,
              coalesce((select jsonb_agg(t) from (select * from selected order by score,kind,fingerprint,code,local
                  offset @skip limit 20) t),'[]') items
            from all_rows
            """,args);
        result["login"]=staff.Login;
        result["canSubmit"]=rights.submit;
        result["canReview"]=rights.review;
        result["admin"]=admin;
        result["head"]=head;
        result["site"]=args.site;
        if(filter=="审批")result["requests"]=(await db.Get("""
            select coalesce(jsonb_agg(t),'[]') items from (
              select r.id,r.created,r.actor,r.operation,r.note,jsonb_array_length(entries) amount,
                r.entries->0->>'code' code,d.actor reviewer,d.approved,d.decided
              from mdm_requests r left join mdm_decisions d using(id)
              where @q='' or strpos(lower(concat_ws(' ',r.actor,r.entries::text,r.id)),lower(@q))>0
              order by (d.id is null) desc,r.created desc,r.id offset @skip limit 21) t
            """,args))["items"]!.DeepClone();
        if(admin)
        {
            var links=await db.Get($"""
                select coalesce((select jsonb_agg(jsonb_build_object('code',code,'name',name) order by code)
                  from {hub}.group_nodes where @head and space is not null and code<>@site),'[]') plants,
                coalesce((select jsonb_agg(t) from (
                  select s.*,v.name,v.category,d.actor reviewer,d.accepted,d.received,d.note feedback,
                     c.version<>s.version stale,l.version existing,l.local,l.origin,l.upstream,l.name before
                  from {hub}.mdm_distribution s join {hub}.mdm_versions v using(kind,code,version)
                  join {hub}.mdm_current c on c.kind=s.kind and c.code=s.code
                  left join {hub}.mdm_receipts d on d.id=s.id
                  left join mdm_live l on l.kind=s.kind and l.code=s.code
                  where (@head or s.destination=@site) and (@q='' or strpos(lower(concat_ws(' ',s.code,s.destination,v.name)),lower(@q))>0)
                  order by (d.id is null) desc,s.sent desc,s.id offset @skip limit 21) t),'[]') deliveries
                """,args);
            result["plants"]=links["plants"]!.DeepClone();
            result["deliveries"]=links["deliveries"]!.DeepClone();
        }
        return result;
    }

    static async Task<JsonObject> Lineage(Db db,object args)=>await db.Get("""
        with selected as (select * from mdm_quality where kind=@kind and
           case when @code<>'' then code=@code else local=@local end),
        family as (select v.* from mdm_live v join selected s on v.kind=s.kind
           and coalesce(nullif(v.redirect,''),v.code)=coalesce(nullif(s.redirect,''),s.code)),
        keys as (select local from family where local<>'' union select local from selected where local<>''),
        refs as (
          select '原料批次' label,code,material source from lots where @kind='物料' and material in (select local from keys)
          union all select '产品配方',p.code,k.local from products p join keys k on k.local=any(p.bom) where @kind='物料'
          union all select '生产工单',code,product from orders where @kind='产品' and product in (select local from keys)
          union all select '发货单',slip,customer from shipments where @kind='客户' and customer in (select local from keys)
          union all select '销售单',code,customer from sales_orders where @kind='客户' and customer in (select local from keys)
          union all select '销售单',code,product from sales_orders where @kind='产品' and product in (select local from keys)
          union all select '采购单',code,supplier from purchase_orders where @kind='供应商' and supplier in (select local from keys)
          union all select '采购单',code,material from purchase_orders where @kind='物料' and material in (select local from keys)
          union all select '来料批次',code,supplier from lots where @kind='供应商' and supplier in (select local from keys)
        )
        select s.*,(select upstream from family where code=s.code) upstream,
         (select jsonb_agg(t) from (select code,name,local,version,redirect from family order by redirect,code limit 100) t) family,
         (select jsonb_agg(t) from (select label,count(*) amount,array_agg(code order by code) filter(where rn<=5) samples
             from (select label,code,row_number() over(partition by label order by code) rn from refs) ranked group by label) t) impact,
         (select jsonb_agg(t) from (select v.*,r.actor applicant,r.note,d.note decision from mdm_versions v
           left join mdm_requests r on r.id=v.ticket left join mdm_decisions d on d.id=v.ticket
           where v.kind=s.kind and v.code=s.code order by version desc limit 30) t) history,
         (select jsonb_agg(t) from (select code,version,name,category,local from mdm_quality
           where kind=s.kind and fingerprint=s.fingerprint and code<>s.code and version>0 and redirect=''
           and category=s.category order by code limit 50) t) targets
         from selected s
        """,args);
}

