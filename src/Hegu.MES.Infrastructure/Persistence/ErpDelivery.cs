namespace Hegu.MES.Infrastructure;

using System.Text.Json;
using System.Text.Json.Nodes;

static class ErpDelivery
{
    // Both polling clients and background push use the same leased queue. Never hold a transaction during HTTP.
    public static async Task<JsonObject> Claim(Db db,string code,bool push)
    {
        if(!await db.Exists("select 1 from erp_clients where code=@code and enabled and push=@push for share",new{code,push}))return new();
        await db.Exec("""
            insert into erp_heartbeat values(@code,now()) on conflict(client)
            do update set seen=now() where erp_heartbeat.seen<now()-interval '30 seconds'
            """,new{code});
        var stale=await db.Scalar("""
            update erp_messages set status='待处理',reason='多次未收到回执，请核对 ERP 入账结果',
                changed=now(),revision=revision+1,lease=null
            where seq in (select seq from erp_messages where client=@code and due<=now() and status='发送中'
                and attempts>=@limit order by seq limit 1 for update skip locked)
            returning id
            """,new{code,limit=ErpPolicy.MaxAttempts});
        if(stale!="")await ErpStore.Log(db,code,"系统","timeout",stale,"待处理","多次未收到回执");
        var result=await db.Scalar("""
            with candidate as (
                select m.seq from erp_messages m join erp_clients c on m.client=c.code
                where c.enabled and c.push=@push and m.client=@code and m.due<=now() and m.attempts<@limit
                  and m.status in ('待发送','发送中','待重试')
                  and not exists(select 1 from erp_messages prior where prior.client=m.client
                       and prior.seq<m.seq and prior.status<>'已对账' and
                       ((m.topic='finance' and prior.topic='finance') or
                        (m.payload->>'po' is not null and prior.payload->>'po'=m.payload->>'po') or
                        (m.payload->>'batch' is not null and prior.payload->>'batch'=m.payload->>'batch')))
                order by m.due,m.seq limit 1 for update of m skip locked
            ), assigned as (
                update erp_messages m set lease=gen_random_uuid(),status='发送中',due=now()+interval '60 seconds',
                  attempts=attempts+1,attempts_total=attempts_total+1,revision=revision+1,changed=now()
                from candidate where m.seq=candidate.seq
                returning m.id,m.topic,m.operation,m.lease,m.client,m.payload,m.due,m.attempts_total
            )
            select (to_jsonb(a)||jsonb_build_object('adapter',c.adapter))::text from assigned a join erp_clients c on a.client=c.code
            """,new{code,push,limit=ErpPolicy.MaxAttempts});
        return result==""?new JsonObject():JsonNode.Parse(result)!.AsObject();
    }

    public static async Task<JsonObject> Confirm(Db db,string code,ErpAck ack)
    {
        if(ack.Id==Guid.Empty || ack.Lease==Guid.Empty || ack.Accepted==null || ack.Document?.Length>100 ||
           ack.Error?.Length>200 || ack.Document?.Any(char.IsControl)==true || ack.Currency?.Length>8)
            throw new Rule("请核对回执编号、状态和单据");
        var evidence=JsonSerializer.Serialize(ack);
        var row=await db.One("""
            select payload,topic,status,attempts,evidence=@evidence::jsonb same,due>=now() valid
            from erp_messages where client=@code and id=@id and lease=@lease for update
            """,new{code,ack.Id,ack.Lease,evidence})??throw new Rule("消息不存在或领取凭证已失效",409);
        JsonObject Result(string state)=>new(){["id"]=ack.Id.ToString(),["status"]=state};
        if(row.Str("status")!="发送中" && row.Flag("same"))return Result(row.Str("status"));
        if(row.Str("status")!="发送中" || !row.Flag("valid"))throw new Rule("领取超时或回执内容冲突",409);
        string status,reason;
        var topic=row.Str("topic");
        var remote=ack.Document?.Trim()??"";
        var count=row.Int("attempts");
        if(ack.Accepted==false){
            reason=string.IsNullOrWhiteSpace(ack.Error)?"对端拒绝接收":ack.Error;
            status=count>=ErpPolicy.MaxAttempts?"待处理":"待重试";
        }else{
            if(remote=="")throw new Rule("请提供 ERP 回执单号");
            bool money=topic=="finance";
            var expected=row["payload"]!.AsObject().Num(money?"amount":"qty");
            reason=ErpPolicy.CheckEvidence(topic,expected,money?ack.Amount:ack.Qty,ack.Currency);
            // Serialize two different messages that present the same ERP document.
            // The following statement then sees the winner even under concurrent confirmations.
            if(reason=="")await db.Exec("""
                select pg_advisory_xact_lock(hashtextextended(@code||':'||@topic||':'||@remote,38))
                """,new{code,topic,remote});
            if(reason=="" && await db.Exists("""
                 select 1 from erp_messages where client=@code and topic=@topic and remote=@remote and status='已对账'
                 """,new{code,topic,remote}))reason="对端单号已关联其他消息";
            status=reason==""?"已对账":"有差异";
        }
        await db.Exec("""
            update erp_messages set status=@status,remote=nullif(@remote,''),evidence=@evidence::jsonb,
               reason=@reason,revision=revision+1,changed=now(),due=now()+@delay*interval '1 second'
            where id=@id
            """,new{status,remote,evidence,reason,ack.Id,delay=ErpPolicy.Delay(count)});
        if(status!="已对账")
        {
            var info=ack.Accepted==true ? $"{reason} · {remote} · {ack.Qty} / {ack.Amount} {ack.Currency}" : reason;
            await ErpStore.Log(db,code,"ERP","exception",ack.Id.ToString(),status,info);
        }
        return Result(status);
    }
}
