namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json;
using System.Text.Json.Nodes;

sealed partial class DeskService(NpgsqlDataSource source, bool demo)
{
    static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web);
    static readonly string[] AllZones = ["原料库","包材库","冷库"];
    sealed record Scope(Staff User,AccessProfile? Access,DateTimeOffset Now)
    {
        public bool Can(string k) => WorkspaceMenu.Visible(k,User.Role,Access,Now);
        public bool Allows(DeskQuery q) =>
            (q.Kind=="" || Can(q.Kind)) && (Access==null ||
            ((q.Line==null || Access.Lines.Contains(q.Line.Value)) &&
             (q.Zone=="" || Access.Zones.Contains(q.Zone))));

        public void Check(DeskQuery q)
        {
            if(q==null || q.Kind!="" && !DeskPolicy.Kinds.Contains(q.Kind) ||
                q.Q is not {Length:<=96} || q.Status is not {Length:<=24} ||
                q.Page is <0 or >100000 || !DeskPolicy.Columns.Contains(q.Sort) ||
                q.Line<=0 || q.Zone!="" && !AllZones.Contains(q.Zone) ||
                q.Line!=null && q.Kind is not ("orders" or "qc") ||
                q.Zone!="" && q.Kind is not ("stock" or "purchase"))
                throw new Rule("请检查查询模块、筛选条件、排序和页码");
            DeskPolicy.CheckRange(q.From,q.To,q.Min,q.Max);
            if(!Allows(q)) throw AccessProfile.Denied();
        }
    }

    async Task<Scope> Authorize(Db db, Staff user, bool write)
    {
        if(!await user.Valid(db,demo,write))throw AccessProfile.Denied();
        var access=user.Role=="custom"?await ScopedAccess.Load(db,user):null;
        return new(user,access,DateTimeOffset.UtcNow);
    }

    static async Task Save(Db db,Scope scope,DeskChange input,string self)
    {
        var personal=input.Target=="self";
        var user=scope.User;
        var scoped=user.Role=="custom";
        Func<string,bool> allowed=scope.Can;
        if(!personal)
        {
            if(user.Role!="admin")throw AccessProfile.Denied();
            if(input.Target?.StartsWith("role:",StringComparison.Ordinal)==true && People.Roles.ContainsKey(input.Target[5..]))
                allowed=k=>WorkspaceMenu.Visible(k,input.Target[5..],null,scope.Now);
            else if(input.Target?.StartsWith("post:",StringComparison.Ordinal)==true &&
                await db.Exists("select 1 from access_posts where id::text=@id",new{id=input.Target[5..]}))
            {
                scoped=true;
                allowed=AccessPolicy.Menus.ContainsKey;
            }
            else throw new Rule("请选择有效岗位");
        }
        if(input.Revision<0 || input.Views is not {Length:<=12} || !personal && input.Views.Length!=0)
            throw new Rule("仅本人可保存查询，最多 12 个方案");
        if(input.Layout!=null)DeskPolicy.ValidateLayout(input.Layout.Widgets,input.Layout.Links,scoped,allowed);
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var v in input.Views)
        {
            if(v?.Name is not {Length:>0 and <=32} || v.Name.Trim()!=v.Name || !names.Add(v.Name) ||
               v.Query==null || v.Query.Page!=0) throw new Rule("方案名须唯一且不超过 32 字，方案从第一页开始");
            scope.Check(v.Query);
            DeskPolicy.ValidateColumns(v.Columns);
        }

        var args=new{owner=personal?self:input.Target, input.Revision, user.Login,
            layout=input.Layout==null?null:JsonSerializer.Serialize(input.Layout,Wire),
            views=JsonSerializer.Serialize(input.Views,Wire)};
        var n=await db.Exec(input.Revision==0?"""
            insert into desk_settings(owner,revision,layout,views,changed_by)
            values(@owner,1,@layout::jsonb,@views::jsonb,@login) on conflict do nothing
            """:"""
            update desk_settings set layout=@layout::jsonb,views=@views::jsonb,changed_by=@login,
                revision=revision+1,updated=now() where owner=@owner and revision=@revision
            """,args);
        if(n!=1)throw new Rule("其他终端已修改设置，请重新加载后再保存",409);
    }

    public async Task<object> Settings(Staff user,DeskChange? input,CancellationToken ct)
    {
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(input==null ? System.Data.IsolationLevel.RepeatableRead
            : System.Data.IsolationLevel.ReadCommitted,ct);
        var db=new Db(conn, ct);
        var scope=await Authorize(db,user,input!=null);
        var self=(user.IsDemo?"demo:":"user:")+user.Login;
        var post=scope.Access==null?"role:"+user.Role:await db.Scalar(
            "select 'post:'||post_id::text from users where login=@login",new{user.Login});
        if(input!=null)await Save(db,scope,input,self);
        var own=await db.One("select * from desk_settings where owner=@self",new{self});
        var inherited=await db.One("select layout from desk_settings where owner=@post",new{post});
        var personal=own?["layout"]?.Deserialize<DeskLayout>(Wire);
        var layout=personal??inherited?["layout"]?.Deserialize<DeskLayout>(Wire);
        var views=own?["views"]?.Deserialize<DeskView[]>(Wire)??[];
        var defaults=DeskPolicy.Widgets(scope.Access!=null);
        var fallback=new DeskLayout(defaults,["orders","feed","reports","stock","qc","purchase"]);
        DeskLayout Filter(DeskLayout value)=>value with {Links=value.Links.Where(scope.Can).ToArray()};
        var posts=new JsonArray();
        if(user.Role=="admin")
        {
            var system=People.Roles.Select(t=>new{id="role:"+t.Key,name=t.Value}).ToArray();
            var rows=await db.Scalar("""
                select coalesce(json_agg(r order by id),'[]')::text from (
                  select x.*,coalesce(d.revision,0) revision,d.layout from (
                    select * from jsonb_to_recordset(@roles::jsonb) as p(id text,name text)
                    union all select 'post:'||id::text,name from access_posts
                  ) x left join desk_settings d on d.owner=x.id
                ) r
                """,new{roles=JsonSerializer.Serialize(system)});
            posts=JsonNode.Parse(rows)!.AsArray();
            foreach(var row in posts)
            {
                string id=row!["id"]!.GetValue<string>();
                var keys=id.StartsWith("role:")?AccessPolicy.Menus.Keys.Where(k=>WorkspaceMenu.Visible(k,id[5..],null,scope.Now)):AccessPolicy.Menus.Keys;
                row["menus"]=JsonSerializer.SerializeToNode(keys);
            }
        }
        await tx.CommitAsync(ct);
        return new {revision=own?.Int("revision")??0,personal=personal!=null,post,
            inherited=inherited?["layout"]!=null,layout=Filter(layout??fallback),posts,
            views=views.Where(v=>scope.Allows(v.Query)).ToArray(), kinds=DeskPolicy.Kinds.Where(scope.Can).ToArray(),
            zones=scope.Access?.Zones??AllZones};
    }

    // Each projection applies its own permission boundary before filtering, ordering and paging.
    static string Source(string k)=>k switch
    {
        "orders"=>"""
          select 'orders'::text kind,o.code,p.name,o.state status,o.day,l.name place,o.plan::numeric qty,
              o.product reference,'箱'::text unit
          from orders o join products p on p.code=o.product join lines l on l.id=o.line
          where (@full or o.line=any(@lines)) and (@line=0 or o.line=@line)
          """,
        "qc"=>"""
          select 'qc'::text kind,b.code,p.name,b.state status,b.started::date as day,l.name place,b.qty::numeric qty,
              b.wo reference,'箱'::text unit
          from batches b join orders o on o.code=b.wo join products p on p.code=o.product join lines l on l.id=o.line
          where (@full or o.line=any(@lines)) and (@line=0 or o.line=@line)
          """,
        "stock"=>"""
          select 'stock'::text kind,l.code,m.name,
              case when l.frozen then '已冻结' when upstream_frozen(l.code) then '上游冻结'
                   when l.expires<current_date then '已过期' when l.expires<=current_date+s.warning then '临期' else '正常' end status,
              l.expires as day,l.zone place,l.qty,l.material||' · '||l.supplier reference,m.unit
          from lots l join materials m on m.code=l.material cross join stock_policy s
          where (@full or l.zone=any(@zones)) and (@zone='' or @zone=l.zone)
          """,
        "purchase"=>"""
          select 'purchase'::text kind,o.code,m.name,o.status,o.due as day,o.zone place,o.qty,
              o.material||' · '||o.supplier reference,m.unit
          from purchase_orders o join materials m on m.code=o.material
          where o.zone=any(@zones) and (@zone='' or o.zone=@zone)
          """,
        _=>throw AccessProfile.Denied()
    };

    const string Filters = """
               where (@status='' or status=@status)
               and (@start::date is null or day>=@start) and (@endday::date is null or day<=@endday)
               and (@min::numeric is null or qty>=@min) and (@max::numeric is null or qty<=@max)
               and (@query='' or strpos(lower(concat_ws(' ',code,name,reference,place,status)),lower(@query))>0)
               """;

    public async Task<JsonObject> Search(Staff user,DeskQuery q,CancellationToken ct)
    {
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        var scope=await Authorize(db,user,false);
        scope.Check(q);
        var sources=DeskPolicy.Kinds.Where(k=>scope.Can(k)&&(q.Kind==""||q.Kind==k)).Select(Source).ToArray();
        if(sources.Length==0)throw AccessProfile.Denied();
        // Sort is restricted to the fixed aliases in DeskPolicy. Search text is always a parameter.
        var order=$"{q.Sort} {(q.Desc?"desc":"asc")} nulls last,kind,code";
        var sql=$"""
            with entries as ({string.Join("\nunion all\n",sources)}), slice as materialized (
              select * from entries {Filters}
              order by {order} offset @skip limit 26
            )
            select (select count(*)>25 from slice) more,
              coalesce((select json_agg(x) from (select * from slice order by {order} limit 25) x),'[]') items
            """;
        return await db.Get(sql,new{full=scope.Access==null, lines=scope.Access?.Lines??[],zones=scope.Access?.Zones??AllZones,
            query=q.Q.Trim(),q.Status,line=q.Line??0,q.Zone,start=q.From,endday=q.To,q.Min,q.Max,skip=q.Page*25});
    }
}
