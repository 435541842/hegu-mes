// Dedicated local API and disposable schema only. No writes to the demo schema.
import assert from 'node:assert/strict'
import { randomUUID } from 'node:crypto'
import { readFileSync } from 'node:fs'
import { spawn, execFileSync } from 'node:child_process'
import { createInterface } from 'node:readline'
import { setTimeout as sleep } from 'node:timers/promises'
import { photo } from './inspection-photo.mjs'

const base = process.env.BASE
assert.equal(base, 'http://127.0.0.1:5396')
const log = process.argv[2]
assert(log.startsWith(process.cwd() + '/.local/scan-load-'))
const schema = readFileSync(log,'utf8').match(/^MES_TEST_SCHEMA=(test_[0-9a-f]{32})$/m)?.[1]
assert.match(schema, /^test_[a-f0-9]{32}$/)
const args = ['-XAtqw','-h','127.0.0.1','-p',process.env.HEGU_TEST_PORT || '55437','-U','hegu','-d','postgres','-v','ON_ERROR_STOP=1']
const setup = 'set search_path=' + schema + ';'
const sql = statement => execFileSync('psql',[...args,'-c',setup + statement], {encoding:'utf8'}).trim()
const terminal = randomUUID()
const headers = {'Content-Type':'application/json','X-Mes':'1','X-Terminal':terminal}
async function call(path, body, expected = [200], cursor = '') {
  const res = await fetch(base+'/api/v1/'+path, {
    method: body ? 'POST' : 'GET',
    headers: cursor ? {...headers, 'X-Mes-Since':cursor} : headers,
    body: body ? JSON.stringify(body) : undefined,
    signal: AbortSignal.timeout(15000),
  })
  const text = await res.text()
  assert(expected.includes(res.status), path+' '+res.status+' '+text.slice(0,180))
  if (res.headers.has('set-cookie')) headers.Cookie=res.headers.get('set-cookie').split(';')[0]
  return {status:res.status, data:JSON.parse(text)}
}
const state = async cursor => (await call('state?compact=1',null,[200],cursor)).data
const batch='B-1', lot='L-RM01'
const scan = (device='D01') => ({device,terminal,id:randomUUID(),batch,lot,qty:1})
const feed = (request, expected) => call('actions/feed',request,expected)
const balance = device => Number(sql("select qty from allocations where batch='B-1' and lot='L-RM01' and device='"+device+"'"))

await call('login',{login:'admin'})
await call('actions/inspect',{id:randomUUID(),device:'D01',terminal,batch,kind:'清场',passed:true,photo})
await call('actions/issue',{...scan(),qty:4,target:'D02',overrideReason:'并发验证'})
const initial=await state()
const held=scan()
const locker=spawn('psql',args,{stdio:['pipe','pipe','inherit']})
try {
  const lines=createInterface({input:locker.stdout})[Symbol.asyncIterator]()
  locker.stdin.write(setup+"begin; set local idle_in_transaction_session_timeout='15s'; select pg_backend_pid() from allocations where batch='B-1' and lot='L-RM01' and device='D01' for update;\n")
  const pid=(await lines.next()).value
  assert.match(pid,/^\d+$/)
  // Wait for an actual blocked allocation, not a guessed delay.
  const blocked=feed(held,[503]).catch(error=>({error}))
  let waiting=false
  for(let n=0;n<60;n++){
    if(sql("select exists(select 1 from pg_stat_activity where "+pid+"=any(pg_blocking_pids(pid)))")==='t'){waiting=true;break}
    await sleep(20)
  }
  assert(waiting,'first scan did not reach the locked allocation')
  const status=(await call('operations')).data
  assert.equal(status.scanCapacity.poolMax,20)
  assert.equal(status.scanCapacity.concurrent,12)
  assert.equal(status.scanCapacity.active,1)
  assert(status.connections.dedicated && status.connections.blocked>=1)
  assert(status.connections.connected<=20 && status.connections.sessions>=status.connections.connected)
  await feed(scan('D02'))
  assert.equal(balance('D02'),3)
  const outcome=await blocked
  if(outcome.error) throw outcome.error
  assert.equal(outcome.status,503)
  const diagnostics=readFileSync(log,'utf8')
  assert.match(diagnostics,/数据库慢操作 .*LockAllocation/)
  assert.match(diagnostics,/WorkMs=[1-9]\d{3,}/)
  assert.equal(balance('D01'),18)
  assert.equal(sql("select count(*) from events where id='"+held.id+"'"),'0')
} finally {
  locker.stdin.end('rollback;\n')
}
const released=(await call('operations')).data
assert.equal(released.scanCapacity.active,0)
assert.equal(released.scanCapacity.metrics.lockTimeouts,1)
assert(released.scanCapacity.metrics.work.max>=1000)
assert.equal(released.connections.blocked,0)
console.log('Capacity limits and live lock telemetry verified before and after rollback')
const changed=await state(initial.cursor)
assert(changed.partial && changed.allocations && changed.lots && changed.events)
assert(!changed.orders && !changed.batches && !changed.checks)
assert.equal(changed.allocations.find(a=>a.batch===batch && a.lot===lot && a.device==='D02').qty,3)
console.log('Blocked device isolated, lock timeout rolled back, other device committed, narrow delta verified')

