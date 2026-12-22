namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;

static class LaunchTrace
{
    public static async Task<JsonObject> Read(NpgsqlDataSource source,Staff actor,string po,CancellationToken ct)
    {
        if(actor.Role!="admin")throw AccessProfile.Denied();
        if(string.IsNullOrWhiteSpace(po) || po.Length>80)throw new Rule("请填写完整采购单号");
        await using var conn=await source.OpenConnectionAsync(ct);
        var result=await new Db(conn, ct).One("""
            select p.code,p.supplier,p.material,p.status,p.qty,p.received,p.due,
             b.payable,b.posted,b.paid,b.balance,b.current_bill,
             coalesce((select json_agg(f order by created desc) from (
                select ticket,kind,version,status,created from wf_cases
                where reference<>'' and reference=p.code order by created desc limit 20) f),'[]') approvals,
             coalesce((select json_agg(t order by lot) from (
                select lot,verdict from incoming_lots where po=p.code order by lot limit 20) t),'[]') receipts,
             coalesce((select json_agg(a order by seq desc) from (
                select seq,kind,amount,booked,reference from ap_entries where po=p.code order by seq desc limit 20) a),'[]') ledger,
             coalesce((select json_agg(m order by seq desc) from (
                select e.seq,e.client,e.topic,e.status,e.changed from purchase_history h
                join erp_messages e on e.operation=h.operation where h.po=p.code order by e.seq desc limit 20) m),'[]') erp
            from purchase_orders p join ap_balances b on b.code=p.code where p.code=@po
            """,new{po=po.Trim()});
        return result??throw new Rule("当前工厂未找到该采购单",404);
    }
}
