namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;

sealed class MetrologyDesk(NpgsqlDataSource source,bool demo)
{
    public async Task<object> Preview(Staff user,TerminalIdentity client,WeighingQuery query,CancellationToken ct)
    {
        var body=new JsonObject {["batch"]=query.Batch,["device"]=query.Device,["lot"]=query.Lot,["terminal"]=client.Browser};
        var batch=body.Need("batch");
        var lot=body.Need("lot");
        var device=body.Need("device");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn,ct);
        if(!await user.Valid(db,demo))throw AccessProfile.Denied();
        var right=user.Role=="custom"?await ScopedAccess.Check(db,user,"feed",body):null;
        Permissions.Authorize(right?.Template??user.Role,"feed");
        await Terminals.Check(db,user,client,"feed",body);
        var stock=new StockRepository(db);
        var basis=await stock.Basis(batch,lot,device);
        var scales=basis.Units.Any(u=>u.Name=="g") ? await stock.AvailableScales(batch) : new JsonArray();
        var result=query.Reading==null?null:(await new WeighMaterial(stock).Preview(basis,batch,query.Reading)).Result;
        var history=JsonNode.Parse(await db.Scalar("""
            select coalesce(json_agg(h),'[]') from (
              select e.at,e.actor,e.id,e.qty,w.evidence,w.machine,w.observed,
                exists(select 1 from events u where u.original_id=e.id and u.action='undoFeed') reversed
              from events e join weighings w on w.operation=e.id
              where e.batch=@batch and e.device=@device and e.lot=@lot order by e.at desc,e.id desc limit 20
            ) h
            """,new {batch,lot,device}));
        if(right?.Until<=DateTimeOffset.UtcNow)throw AccessProfile.Denied();
        return new {basis,scales,result,history};
    }

    public async Task<object> Policies(Staff user,string? q,MeasurePolicyRequest? request,CancellationToken ct)
    {
        if(user.Role!="admin")throw AccessProfile.Denied();
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn,ct);
        if(!await user.Valid(db,demo,request!=null))throw AccessProfile.Denied();
        var factory=await db.Scalar("select site from group_identity");
        if(request==null)
        {
            if(q?.Length>100)throw new Rule("检索词过长");
            var rows=await db.Scalar("""
                select coalesce(json_agg(r),'[]') from (
                  select m.code,m.name,m.unit,m.kg,p.revision,p.tolerance,p.piece,p.units,p.actor,p.created,p.note
                  from materials m left join lateral (select * from measure_policies where material=m.code
                    order by revision desc limit 1) p on true
                  where @term='' or strpos(lower(m.code||' '||m.name),lower(@term))>0
                  order by m.code=@term desc,m.code limit 100
                ) r
                """,new{term=q?.Trim()??""});
            return new {factory,rows=JsonNode.Parse(rows),pieces=MeasureBasis.Pieces};
        }
        var r=request;
        if(r.Factory!=factory || r.Id==Guid.Empty || string.IsNullOrWhiteSpace(r.Material) || r.Revision<0 ||
            r.Note?.Trim().Length is not (>=4 and <=200) || r.Note.Any(char.IsControl) || r.Piece==null)
            throw new Rule("请核对工厂、物料、版本、操作号及 4 至 200 字变更说明");
        var row=await db.Get("select unit,kg from materials where code=@material for update",new{r.Material});
        var args=new {r.Material,r.Revision,r.Id,actor=user.Login,tolerance=MeasureBasis.Read(r.Tolerance),note=r.Note.Trim(),r.Piece,r.Count};
        if(await db.Exists("""
            select 1 from measure_policies where operation=@id and actor=@actor and material=@material
              and revision=@revision+1 and tolerance=@tolerance and piece=@piece and units=@count and note=@note
            """,args))return new {revision=r.Revision+1};
        MeasureBasis.Create(r.Material,row.Str("unit"),row.Num("kg"),1,1,args.tolerance,r.Revision,r.Piece,r.Count);
        if(await db.Exec("""
            insert into measure_policies(material,revision,operation,actor,tolerance,piece,units,note)
            select @material,@revision+1,@id,@actor,@tolerance,@piece,@count,@note
              where @revision=(select coalesce(max(revision),0) from measure_policies where material=@material)
            on conflict do nothing
            """,args)!=1)throw new Rule("配置版本或操作号冲突，请刷新后重试",409);
        await tx.CommitAsync(ct);
        return new {revision=r.Revision+1};
    }
}