const replay=await Promise.all(Array.from({length:12},()=>feed(held)))
assert(replay.every(r=>r.data.remaining===17 && r.data.id===held.id))
assert.equal(balance('D01'),17)
const started=performance.now()
const race=await Promise.all(Array.from({length:32},()=>feed(scan(),[200,422])))
const success=race.filter(x=>x.status===200)
assert.equal(success.length,17)
assert.deepEqual(success.map(x=>Number(x.data.remaining)).sort((a,b)=>a-b),Array.from({length:17},(_,i)=>i))
assert.equal(balance('D01'),0)
assert.equal(balance('D02'),3)
assert.equal(sql("select count(*) from events where action='feed' and batch='B-1' and lot='L-RM01' and result->>'ok'='true'"),'19')
console.log('12 identical requests debited once, 32 distinct contenders for 17 units:',success.length,'commits in',Math.round(performance.now()-started),'ms')

const all = []
let after=''
do {
  const {data}=await call('events?action=feed&size=7&before='+encodeURIComponent(after))
  assert(data.items.every(x=>x.action==='feed'))
  all.push(...data.items.map(x=>x.id))
  after=data.next
  assert(all.length<200)
} while(after)
assert.equal(all.length,new Set(all).size)
assert.equal(all.length,Number(sql("select count(*) from events where action='feed'")))

// Rare-action seek under deep history. Roll back the fixture, including the ANALYZE.
const plan=sql(`begin; set local mes.bulk_transfer='yes';
 insert into events(id,action,actor,device,at)
 select 'perf-'||n, case when n%100=0 then 'testA' else 'testB' end,'test','D',now()
 from generate_series(1,30000) n;
 analyze events;
 explain (analyze,buffers,format json) select id,at from events
 where action='testA' and (at,id)<(select at,id from events where id='perf-27000')
 order by at desc,id desc limit 26;
 rollback;`)
assert(plan.includes('events_action_cursor'), 'expected action cursor index')
const explain=JSON.parse(plan)[0]
assert.equal(explain.Plan['Actual Rows'],26)
console.log('History cursor verified against 30k records, action index used, shared hits',
  explain.Plan['Shared Hit Blocks'],'execution ms',explain['Execution Time'])

// The lower transaction ID commits last. Both commits must advance the same section.
const first=await state()
const older=spawn('psql',args,{stdio:['pipe','pipe','inherit']})
try {
  const output=createInterface({input:older.stdout})[Symbol.asyncIterator]()
  older.stdin.write(setup+"begin; set local idle_in_transaction_session_timeout='15s'; insert into partners values ('供应商','late-commit'); select pg_current_xact_id();\n")
  assert.match((await output.next()).value,/^\d+$/)
  sql("insert into partners values ('供应商','early-commit')")
  const early=await state(first.cursor)
  assert(early.partial && early.partners.some(p=>p.name==='early-commit'))
  assert(!early.partners.some(p=>p.name==='late-commit'))
  older.stdin.write("commit; select 'done';\n")
  assert.equal((await output.next()).value,'done')
  const late=await state(early.cursor)
  assert(late.partial && late.partners.some(p=>p.name==='late-commit'))
  const before=sql("select versions->>'partners' from workspace_versions")
  sql("begin; set constraints all immediate; insert into partners values ('供应商','never-visible'); rollback;")
  assert.equal(sql("select versions->>'partners' from workspace_versions"),before)
  sql("update sync_version set versions=versions||jsonb_build_object('orders',gen_random_uuid()) where singleton")
  const imported=await state(late.cursor)
  assert(imported.partial && imported.orders && !imported.partners)
  console.log('Out-of-order commits, rollback and bulk-import invalidation verified')
} finally {
  older.stdin.end()
}
