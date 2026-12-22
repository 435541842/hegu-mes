import { reviewStop } from './stop-review.mjs'
import { photo } from './inspection-photo.mjs'
import assert from 'node:assert/strict'
import { randomUUID } from 'node:crypto'
const base = process.env.BASE
assert.equal(base, 'http://127.0.0.1:5281')
let cookie = '',
  checks = 0
const terminal = randomUUID()
async function api(path, body, status = 200) {
  const res = await fetch(base + '/api/v1/' + path, {
    method: body ? 'POST' : 'GET',
    headers: {
      Cookie: cookie,
      'X-Mes': '1',
      'X-Terminal': terminal,
      'Content-Type': 'application/json',
    },
    body: JSON.stringify(body),
  })
  const data = await res.text()
  assert(
    [status].flat().includes(res.status),
    path + ' ' + res.status + ' ' + data.slice(0, 240),
  )
  if (res.headers.has('set-cookie'))
    cookie = res.headers.get('set-cookie').split(';')[0]
  checks++
  return data ? JSON.parse(data) : {}
}
const login = (login) => api('login', { login })
const act = (k, p, status) =>
  api(
    'actions/' + k,
    { id: randomUUID(), device: 'D01', terminal, ...p },
    status,
  )
const read = (day) => api('production-day' + (day ? '?day=' + day : ''))
await login('admin')
const note = '实物复核'

const state = () => api('state')
const schedule = {
  morning: '06:15',
  evening: '18:30',
  effective: '2090-03-04',
  note,
}
await act('schedule', { ...schedule, effective: (await state()).today }, 422)
await act('schedule', { ...schedule, morning: '12:30' }, 422)
await act('schedule', schedule)
await act('schedule', schedule, 409)
await act('schedule', { ...schedule, revision: 1, evening: '19:10' })
await act('schedule', { ...schedule, revision: 1 }, 409)
assert.equal((await read('2090-03-03')).nextMorning, '06:15')
assert.equal((await read('2090-03-04')).evening, '19:10')
assert.equal((await read('2024-03-01')).morning, '08:00')
const line = 15
await act('configure', {
  line,
  minutes: 30,
  report: '线长确认',
  allocation: '指定设备',
  interval: 30,
  printing: '报工打印',
  printer: '包装区 01',
  backup: '包装区 02',
  failure: '暂停装箱',
  stations: '投料=D01,D02',
})
const { wo } = await act('order', { line, product: 'TS', qty: 15 })
const { batch } = await act('start', { wo })
for (const kind of ['清场', '首袋喷码'])
  await act('inspect', { batch, kind, passed: true, photo })
const lot = 'FIX08',
  item = { batch, lot, qty: 1 },
  target = 'D01'
await act('receive', {
  material: 'RM01',
  lot,
  qty: 9,
  made: (await state()).today,
  supplier: '纠错验证',
})
await act('issue', { ...item, qty: 5, target })
const scan = await act('feed', item)
const undo = { batch, original: scan.id, note }
const rows = (kind) => api('corrections/' + batch + '?kind=' + kind)
assert.equal((await rows('feed')).items[0].id, scan.id)
await act('undoFeed', { ...undo, batch: 'B-1' }, 409)
await act('undoFeed', { ...undo, note: '' }, 422)
await act('supervisor', { value: false, note })
await login('operator')
await act('undoFeed', undo, 403)
await act('schedule', schedule, 403)
await login('leader')
await act('undoFeed', undo, 403)
await login('admin')
await act('supervisor', { value: true, note })
await login('leader')
const racing = await Promise.all(
  [1, 2].map(() => act('undoFeed', undo, [200, 409])),
)
assert.equal(racing.filter((x) => x.ok).length, 1)
await login('admin')
await act('supervisor', { value: false, note })
const balance = async () =>
  (await state()).allocations.find((a) => a.lot === lot && a.device === target)
    .qty
