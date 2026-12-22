namespace Hegu.MES.Infrastructure;

using System.Globalization;
using System.Text.Json.Nodes;
using Npgsql;

// The preview runs the same writes in a transaction which is always rolled back.
static class BusinessImport
{
    public static async Task<JsonObject> Preview(NpgsqlDataSource source, Staff staff, bool demo, JsonObject body, CancellationToken ct)
    {
        await using var conn = await source.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync();
        var db = new Db(conn);
        if (!await staff.Valid(db, demo, true)) throw new Rule("账号状态已变更，请重新登录", 401);
        var result = await BusinessImport.Process(db, staff, body, true);
        await tx.RollbackAsync();
        return result;
    }
    static DateOnly Day(JsonObject row, string key) =>
        DateOnly.TryParseExact(row.Str(key), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day.Year is >= 2000 and <= 9998
          ? day : throw new Rule("日期应为 yyyy-MM-dd");

    static string Code(JsonObject item)
    {
        var code = item.Need("code");
        if (code.Length > 80 || code.Any(char.IsControl) || code.Contains('/') || code.Contains('\\'))
            throw new Rule("批号或工单号最长 80 字，不能含斜杠或控制字符");
        return code;
    }

    static async Task Insert(Db db, JsonObject item, string id, Staff staff, string device, string reason)
    {
        string? lot = null, wo = null;
        var kind = item.Need("kind");
        decimal qty = 0;
        var detail = kind;
        string[] unused = kind switch
        {
            "客户" or "供应商" => ["code", "sku", "qty", "made", "day", "zone", "line"],
            "期初库存" => ["line"],
            "计划工单" => ["made", "name", "zone"],
            _ => []
        };
        if (unused.Any(k => item.Str(k) != "")) throw new Rule($"请清空与{kind}无关的列，检查是否错位");
        switch (kind)
        {
            case "客户":
            case "供应商":
                var name = item.Need("name");
                await db.Exec("insert into partners(kind,name) values(@kind,@name)", new { kind, name });
                detail += " · " + name;
                break;
            case "期初库存":
                lot = Code(item);
                var material = item.Need("sku"); var supplier = item.Need("name");
                var made = Day(item, "made"); var received = Day(item, "day");
                if (made > received) throw new Rule("生产日晚于收货日");
                if (!decimal.TryParse(item.Str("qty"), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out qty)
                  || qty <= 0 || qty > 10000000 || decimal.Round(qty, 3) != qty) throw new Rule("库存数量应为正数，最多三位小数");
                var category = await db.Scalar("select kind from materials where code=@material", new { material });
                if (category == "半成品") throw new Rule("半成品须通过生产结批入库");
                if (category == "") throw new Rule("物料编码未建档");
                var zone = WarehousePolicy.Zone(item.Str("zone"), category);
                if (await db.Exec("""
                  insert into lots(code,material,supplier,made,expires,received,qty,zone,received_at)
                  select @lot,code,@supplier,@made,@made+days,@qty,@qty,@zone,@received::timestamp at time zone 'Asia/Shanghai'
                  from materials where code=@material and @received<=current_date and @made+days>=current_date
                  """, new { lot, supplier, made, qty, zone, material, received }) != 1)
                    throw new Rule("收货日晚于今天或物料已过期");
                await new QualityManagement(db).CheckDirectReceipt(material,lot);
                await new Inventory(db).Partner("供应商", supplier);
                detail += $" · {material} · {supplier} · {zone} · {received:yyyy-MM-dd}";
                break;
            case "计划工单":
                wo = Code(item); var product = item.Need("sku"); var line = item.Int("line");
                await new Development(db).EnsureAvailable(product);
                var day = Day(item, "day"); qty = item.Int("qty");
                if (await db.Exec("""
                  insert into orders(code,line,product,plan,day)
                  select @wo,l.id,p.code,@qty,@day from lines l cross join products p where p.code=@product and l.id=@line
                  """, new { wo, line, product, qty = (int)qty, day }) != 1) throw new Rule("产线或产品编码不存在");
                detail += $" · {line} 号线 · {product} · {day:yyyy-MM-dd}";
                break;
            default: throw new Rule("类型应为客户、供应商、期初库存或计划工单");
        }
        await db.Exec("""
          insert into events(id,action,actor,full_name,device,wo,lot,qty,note)
          values(@id,'businessRow',@actor,@fullName,@device,@wo,@lot,@qty,@note)
          """, new { id, actor = staff.Login, fullName = staff.Name, device, wo, lot, qty, note = detail + " · " + reason });
    }

    public static async Task<JsonObject> Process(Db db, Staff staff, JsonObject p, bool preview)
    {
        if (staff.Role == "custom") (await ScopedAccess.Load(db, staff)).Authorize("businessImport", DateTimeOffset.UtcNow);
        else if (staff.Role != "admin") throw new Rule("仅管理员可导入业务数据", 403);
        if (p["items"] is not JsonArray items || items.Count is < 1 or > 1000) throw new Rule("每批导入 1 至 1000 行");
        var prefix = preview ? Guid.NewGuid().ToString() : p.Need("id");
        var device = p.Need("device"); var reason = preview ? "预检" : p.Need("note");
        var errors = new JsonArray();
        // Partners precede their opening lots, regardless of spreadsheet order.
        var indexed = items.Select((row, i) => (row, i)).OrderBy(pair => pair.row is JsonObject o && o.Str("kind") is "客户" or "供应商" ? 0 : 1);
        foreach (var (row, i) in indexed)
        {
            if (preview) await db.Exec("savepoint import_line");
            string? error = null;
            try
            {
                if (row is not JsonObject item) throw new Rule("无效行");
                await Insert(db, item, prefix + "." + (i + 1), staff, device, reason);
            }
            catch (Rule ex) { error = ex.Message; }
            catch (PostgresException ex) when (ex.SqlState.StartsWith("23") || ex.SqlState.StartsWith("22"))
            {
                error = ex.SqlState == "23505" ? "编码、批号或客商已存在" : "数值或档案不符合要求";
            }
            if (error != null)
            {
                if (!preview)
                {
                    var number = row is JsonObject data && int.TryParse(data.Str("row"), out var n) && n is >= 2 and <= 1048576 ? n : i + 2;
                    throw new Rule($"第 {number} 行 · {error}，整表未导入");
                }
                await db.Exec("rollback to savepoint import_line");
                errors.Add(new JsonObject { ["index"] = i, ["message"] = error });
            }
            if (preview) await db.Exec("release savepoint import_line");
        }
        return new JsonObject { ["count"] = items.Count, ["errors"] = errors };
    }
}
