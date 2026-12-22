namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;

sealed partial class ErpStore
{
    public async Task<JsonObject> Monitor(Staff staff,string client,string status,string query,int page,CancellationToken ct)
    {
        bool admin=staff.Role=="admin";
        if(!admin && staff.Role is not ("viewer" or "custom"))throw AccessProfile.Denied();
        if(query.Length>96 || client.Length>24 || page is <0 or >100000 ||
           status is not ("" or "待发送" or "发送中" or "已对账" or "有差异" or "待处理" or "待重试"))throw new Rule("筛选参数无效");
        await using var conn=await source.OpenConnectionAsync(ct);
        var db=new Db(conn, ct);
        var board=await db.Get("""
            with filtered as (
                select * from erp_messages where (@client='' or client=@client)
            ), listing as (
                select seq,id,operation,client,topic,status,created,changed,attempts_total,revision,due,
                  case when @admin then reason end reason,case when @admin then remote end remote,
                  case when @admin then payload-'lines' end payload,case when @admin then evidence-'Lease' end evidence
                from erp_messages where (@client='' or client=@client) and (@status='' or status=@status)
                  and (@q='' or not @admin and strpos(lower(concat_ws(' ',operation,id::text)),lower(@q))>0 or @admin and strpos(lower(concat_ws(' ',operation,id::text,case when @admin then remote end,
                    payload->>'wo',payload->>'batch',payload->>'lot',payload->>'voucher',payload->>'po')),lower(@q))>0)
                order by seq desc limit 31 offset @skip
            )
            select (select count(*) from erp_receipts where @client='' or client=@client) received,
              (select count(*) from filtered where status='已对账') matched,
              (select count(*) from filtered where status in ('待处理','有差异')) exceptions,
              (select count(*) from filtered where status in ('待发送','发送中','待重试')) pending,
              (select count(*)>30 from listing) more,
              coalesce((select json_agg(a order by code) from
                (select code,name,adapter,enabled,revision,push,scopes,h.seen,coalesce(h.seen>now()-interval '90 seconds',false) connected from erp_clients c left join erp_heartbeat h on h.client=c.code) a),'[]') clients,
              coalesce((select json_agg(a order by seq desc) from (select * from listing order by seq desc limit 30) a),'[]') messages,
              coalesce((select json_agg(a) from
                (select client,topic,reference,operation,result,created from erp_receipts
                 where @admin and (@client='' or client=@client) and (@q='' or strpos(lower(concat_ws(' ',reference,operation,
                    result->>'key',result->>'sale',result->>'po',result->>'wo')),lower(@q))>0)
                 order by created desc limit 31 offset @skip) a),'[]') receipts,
              coalesce((select json_agg(a) from
                (select client,actor,action,reference,result,detail,created from erp_log where @admin and
                   (@client='' or client=@client) and (@q='' or strpos(lower(concat_ws(' ',reference,action,actor)),lower(@q))>0)
                   order by seq desc limit 31 offset @skip) a),'[]') logs
            """,new{admin,client,status,q=query.Trim(),skip=page*30});
        return board;
    }
}
