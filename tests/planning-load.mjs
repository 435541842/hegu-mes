import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5281');
const schema = process.argv[2];
assert.match(schema, /^test_[0-9a-f]{32}$/);
execFileSync(
  'psql',
  [
    '-Xqw',
    '-h',
    '127.0.0.1',
    '-p',
    process.env.HEGU_TEST_PORT || '55437',
    '-U',
    'hegu',
    '-d',
    'postgres',
    '-v',
    'ON_ERROR_STOP=1',
  ],
  {
    input: `
 begin;
 set local search_path to "${schema}";
 set local mes.bulk_transfer='yes';
 insert into materials(code,name,kind,unit,days) values('X18','测试用料','主料','袋',365);
 insert into products(code,name,bom,rules) values('BIG18','测试成品','{X18}','{"rates":{"X18":0.125}}');
 insert into orders(code,product,line,plan,day)
 select 'MRP-LOAD-'||n,'BIG18',1+n%15,4,current_date+n%7 from generate_series(1,100000) n;
 analyze orders;
 commit;`,
  },
);
const auth = await fetch(base + '/api/v1/login', {
  method: 'POST',
  headers: { 'Content-Type': 'application/json', 'X-Mes': '1' },
  body: JSON.stringify({ login: 'admin' }),
});
const start = performance.now();
const res = await fetch(base + '/api/v1/planning?days=7', {
  headers: { Cookie: auth.headers.get('set-cookie').split(';')[0] },
});
const text = await res.text();
assert.equal(res.status, 200, text.slice(0, 200));
const { jobs, suggestions } = JSON.parse(text);
const elapsed = Math.round(performance.now() - start);
const selected = jobs.map((x) => x.job).filter((x) => x.product === 'BIG18');
assert.equal(
  selected.reduce((s, x) => s + x.count, 0),
  100000,
);
assert.equal(
  selected.reduce((s, x) => s + x.boxes, 0),
  400000,
);
assert.equal(suggestions.find((r) => r.item.code === 'X18').purchase, 50000);
assert(selected.length <= 1105);
console.log(
  'MRP load passed: 100000 work orders, 400000 boxes, 50000 units,',
  selected.length,
  'rows,',
  elapsed,
  'ms,',
  Buffer.byteLength(text),
  'bytes',
);
async function deskPage(page){
  const before=performance.now();
  const r=await fetch(base+'/api/v1/lookup',{
    method:'POST',headers:{Cookie:auth.headers.get('set-cookie').split(';')[0],'Content-Type':'application/json','X-Mes':'1'},
    body:JSON.stringify({kind:'orders',q:'MRP-LOAD-',status:'',zone:'',min:4,max:4,sort:'day',desc:true,page})
  });
  const response=await r.text();
  assert.equal(r.status,200,response.slice(0,200));
  const {items,more}=JSON.parse(response);
  assert.equal(items.length,25);
  assert.equal(more,page<3999);
  assert.ok(items.every(x=>x.qty===4 && x.code.startsWith('MRP-LOAD-')));
  console.log('Desk 100000 orders',page+1,Math.round(performance.now()-before),'ms',Buffer.byteLength(response),'bytes');
  return items.map(x=>x.code);
}
assert.equal(new Set([...(await deskPage(0)),...(await deskPage(1)),...(await deskPage(3999))]).size,75);

const started=performance.now();
const pivot=await fetch(base+'/api/v1/analytics/preview',{
  method:'POST',headers:{Cookie:auth.headers.get('set-cookie').split(';')[0],'Content-Type':'application/json','X-Mes':'1'},
  body:JSON.stringify({name:'十万工单',query:{kind:'orders',q:'MRP-LOAD-',status:'',zone:'',sort:'day',desc:true},rows:'place',columns:'status',metric:'sum',chart:'bar',frequency:'',hour:8})
});
const aggregate=await pivot.text();
assert.equal(pivot.status,200,aggregate.slice(0,180));
const {cells}=JSON.parse(aggregate);
assert.equal(cells.reduce((n,c)=>n+c.n,0),100000);
assert.equal(cells.reduce((n,c)=>n+c.value,0),400000);
console.log('Analytics 100000 orders, 400000 boxes',Math.round(performance.now()-started),'ms',Buffer.byteLength(aggregate),'bytes');
