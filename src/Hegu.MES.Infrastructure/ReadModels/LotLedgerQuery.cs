namespace Hegu.MES.Infrastructure;

using System.Text.Json;
using Npgsql;

internal static class LotLedgerQuery
{
    public static async Task<LotLedger> Read(NpgsqlDataSource db, string lot, string? before, int size, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(lot) || lot.Length > 200 || before?.Length > 220 || size is < 1 or > 100)
            throw new Rule("请核对物料批号、分页位置或每页条数");
        await using var cmd = db.CreateCommand("""
            with cursor_row as (
                select at,id from lot_movements where lot=@lot and id=@before
            ), page as (
                select id,at,action,batch,actor,device,qty,warehouse,line,consumed,note
                from lot_movements
                where lot=@lot and (@before='' or (at,id)<(select at,id from cursor_row))
                order by at desc,id desc limit @take
            )
            select json_build_object('asOf',statement_timestamp(),'material',l.material,'name',m.name,'unit',m.unit,
                'zone',l.zone,'balance',row_to_json(b),'entries',
                (select coalesce(json_agg(p order by p.at desc,p.id desc),'[]') from page p))::text,
                @before='' or exists(select 1 from cursor_row)
            from lot_balance(@lot) b join lots l on l.code=b.lot join materials m on m.code=l.material
            """);
        cmd.Parameters.AddWithValue("lot", lot.Trim());
        cmd.Parameters.AddWithValue("before", before ?? "");
        cmd.Parameters.AddWithValue("take", size + 1);
        await using var reader = await cmd.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) throw new Rule("未找到物料批号", 404);
        if (!reader.GetBoolean(1)) throw new Rule("分页位置不属于该批号，请刷新", 409);
        var page = JsonSerializer.Deserialize<LotLedger>(reader.GetString(0), JsonSerializerOptions.Web)!;
        return page.Entries.Length <= size ? page : page with { Entries = page.Entries[..size], Next = page.Entries[size - 1].Id };
    }
}