assert.equal(await balance(), 5)
assert.equal((await act('checkfeed', { ...item, id: scan.id })).reversed, true)
assert.equal((await act('feed', { ...item, id: scan.id })).reversed, true)
assert.equal(await balance(), 5)
assert.equal((await rows('feed')).items[0].reversed, true)
assert(!(await api('trace/' + lot)).batches)
const trace = await api('trace/' + batch)
assert.equal(trace.usage[0].gross, 0)
assert.equal(
  trace.events.find((e) => e.action === 'undoFeed').original_id,
  scan.id,
)
const orig = await act('feed', item)
const stop = await act('freeze', { lot, value: true, note })
await act('undoFeed', { ...undo, original: orig.id }, 422)
await reviewStop(api,act,login,stop.ticket)
await act('remainder', { ...item, target, note, qty: 0.4 })
await act('undoFeed', { ...undo, original: orig.id }, 422)
const grant = (await act('reserve', item)).id
const sync = await act('sync', {
  ...item,
  grant,
  occurred: new Date().toISOString(),
})
const undoSync = { ...undo, id: randomUUID(), original: sync.id }
await act('undoFeed', undoSync, 422)
await act('settle', { batch, grant })
await act('undoFeed', undoSync)
await act('undoFeed', undoSync)
assert.equal(await balance(), 4)
const fault = { line, target, note }
const reserved = (await act('reserve', item)).id
const ledger = await api('lot-ledger?lot=' + lot)
assert.deepEqual(ledger.balance.issues, [])
assert.deepEqual(
  [
    ledger.balance.line,
    ledger.balance.consumed,
    ledger.balance.reserved,
    ledger.balance.granted,
    ledger.balance.available,
  ],
  [4, 0.6, 1, 1, 3],
)
assert.equal(ledger.entries.filter((e) => e.action === 'undoFeed').length, 2)
const failure = await act('deviceFault', fault)
assert((await state()).grants.find((g) => g.id === reserved).blocked)
await act('feed', item, 422)
await act('issue', { ...item, target }, 422)
const restore = { ...fault, fault: failure.id }
await act('deviceRestore', restore, 422)
await act('reconcile', { batch, grant: reserved, qty: 0, note })
await act('handover', { ...item, target, qty: 4, dest: 'D02', note })
await act('deviceRestore', { ...restore, fault: 'bad' }, 409)
await act('deviceRestore', restore)
await act('undoFeed', { ...undo, original: orig.id }, 422)
const rpt = await act('report', { batch, qty: 5 })
const adj = { batch, original: rpt.id, note, qty: 7, revision: 1 }
await login('leader')
await act('adjustReport', adj, 403)
await login('admin')
await act('adjustReport', { ...adj, qty: 11 }, 422)
await act('adjustReport', { ...adj, qty: -1 }, 422)
await act('adjustReport', { ...adj, qty: 3.5 }, 422)
await act('adjustReport', adj)
const job = async (id) => (await state()).jobs.find((j) => j.id === id)
assert.equal((await job(rpt.id)).qty, 7)
await act('adjustReport', adj, 409)
await act('confirm', { batch, report: rpt.id }, 422)
await act('confirm', { batch, report: rpt.id, revision: 2 })
const edit = { ...adj, qty: 6, revision: 3, id: randomUUID() }
await act('adjustReport', edit)
await act('adjustReport', edit)
assert.equal((await rows('report')).items[0].qty, 6)
assert.equal((await read()).details.find((r) => r.batch === batch).confirmed, 6)
assert.equal((await api('trace/' + batch)).batches[0].qty, 6)
const cancelled = await act('report', { batch, qty: 3 })
await act('adjustReport', { ...adj, original: cancelled.id, qty: 0 })
assert.equal((await job(cancelled.id)).state, '已取消')
assert(!(await state()).reports?.some((r) => r.id === cancelled.id))
await act('printcheck', { batch, job: rpt.id, revision: 1 }, 409)
await act('printcheck', { batch, job: rpt.id, revision: 3 })
await act('adjustReport', { ...adj, revision: 4, qty: 8 }, 422)
await act('printed', { batch, job: rpt.id, revision: 3, qty: 6 })
await act('pack', { batch, qty: 5 })
await act('adjustReport', { ...adj, revision: 4, qty: 4 }, 422)
assert.equal((await api('trace/' + batch)).batches[0].qty, 6)
const printer = { printer: '包装区 01', revision: 3 }
const test = await act('trialStart', printer)
const result = { ...printer, trial: test.id, passed: true }
await act('trialFinish', { ...result, scan: 'other' }, 422)
await act('trialFinish', { ...result, scan: test.token })
await act('trialFinish', { ...result, scan: test.token }, 409)
assert.equal(
  (await state()).trials.find((x) => x.printer === printer.printer).passed,
  true,
)
const failureTest = await act('trialStart', printer)
await act('trialFinish', {
  ...printer,
  trial: failureTest.id,
  passed: false,
  note: '纸面不清晰',
})
assert.equal(
  (await state()).trials.find((x) => x.printer === printer.printer).passed,
  false,
)
console.log(
  'Correction, device isolation, shift configuration and printer tests passed',
  checks,
)
