import { reviewStop } from './stop-review.mjs'
import { photo } from './inspection-photo.mjs'
import assert from 'node:assert/strict'
import { randomUUID } from 'node:crypto'
const base = process.env.BASE
assert.equal(base, 'http://127.0.0.1:5281')
let cookie = '',
  checks = 0
async function api(path, body, expected = 200) {
  const res = await fetch(base + '/api/v1/' + path, {
    method: body ? 'POST' : 'GET',
    headers: {
      Cookie: cookie,
      'Content-Type': 'application/json',
      'X-Mes': '1',
    },
    body: JSON.stringify(body),
  })
  const text = await res.text()
  if (expected === 'race') return res.status
  assert.equal(res.status, expected, path + ' ' + text.slice(0, 300))
  if (res.headers.has('set-cookie'))
    cookie = res.headers.get('set-cookie').split(';')[0]
  checks++
  return text ? JSON.parse(text) : {}
}
const login = (login) => api('login', { login })
const act = (name, p, status) =>
  api(
    'actions/' + name,
    { device: 'D01', terminal: 'test-a', id: randomUUID(), ...p },
    status,
  )
await login('admin')
const state = await api('state'),
  made = state.today
const free = state.lines.filter(
  (l) =>
    !state.orders.some((o) => o.line === l.id && o.state === '生产中') &&
    !l.config.stations,
)
const line =
  free.at(-1)?.id ||
  state.lines.find(
    (l) => !state.orders.some((o) => o.line === l.id && o.state === '生产中'),
  )?.id
assert.ok(line)

const ledger = async (lot) => (await api('lot-ledger?lot=' + lot)).balance
const inspect = (batch, kind) =>
  act('inspect', {
    batch,
    kind,
    passed: true,
    photo,
    metal: true,
    seal: true,
    weightOk: true,
    grams: 100,
  })
for (const [code, name, kg] of [
  ['W17-R', '鲜薯原料', 10],
  ['W17-A', '炒制薯片', 2],
  ['W17-B', '调味薯片', 1.5],
]) {
  await act('material', {
    code,
    name,
    kind: code === 'W17-R' ? '主料' : '半成品',
    kg,
    unit: '袋',
    days: 3,
  })
}
const recipe = (code, name, bom, wipMaterial, unitsPerCase = 2) => ({
  code,
  name,
  bom,
  wipMaterial,
  unitsPerCase,
  mode: '手动',
  rates: 1,
  caseKg: 1.25,
})
await act('product', recipe('W17-1', '炒制', 'W17-R', 'W17-A'))
await act('product', recipe('W17-2', '调味', 'W17-A', 'W17-B'))
await act('product', recipe('W17-3', '包装', 'W17-B'))
await act('product', recipe('BAD-CYCLE', '循环', 'W17-B', 'W17-A'), 422)
await act('product', recipe('BAD-RAW', '错误', 'W17-A', 'W17-R'), 422)
await act('receive', { material: 'W17-A', made, qty: 3, supplier: '测试' }, 422)
const raw = (
  await act('receive', { material: 'W17-R', made, qty: 2, supplier: '测试' })
).lot
const freeze = (lot, value, status) =>
  act('freeze', { lot, value, note: '隔离测试' }, status)
const start = async (product) => {
  const { wo } = await act('order', { line, product, qty: 2 })
  const { batch } = await act('start', { wo })
  await inspect(batch, '清场')
  return batch
}
const issue = (batch, lot, qty, status) =>
  act(
    'issue',
    { batch, lot, qty, target: 'D01', overrideReason: '测试指定批号' },
    status,
  )
