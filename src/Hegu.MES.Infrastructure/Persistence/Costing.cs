namespace Hegu.MES.Infrastructure;

using Npgsql;
using NpgsqlTypes;

sealed partial class Finance
{
    // Stream accepted receipts and effective inventory movements in posting order.
    // Keep one running value per material and per batch/material, never a scan list.
    const string Movements = """
        with costs as materialized (select * from current_cost_inputs),
        stock as (
         select l.*,i.verdict,coalesce(i.inspected,l.received_at,'-infinity') valued,
          w.batch source,p.price po_price
         from lots l left join incoming_lots i on i.lot=l.code left join purchase_orders p on i.po=p.code
          left join wip_lots w on w.lot=l.code
         where i.verdict is null or i.verdict in ('历史批次','合格')
        )
        select l.material,'入库' movement,l.received units,l.source process,
          case when l.source is null then coalesce(l.po_price,c.price)*l.received
               when locked.batch is not null then locked.actual
               else f.labor+f.overhead+sh.labor+sh.depreciation+sh.water+sh.power+sh.gas+sh.steam end amount,
          l.valued posted,0 priority,l.code tie,locked.batch is not null carried
        from stock l left join costs c on c.kind='批号价' and c.target=l.code
        left join costs f on f.kind='加工费' and f.target=l.source
        left join cost_shares sh on sh.batch=l.source
        left join locked_costs locked on locked.batch=l.source
        union all
        select l.material,e.action,e.qty,e.batch,null,e.at,1,e.id,false
        from events e join stock l on l.code=e.lot
        where e.action in ('feed','sync','correct','reconcile','remainder','review','supplierReturn','groupShip','groupBack')
          and e.qty<>0 and not exists(select 1 from events u where u.action='undoFeed' and u.original_id=e.id)
        order by posted,priority,tie
        """;

    async Task<CostBook> Evaluate()
    {
        var book=new CostBook();
        await using var cmd=new NpgsqlCommand(Movements,connection){ CommandTimeout=120 };
        await using var reader=await cmd.ExecuteReaderAsync();
        while(await reader.ReadAsync())
        {
            var material=reader.GetString(0);
            var qty=reader.GetDecimal(2);
            var pool=book.Stock(material);
            var action=reader.GetString(1);
            switch(action)
            {
                case "入库":
                    decimal? amount=reader.IsDBNull(4)?null:reader.GetDecimal(4);
                    if(!reader.IsDBNull(3) && !reader.GetBoolean(8))amount=book.ProcessAmount(reader.GetString(3),amount);
                    pool.Add(qty,amount);
                    break;
                case "review" when qty>0: pool.Add(qty,pool.Price*qty); break;
                case "review": pool.Take(-qty); break;
                case "groupBack": pool.Add(qty,pool.Price*qty); break;
                case "groupShip": case "supplierReturn": pool.Take(qty); break;
                default:
                    book.Consume(reader.GetString(3),material,action=="remainder"?-qty:qty);
                    break;
            }
        }
        return book;
    }

    public async Task<int> Calculate(string code,string actor,string note)
    {
        await Fence();
        var book=await Evaluate();
        await db.Exec("insert into cost_runs(code,actor,note,created) values(@code,@actor,@note,clock_timestamp())",new {code,actor,note});
        await db.Exec("create temp table cost_work(batch text,material text,qty numeric,amount numeric) on commit drop");
        await using(var writer=await connection.BeginBinaryImportAsync("copy cost_work(batch,material,qty,amount) from stdin (format binary)"))
        {
            async Task Write(string batch,string mat,MovingCost line)
            {
                await writer.StartRowAsync();
                await writer.WriteAsync(batch,NpgsqlDbType.Text);
                await writer.WriteAsync(mat,NpgsqlDbType.Text);
                await writer.WriteAsync(line.Quantity,NpgsqlDbType.Numeric);
                if(line.Amount is decimal value) await writer.WriteAsync(value,NpgsqlDbType.Numeric);
                else await writer.WriteNullAsync();
            }
            foreach(var (mat,pool) in book.Stocks) await Write("",mat,pool);
            foreach(var (batch,uses) in book.Used)
                foreach(var (mat,part) in uses) await Write(batch,mat,part);
            await writer.CompleteAsync();
        }
        await db.Exec("""
          insert into cost_stocks(run,material,qty,price)
          select @code,material,qty,round(amount/nullif(qty,0),6) from cost_work where batch=''
          """,new {code});
        return await db.Exec("""
          with costs as materialized (select * from current_cost_inputs),
          items as (
            select u.batch,u.material,u.name,u.unit,u.kind,u.gross,u.returned,u.net,u.standard,u.variance,u.packaging_loss_pct,c.price,
             round((u.net-u.standard)*c.price,2) usage_delta,
             round(w.amount-u.net*c.price,2) price_delta,
             case when u.net=0 and coalesce(w.qty,0)=0 then 0 when u.net=w.qty then w.amount end actual,
             u.standard*c.price expected
            from batch_usage u join batches b on b.code=u.batch and b.closed is not null
            left join cost_work w on w.batch=u.batch and w.material=u.material
            left join costs c on c.kind='标准价' and c.target=u.material
          ), totals as (
            select batch,case when bool_and(actual is not null) then sum(actual) end materials,
              case when bool_and(expected is not null) then sum(expected) end baseline,
              jsonb_agg(to_jsonb(i) order by material) inputs
            from items i group by batch
          )
          insert into cost_results(run,batch,wo,product,qty,closed,actual,standard,detail)
          select @code,b.batch,b.wo,b.product,b.qty,b.closed,
            round(t.materials+f.labor+f.overhead+sh.labor+sh.depreciation+sh.water+sh.power+sh.gas+sh.steam,2),round(t.baseline+b.qty*f.price,2),
            jsonb_build_object('materials',round(t.materials,2),'baseline',round(t.baseline,2),
             'labor',f.labor,'overhead',f.overhead,'rate',f.price,'inputs',t.inputs,
             'allocation',to_jsonb(sh),'processing_delta',round(f.labor+f.overhead+sh.labor+sh.depreciation+sh.water+sh.power+sh.gas+sh.steam-b.qty*f.price,2),
             'input',b.input_kg,'output',b.output_kg,'scrap',b.scrap_kg,'loose',b.loose_kg,
             'loss',b.input_kg-b.output_kg-b.loose_kg,'yield',b.yield_pct)
          from production_totals b join cost_shares sh on sh.batch=b.batch left join totals t on b.batch=t.batch
          left join costs f on f.kind='加工费' and f.target=b.batch
          where b.closed is not null and not exists(select 1 from locked_costs l where l.batch=b.batch)
          union all
          select @code,batch,wo,product,qty,closed,actual,standard,detail from locked_costs
          """,new {code});
    }
}
