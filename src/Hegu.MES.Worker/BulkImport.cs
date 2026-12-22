using Npgsql;
using NpgsqlTypes;
using System.Security.Cryptography;

static class BulkImport
{
    // Local temp tables belong to the locked worker connection. Reopen the immutable
    // source on confirmation to validate against current business state.
    public static async Task Stage(TransferTask task)
    {
        var db = task.Db;
        var source = task.Data.Need("source");
        await using var input = new FileStream(TransferStorage.FilePath(source), FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
        if (Convert.ToHexString(await SHA256.HashDataAsync(input, task.Stop)) != task.Data.Need("digest")) throw new Rule("源文件校验不符，请重新上传");
        input.Position = 0;
        await db.Exec("create temp table incoming(n int,k text,code text,name text,sku text,qty text,made text,d text,zone text,line text)");
        using var rows = WorkbookInput.Rows(input).GetEnumerator();
        var batch = TransferStorage.Setting("MES_COPY_ROWS", 5000, 500, 20000);
        while (rows.MoveNext())
        {
            await using (var writer = await task.Connection.BeginBinaryImportAsync("copy incoming from stdin (format binary)", task.Stop))
            {
                do
                {
                    var (n, cells) = rows.Current;
                    writer.StartRow();
                    writer.Write(n, NpgsqlDbType.Integer);
                    foreach (var cell in cells) writer.Write(cell, NpgsqlDbType.Text);
                    task.Total++;
                } while (task.Total % batch != 0 && rows.MoveNext());
                await writer.CompleteAsync(task.Stop);
            }
            await task.Progress(task.Data.Str("stage") == "入账" ? 0 : task.Total);
        }
        await db.Exec("""
          analyze incoming;
          create temp table checked as
          with parsed as (
            select i.*,
              case when d ~ '^[2-9][0-9]{3}-[0-9]{2}-[0-9]{2}$' and pg_input_is_valid(d,'date') then d::date end as day,
              case when made ~ '^[2-9][0-9]{3}-[0-9]{2}-[0-9]{2}$' and pg_input_is_valid(made,'date') then made::date end prod,
              case when qty ~ '^[0-9]+(\.[0-9]+)?$' then qty::numeric end amount,
              case when line ~ '^[0-9]{1,6}$' then line::int end ln,
              count(*) over(partition by k,case when k in ('客户','供应商') then name else code end) copies
            from incoming i
          )
          select p.*,m.days,case when p.zone in ('','自动分库') then case when m.kind='包材' then '包材库' else '原料库' end else p.zone end dest,
          case
            when copies>1 then '表内重复'
            when k in ('客户','供应商') then case
              when length(p.name) not between 1 and 200 then '客商名称无效'
              when p.code||sku||p.qty||p.made||d||p.zone||p.line<>'' then '请清空客商无关列'
              when a.name is not null then '客商已存在' end
            when k not in ('期初库存','计划工单') then '不支持的类型'
            when length(p.code) not between 1 and 80 or p.code ~ '[[:cntrl:]/\\]' then '批号或工单号无效'
            when amount is null or amount<=0 or amount>10000000 or amount<>round(amount,3) then '数量无效'
            when p.day is null or p.day>date '9998-12-31' then '收货日或计划日无效'
            when k='期初库存' then case
              when length(p.name) not between 1 and 200 or p.line<>'' then '请填写供应商并清空产线'
              when l.code is not null then '批号已存在'
              when m.code is null then '物料未建档'
              when iq.item is not null then '已启用 IQC，请按采购单收货'
              when m.kind='半成品' then '半成品须通过生产结批入库'
              when prod is null or prod>p.day or p.day>current_date or prod+m.days<current_date then '生产日、收货日或有效期异常'
              when p.zone not in ('','自动分库') and (case when m.kind='包材' then p.zone<>'包材库' else p.zone not in ('原料库','冷库') end) then '仓区错误' end
            else case
              when p.name||p.made||p.zone<>'' then '请清空计划工单无关列'
              when amount<>trunc(amount) then '工单箱数须为整数'
              when o.code is not null then '工单号已存在'
              when b.rules->>'plmStopped'='true' then '产品已停用'
              when b.code is null or g.id is null then '产品或产线未建档' end
          end problem
          from parsed p left join materials m on m.code=p.sku left join products b on b.code=p.sku
          left join q_current iq on iq.stage='IQC' and iq.item=p.sku and iq.enabled
          left join partners a on a.kind=p.k and a.name=p.name left join lots l on l.code=p.code
          left join orders o on o.code=p.code left join lines g on g.id=p.ln;
          create unique index checked_n on checked(n);
          analyze checked
          """);
        task.Errors = int.Parse(await db.Scalar("select count(*) from checked where problem is not null"));
        if (task.Errors > 0)
        {
            await BulkExport.Stream(task, task.Connection, "select n,problem,k,code,name,sku,qty,made,d,zone,line from checked where problem is not null order by n",
                ["原行号", "原因", "类型", "批号或工单号", "客商名称", "物料或产品编码", "数量", "生产日期", "收货日或计划日", "仓区", "产线号"], false, null, true);
        }
    }
    public static async Task Apply(TransferTask task)
    {
        var db = task.Db;
        await db.Exec("set local lock_timeout='2s'");
        // Fence each distinct SKU for the commit, not each spreadsheet row.
        await db.Exec("""
           select code from products where code in (select sku from checked where k='计划工单') order by code for share;
           select code from materials where code in (select sku from checked where k='期初库存') order by code for share
           """);
        if(await db.Exists("""
           select 1 from checked c join products p on p.code=c.sku where c.k='计划工单' and p.rules->>'plmStopped'='true'
           union all select 1 from checked c join q_current iq on iq.stage='IQC' and iq.item=c.sku and iq.enabled
              where c.k='期初库存' limit 1
           """))throw new Rule("产品已停用或物料已启用来料检验，请重新预检");
        if (await db.Exists("""
           select 1 from checked c left join materials m on m.code=c.sku
           where k='期初库存' and (c.days is distinct from m.days or c.prod+m.days<current_date or c.day>current_date) limit 1
           """)) throw new Rule("档案或日期已变，请重新预检");
        var id = task.Id.ToString();
        var actor = task.Staff.Login;
        var name = task.Staff.Name;
        var note = task.Data.Need("note");
        var total = task.Total;
        await db.Exec("""
        -- Avoid queuing a version trigger for each of up to a million rows. Publish
        -- the four invalidations once, only after the actual writes have finished.
        set local mes.bulk_transfer='yes';
        insert into partners(kind,name) select k,name from checked where k in ('客户','供应商') order by k,name;
        insert into partners(kind,name) select distinct '供应商',name from checked where k='期初库存' order by name on conflict do nothing;
        """);
        // Keep one atomic transaction, but avoid monopolising WAL bandwidth. Each
        // chunk is fenced by a separate queue update, so cancellation rolls it all back.
        int after = 0;
        var size = TransferStorage.Setting("MES_COPY_ROWS", 5000, 500, 20000);
        for (int written = 0; written < total; written += size)
        {
            var last = int.Parse(await db.Scalar("select max(n) from (select n from checked where n>@after order by n limit @size) r", new { after, size }));
            await db.Exec("""
        insert into lots(code,material,supplier,made,expires,received,qty,zone,received_at)
          select code,sku,name,prod,prod+days,amount,amount,dest,day::timestamp at time zone 'Asia/Shanghai'
          from checked where n>@after and n<=@last and k='期初库存' order by code;
        insert into orders(code,line,product,plan,day)
          select code,ln,sku,amount::int,day from checked where n>@after and n<=@last and k='计划工单' order by code;
        insert into events(id,action,actor,full_name,device,wo,lot,qty,note)
          select @id||'.'||n,'businessRow',@actor,@name,'WORKER',case when k='计划工单' then code end,
            case when k='期初库存' then code end,coalesce(amount,0),concat_ws(' · ',k,nullif(sku,''),nullif(name,''),day,@note)
          from checked where n>@after and n<=@last;
        """, new { id, actor, name, note, after, last });
            after = last;
            await task.Progress(Math.Min(written + size, total));
            await Task.Delay(25, task.Stop);
        }
        await db.Exec("""
        insert into events(id,action,actor,full_name,device,qty,note)
          values(@id,'businessImport',@actor,@name,'WORKER',0,'批量导入 '||@total||' 行 · '||@note);
        set local mes.bulk_transfer='no';
        update sync_version set versions=versions||jsonb_build_object('partners',gen_random_uuid(),'orders',gen_random_uuid(),
          'lots',gen_random_uuid(),'events',gen_random_uuid()) where singleton;
        select pg_notify('hegu_change',current_schema())
        """, new { id, actor, name, note, total });
    }
}