const feed = (batch, lot, status) => act('feed', { batch, lot, qty: 1 }, status)
const close = async (batch, qty = 1) => {
  const report = await act('report', { batch, qty, scrap: 0.1, loose: 0.2 })
  if (!report.confirmed) await act('confirm', { batch, report: report.id })
  await act('close', { batch })
}
async function stage(batch, qty) {
  const input = { batch, zone: '冷库', id: randomUUID() }
  await act('stock', { batch }, 422)
  await act('stageWip', { ...input, zone: '包材库' }, 422)
  await login('qc')
  await act('stageWip', input, 403)
  await login('warehouse')
  const result = await act('stageWip', input)
  assert.deepEqual(await act('stageWip', input), result)
  await act('stageWip', { batch, zone: '冷库' }, 422)
  assert.equal(result.qty, qty)
  assert.match(result.lot, /^WIP-/)
  const { lot } = result
  const b = await ledger(lot)
  assert.equal(b.warehouse, qty)
  assert.equal(b.frozen, true)
  assert.deepEqual(b.issues, [])
  await act('releaseWip', { batch, lot, qty: 1 }, 403)
  await login('admin')
  await freeze(lot, false, 422)
  await act('count', { lot, revision: 1, qty }, 422)
  await act('release', { batch, qty: 1 }, 422)
  await act('releaseWip', { batch, lot, qty: 1 }, 422)
  await inspect(batch, '巡检')
  await inspect(batch, '终检')
  await act('releaseWip', { batch, lot: 'wrong', qty: 1 }, 422)
  return lot
}
async function release(batch, lot) {
  await login('qc')
  const cmd = { id: randomUUID(), batch, lot, qty: 1 }
  const result = await act('releaseWip', cmd)
  assert.deepEqual(await act('releaseWip', cmd), result)
  await login('admin')
  assert.equal((await ledger(lot)).frozen, false)
  await act('ship', { batch, qty: 1, customer: '不可外售' }, 422)
  await act(
    'supplierReturn',
    {
      lot,
      qty: 1,
      mode: '退货',
      slip: 'BAD',
      note: '禁止自制退货',
      revision: 2,
    },
    422,
  )
}
const a = await start('W17-1')
await issue(a, raw, 1)
await feed(a, raw)
await close(a, 2)
const intermediate = await stage(a, 4)
const b = await start('W17-2')
await issue(b, intermediate, 2, 422)
await freeze(raw, true)
await act('releaseWip', { batch: a, lot: intermediate, qty: 1 }, 422)
await freeze(raw, false)
await release(a, intermediate)
await issue(b, intermediate, 2)
await feed(b, intermediate)
await feed(b, intermediate)
await close(b)
const second = await stage(b, 2)
await release(b, second)
const c = await start('W17-3')
await issue(c, second, 1)
const grant = (await act('reserve', { batch: c, lot: second, qty: 1 })).id
const stop = await freeze(raw, true)
assert.equal((await ledger(second)).frozen, true)
assert.equal(
  (await api('state')).grants.find((g) => g.id === grant).blocked,
  true,
)
await feed(c, second, 422)
await freeze(raw, false, 409)
await act(
  'sync',
  { batch: c, qty: 1, grant, occurred: new Date().toISOString() },
  422,
)
await act('reconcile', { batch: c, grant, qty: 0, note: '已核对无实耗' })
await reviewStop(api,act,login,stop.ticket)
await feed(c, second)
await close(c)
await act('stock', { batch: c })
await inspect(c, '首袋喷码')
await inspect(c, '巡检')
await inspect(c, '终检')
const job = await act('print', { batch: c, qty: 1 })
await act('printed', { batch: c, qty: 1, job: job.id })
await act('label', { batch: c, qty: 1 })
const record = (await api('catalog?kind=lots&page=0&q=' + raw)).items[0]
const count = await act('count', {
  lot: raw,
  qty: 0,
  note: '暂存复核',
  revision: record.revision,
})
await act('release', { batch: c, qty: 1 }, 422)
await act('review', {
  lot: raw,
  count: count.id,
  decision: '驳回',
  note: '复核一致',
})
await freeze(raw, true)
await act('release', { batch: c, qty: 1 }, 422)
await freeze(raw, false)
await act('release', { batch: c, qty: 1 })
await freeze(intermediate, true)
const shipment = { batch: c, qty: 1, customer: '禾谷试验门店' }
await act('ship', shipment, 422)
await freeze(intermediate, false)
const { slip } = await act('ship', shipment)
for (const code of [raw, a, intermediate, b, second, c, slip]) {
  const t = await api('trace/' + code)
  assert.deepEqual(
    t.processes.map((x) => x.batch),
    [a, b, c],
  )
  assert.equal(t.lots.length, 3)
  assert.equal(t.shipments[0].slip, slip)
  assert.equal(t.totals.find((x) => x.batch === a).output_kg, 8)
  assert.equal(t.totals.find((x) => x.batch === b).input_kg, 4)
  assert.equal(t.totals.find((x) => x.batch === c).input_kg, 1.5)
}
for (const lot of [raw, intermediate, second])
  assert.deepEqual((await ledger(lot)).issues, [])
const ui = await start('W17-1')
await issue(ui, raw, 1)
await feed(ui, raw)
await close(ui)
await inspect(ui, '巡检')
await inspect(ui, '终检')
console.log(
  'WIP passed',
  checks,
  'HTTP checks: two intermediates, release, upstream stock check, inherited holds, offline grants, dispatch, trace and mass',
)
