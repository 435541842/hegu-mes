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
await api('state', undefined, 401)
await login('admin')
const s = await api('state')
assert.equal(s.minutes, 30)

const patrol = {
  kind: '巡检',
  metal: true,
  seal: true,
  weightOk: true,
  grams: 80.3,
}
const { wo } = await act('order', { line: 12, product: 'P001', qty: 50 })
const { batch } = await act('start', { wo })
await act('start', { wo }, 422)
const { lot } = await act('receive', {
  material: 'RM01',
  made: s.today,
  supplier: '测试农场',
  qty: 10,
})
// Concurrent issue of the last bag. Both share the lot but use distinct operation IDs.
const lastLot = (
  await act('receive', {
    material: 'RM01',
    made: s.today,
    supplier: '并发清点',
    qty: 1,
  })
).lot
const takeLast = { batch, lot: lastLot, target: 'D01', qty: 1 }
const attempts = await Promise.all(
  [1, 2].map(async () => {
    const r = await fetch(base + '/api/v1/actions/issue', {
      method: 'POST',
      headers: {
        Cookie: cookie,
        'Content-Type': 'application/json',
        'X-Mes': '1',
      },
      body: JSON.stringify({ id: randomUUID(), device: 'D01', ...takeLast }),
    })
    return r.status
  }),
)
assert.deepEqual(attempts.sort(), [200, 422])
assert.equal((await api('lot-ledger?lot=' + lastLot)).balance.warehouse, 0)
await act('return', takeLast)
assert.deepEqual((await api('lot-ledger?lot=' + lastLot)).balance.issues, [])
await act('issue', { batch, lot: 'L-PK02', target: 'D01', qty: 1 }, 422)
await act('issue', { batch: 'B-2', lot: 'Y-SP02', target: 'D01', qty: 1 }, 422)
await act('issue', { batch, lot, target: 'D01', qty: 1 })
const feed = { id: randomUUID(), batch, lot, qty: 1 }
await act('feed', feed, 422)
await act('reserve', feed, 422)
await act('inspect', { batch, kind: '清场', passed: true, photo: 'bogus' }, 422)
await act('inspect', { batch, kind: '清场', passed: true, photo })
const abandoned = { ...feed, id: randomUUID() }
assert.equal((await act('checkfeed', abandoned)).recorded, false)
assert.equal((await act('checkfeed', abandoned)).recorded, false)
await act('feed', abandoned, 409)
const results = await Promise.all(
  Array.from({ length: 6 }, () => act('feed', feed)),
)
assert.equal((await act('checkfeed', feed)).recorded, true)
await act('checkfeed', { ...feed, lot: 'L-RM01' }, 409)
for (const r of results) assert.deepEqual(r, results[0])
await act('feed', { ...feed, qty: 2 }, 409)
await act('feed', { batch, lot, qty: 1 }, 422)
await act('close', { batch }, 422)
for (const code of ['RM02', 'PK01', 'SP01']) {
  const p = { batch, lot: 'L-' + code, qty: 1 }
  await act('issue', { ...p, target: 'D01' })
  if (code !== 'SP01') {
    await act('feed', p)
    continue
  }
  const { id: grant } = await act('reserve', p)
  await act('feed', p, 422)
  await act('sync', { batch, grant, occurred: '2001-01-01', qty: 1 }, 422)
  const off = {
    ...p,
    occurred: new Date().toISOString(),
    grant,
    id: randomUUID(),
  }
  await act('sync', off)
  await act('sync', off)
  await act('settle', { batch, grant })
}
await act('report', { batch, qty: 50 })
await act('close', { batch })
await act('stock', { batch })
await act('ship', { batch, customer: '连锁店', qty: 1 }, 422)
await act('release', { batch, qty: 2 }, 422)
const job = await act('print', { batch, qty: 50 })
await act('printed', { batch, qty: 50, job: job.id })
await act('label', { batch, qty: 50 }, 422)
await act('pack', { batch, qty: 1 }, 422)
await act('inspect', { batch, kind: '首袋喷码', passed: true, photo })
await act('label', { batch, qty: 50 })
await act('release', { batch, qty: 2 }, 422)
await act('inspect', { batch, kind: '清场', passed: true }, 422)
await act('inspect', { batch, kind: '终检', passed: true })
await act('inspect', { batch, kind: '巡检', passed: true }, 422)
await act('inspect', { batch, ...patrol, seal: false }, 422)
await act('inspect', { batch, ...patrol })
const issue = (
  await act('inspect', {
    batch,
    ...patrol,
    passed: true,
    seal: false,
    note: '封口漏气',
  })
).id
await act('inspect', { batch, ...patrol }, 422)
await act('release', { batch, qty: 2 }, 422)
await act('recheck', { batch, issue, ...patrol }, 409)
await login('warehouse')
await act('remedy', { batch, issue, note: '越权' }, 403)
await login('leader')
await act('remedy', { batch: 'B-2', issue, note: '错误批次' }, 409)
await act('remedy', { batch, issue, note: '隔离异常产品并调整封口温度' })
await act('remedy', { batch, issue, note: '重复处置' }, 409)
await act('recheck', { batch, issue, ...patrol }, 403)
await login('qc')
await act('release', { batch, qty: 2 }, 422)
await act('recheck', { batch, issue, kind: '终检', passed: true }, 409)
const again = (
  await act('recheck', {
    batch,
    issue,
    ...patrol,
    seal: false,
    note: '复验仍漏气',
  })
).id
await act('release', { batch, qty: 2 }, 422)
await act('recheck', { batch, issue, ...patrol }, 409)
await login('leader')
await act('remedy', { batch, issue: again, note: '更换封装组件后重新抽样' })
await login('qc')
const retest = { batch, issue: again, ...patrol, id: randomUUID() }
await Promise.all([act('recheck', retest), act('recheck', retest)])
const evidence = (await api('trace/' + batch)).checks
assert.equal(evidence.find((x) => x.id === issue).corrected_by, 'leader')
assert.equal(evidence.find((x) => x.id === again).previous_id, issue)
assert.equal(evidence.find((x) => x.id === again).recheck, retest.id)
assert.equal(evidence.filter((x) => x.previous_id === again).length, 1)
assert.equal(evidence.find((x) => x.id === issue).details.seal, false)
assert.equal(evidence.find((x) => x.id === retest.id).actor, 'qc')
await login('admin')
const freeze = (value) => act('freeze', { lot, value, note: '隔离核查' })
await freeze(true)
await act('release', { batch, qty: 2 }, 422)
await freeze(false)
// A pending count on an actual input must block both transitions independently.
async function checkPending(action, payload) {
  await login('warehouse')
  const current = (await api('state')).lots.find((x) => x.code === lot)
  const draft = await act('count', {
    lot,
    qty: current.qty - 1,
    revision: current.revision,
    note: '复核前隔离',
  })
  assert.equal(draft.difference, -1)
  assert.equal((await api('lot-ledger?lot=' + lot)).balance.pending, draft.id)
  if (action === 'release') await login('qc')
  assert.match((await act(action, payload, 422)).error, /盘点差异待复核/)
  await login('admin')
  const reviewed = await act('review', {
    lot,
    count: draft.id,
    decision: '驳回',
    note: '复点原数相符',
  })
  assert.equal(reviewed.adjustment, 0)
  assert.equal((await api('lot-ledger?lot=' + lot)).balance.pending, null)
}
await checkPending('release', { batch, qty: 2 })
await login('warehouse')
await act('release', { batch, qty: 2 }, 403)
await login('qc')
await act('release', { batch, qty: 2 })
await freeze(true)
await login('warehouse')
await act('ship', { batch, customer: '连锁店', qty: 5 }, 422)
await login('qc')
await freeze(false)
await login('warehouse')
const shipRequest = { id: randomUUID(), batch, customer: '连锁店', qty: 5 }
await checkPending('ship', shipRequest)
await login('warehouse')
const slip = (await act('ship', shipRequest)).slip
assert.ok(slip.startsWith('SO-'))
assert.equal((await act('ship', shipRequest)).slip, slip)
const dispatch = await api('trace/' + slip)
assert.equal(dispatch.shipments.length, 1)
assert.equal(dispatch.shipments[0].product, 'P001')
assert.equal(dispatch.shipments[0].actor, 'warehouse')
assert.equal(dispatch.batches[0].code, batch)
assert.equal(dispatch.totals[0].yield_pct, null)
await act('ship', { batch, customer: '连锁店', qty: 46 }, 422)
for (const code of [lot, batch, wo]) {
  const trace = await api('trace/' + code)
  assert.equal(trace.lots.length, 4)
  assert.equal(trace.batches[0].shipped, 5)
  assert.equal(trace.shipments[0].customer, '连锁店')
  assert.equal(trace.events.filter((e) => e.action === 'sync').length, 1)
  assert.equal(trace.events.filter((e) => e.action === 'feed').length, 3)
}
await login('viewer')
await act('handover', { batch, lot, qty: 1 }, 403)
await act('order', { line: 12, product: 'P001', qty: 50 }, 403)
await login('admin')
const item = {
  type: 'material',
  name: '测试',
  unit: '袋',
  code: 'T001',
  days: 30,
  kind: '辅料',
}
await act('import', { items: [item, { ...item, code: 'RM01' }] }, 422)
assert.equal(
  (await api('state')).materials.some((m) => m.code === 'T001'),
  false,
)
await act('product', {
  code: 'TS',
  name: '测试配方',
  bom: 'RM01',
  rates: '0.1',
  mode: '数量',
  limit: 10,
  strict: true,
})
for (const name of ['A', 'B'])
  await act('printer', {
    name,
    available: true,
    exclusive: 14,
    note: '登记测试打印机',
  })
await act('configure', {
  line: 14,
  minutes: 30,
  report: '线长确认',
  allocation: '指定设备',
  interval: 30,
  printing: '报工打印',
  printer: 'A',
  backup: 'B',
  failure: '暂停装箱',
  stations: '投料=D01,D02|包装=P03',
})
const order = await act('order', { line: 14, product: 'TS', qty: 30 })
const first = (await act('start', { wo: order.wo })).batch
await act('inspect', { batch: first, kind: '清场', passed: true, photo })
await act('inspect', { batch: first, kind: '首袋喷码', passed: true, photo })
const pick = { batch: first, lot: 'L-RM01', qty: 2, target: 'D01' }
await act('issue', { ...pick, target: 'D05' }, 422)
await act('issue', pick)
await act('issue', { ...pick, target: 'D02' }, 422)
const grant = (await act('reserve', pick)).id
await act('settle', { batch: first, grant, terminal: 'other' }, 422)
const emergency = await act('freeze', { lot: pick.lot, value: true, note: '紧急停用' })
await act('freeze', { lot: pick.lot, value: false, note: '隔离处理完成' }, 409)
await act(
  'sync',
  { batch: first, grant, occurred: new Date().toISOString(), qty: 1 },
  422,
)
await login('operator')
await act('reconcile', { batch: first, grant, qty: 1, note: '现场核实' }, 403)
await login('leader')
await act('reconcile', { batch: first, grant, qty: 1, note: '无权限' }, 403)
await act('supervisor', { value: true, note: '自行授权' }, 403)
await login('admin')
await act('supervisor', { value: true, note: '本班授权' })
await login('leader')
await act('reconcile', { batch: first, grant, qty: 1, note: '现场核实' })
await reviewStop(api,act,login,emergency.ticket)
await login('leader')
await act('handover', { ...pick, qty: 1, dest: 'D02', note: '设备故障交接' })
await act('feed', { ...pick, device: 'D02', qty: 1 })
await login('warehouse')
await act(
  'remainder',
  { ...pick, target: 'D02', qty: 1.1, note: '超过该设备实耗' },
  422,
)
await act('remainder', { ...pick, target: 'D02', qty: 0.5, note: '剩余半袋' })
await login('worker')
const report = await act('report', {
  batch: first,
  qty: 10,
  scrap: 0.25,
  loose: 0.125,
})
assert.equal((await api('trace/' + first)).totals[0].scrap_kg, null)
assert.equal(report.confirmed, false)
await act('report', { batch: first, qty: 1 }, 422)
await act('confirm', { batch: first, report: report.id }, 403)
await login('leader')
await act('confirm', { batch: first, report: report.id })
const firstMetrics = await api('trace/' + first)
assert.equal(firstMetrics.totals[0].scrap_kg, 0.25)
assert.equal(firstMetrics.totals[0].loose_kg, 0.125)
assert.equal(firstMetrics.usage[0].net, 1.5)
assert.equal(firstMetrics.usage[0].variance, 0.5)
await act('pack', { batch: first, qty: 1 }, 422)
const second = await act('split', {
  batch: first,
  mode: '原单换版',
  product: 'P002',
})
assert.notEqual(second.batch, first)
const history = await api('trace/' + order.wo)
assert.equal(history.batches.find((x) => x.code === first).product, 'TS')
assert.equal(
  history.batches.find((x) => x.code === second.batch).product,
  'P002',
)
assert.equal(history.batches.length, 2)
await login('admin')
await act('supervisor', { value: false, note: '班次结束' })
await login('leader')
await act('handover', { ...pick, dest: 'D02', note: '已撤权' }, 403)
await login('admin')
await act('inspect', { batch: 'B-2', kind: '清场', passed: true, photo })
const hold = await act('reserve', { batch: 'B-2', lot: 'L-RM01', qty: 2 })
const anomaly = await act('inspect', {
  batch: 'B-2',
  ...patrol,
  metal: false,
  note: '金检异常',
})
await act('feed', { batch: 'B-2', lot: 'L-RM01', qty: 1 }, 422)
await act('remedy', { batch: 'B-2', issue: anomaly.id, note: '重新检查' })
await act('recheck', { batch: 'B-2', ...patrol, issue: anomaly.id })
await act(
  'sync',
  { batch: 'B-2', grant: hold.id, qty: 1, occurred: new Date().toISOString() },
  422,
)
await act('settle', { batch: 'B-2', grant: hold.id }, 422)
await act('reconcile', {
  batch: 'B-2',
  grant: hold.id,
  qty: 0,
  note: '实物盘点未使用',
})
const held = { batch: 'B-2', lot: 'L-RM01', qty: 1 }
const stopped = (await act('reserve', held)).id
const notification = {
  batch: 'B-2',
  grant: stopped,
  occurred: new Date().toISOString(),
}
await act('hold', { ...notification, terminal: 'wrong-device' }, 422)
await act('hold', notification)
await act('feed', held, 422)
await act('settle', notification, 422)
await act('reconcile', { ...notification, qty: 0, note: '主管盘点' })
await act('feed', { ...held, qty: 2 }, 422)
// Full-unit weights, packaging variance, opened returns and stale stock counts.
await act(
  'material',
  {
    code: 'W01',
    kind: '主料',
    name: '燕麦原料',
    unit: '袋',
    days: 120,
    kg: '12,5',
  },
  422,
)
await act('material', {
  code: 'W01',
  kind: '主料',
  name: '燕麦原料',
  unit: '袋',
  days: 120,
  kg: '12.5',
})
await act('product', {
  code: 'W-P',
  name: '燕麦箱',
  bom: 'W01,PK01',
  rates: '0.15,0.08',
  caseKg: '1.8',
  mode: '手动',
})
const plan = await act('order', { line: 13, qty: 10, product: 'W-P' })
const wb = (await act('start', { wo: plan.wo })).batch
await act('inspect', { batch: wb, kind: '清场', passed: true, photo })
await login('warehouse')
const receive = {
  material: 'W01',
  supplier: '禾谷试验供应商',
  qty: 20,
  made: s.today,
}
await act('receive', { ...receive, zone: '成品库' }, 422)
await act('receive', { ...receive, material: 'PK01', zone: '冷库' }, 422)
const wlot = (await act('receive', { ...receive, zone: '冷库' })).lot
const onHand = async () =>
  (await api('state')).lots.find((l) => l.code === wlot)
assert.equal((await onHand()).zone, '冷库')
await act('move', {
  lot: wlot,
  zone: '原料库',
  revision: 1,
  note: '整批转常温',
})
assert.equal((await onHand()).zone, '原料库')
await act('count', { lot: wlot, revision: 1, qty: 18, note: '旧版本' }, 409)
await act('count', { lot: wlot, revision: 2, qty: 'abc', note: '非数字' }, 422)
await act('count', { lot: wlot, revision: 2, qty: 18 }, 422)
const count = (
  await act('count', { lot: wlot, revision: 2, qty: 18, note: '现场清点' })
).id
await act('count', { lot: wlot, revision: 2, qty: 18, note: '重复' }, 409)
const decision = { lot: wlot, count, decision: '通过', note: '复点' }
await act('review', decision, 403)
await login('leader')
await act('review', decision, 403)
await login('warehouse')
await act('issue', { lot: wlot, batch: wb, qty: 2, target: 'D01' })
await act('return', { lot: wlot, batch: wb, qty: 2, target: 'D01' })
assert.equal((await onHand()).qty, 20)
await login('admin')
await act('review', decision, 409)
await act('review', { ...decision, decision: '驳回' })
const secondCount = (
  await act('count', { lot: wlot, revision: 4, qty: 18, note: '重盘' })
).id
await act('supervisor', { value: true, note: '本次复核' })
await login('leader')
const approve = { ...decision, count: secondCount, id: randomUUID() }
await Promise.all([act('review', approve), act('review', approve)])
assert.equal((await onHand()).qty, 18)
await act('review', { ...approve, id: randomUUID() }, 409)
await login('admin')
for (const [lot, qty] of [
  [wlot, 2],
  ['L-PK01', 1],
]) {
  await act('issue', { lot, batch: wb, qty, target: 'D01' })
  for (let i = 0; i < qty; i++) await act('feed', { lot, batch: wb, qty: 1 })
}
await act('remainder', {
  lot: wlot,
  batch: wb,
  target: 'D01',
  qty: 0.4,
  note: '开包剩余',
})
await act('report', { batch: wb, qty: 10, scrap: -1 }, 422)
await act('report', { batch: wb, qty: 10, loose: '0.0001' }, 422)
const finalReport = {
  id: randomUUID(),
  batch: wb,
  qty: 10,
  scrap: 1.125,
  loose: 0.875,
}
await act('report', finalReport)
await act('report', finalReport)
await act('close', { batch: wb })
const metrics = await api('trace/' + wlot)
assert.equal(metrics.totals[0].input_kg, 20)
assert.equal(metrics.totals[0].output_kg, 18)
assert.equal(metrics.totals[0].yield_pct, 90)
assert.equal(metrics.totals[0].scrap_kg, 1.125)
assert.equal(metrics.totals[0].loose_kg, 0.875)
assert.equal(
  metrics.usage.find((u) => u.material === 'PK01').packaging_loss_pct,
  20,
)
assert.equal((await onHand()).qty, 16.4)
assert.equal((await onHand()).on_line, 0)
const ledgerPath = 'lot-ledger?lot=' + encodeURIComponent(wlot)
const ledger = await api(ledgerPath)
const bal = ledger.balance
assert.deepEqual(
  [
    bal.received,
    bal.adjusted,
    bal.issued,
    bal.returned,
    bal.remainder,
    bal.warehouse,
    bal.consumed,
    bal.difference,
  ],
  [20, -2, 4, 2, 0.4, 16.4, 1.6, 0],
)
assert.deepEqual(bal.issues, [])
assert.equal(
  ledger.entries.filter((e) => e.action === 'review' && e.warehouse === -2)
    .length,
  1,
)
let after = '',
  ids = []
do {
  const page = await api(
    ledgerPath + '&size=2&before=' + encodeURIComponent(after),
  )
  assert(page.entries.length <= 2)
  ids.push(...page.entries.map((e) => e.id))
  after = page.next
} while (after)
assert.deepEqual(
  ids,
  ledger.entries.map((e) => e.id),
)
await api(ledgerPath + '&before=' + feed.id, undefined, 409)
console.log(
  'Ledger passed: pending release and shipment, count replay, fractional returns and cursor pages',
)
const master = await api('state')
assert.equal(
  master.partners.filter((p) => p.name === '禾谷试验供应商').length,
  1,
)
assert.equal(master.counts.find((c) => c.id === secondCount).reviewer, 'leader')
const updateWeight = {
  code: 'W01',
  previousKg: 12.5,
  weight: 15,
  note: '新规格',
}
await login('warehouse')
await act('weight', updateWeight, 403)
await login('admin')
await act('weight', updateWeight)
await act('weight', updateWeight, 409)
await act('weight', { code: 'RM01', weight: 25, note: '补充旧物料' })
await act('caseWeight', {
  code: 'W-P',
  previousKg: 1.8,
  weight: 2,
  note: '箱规调整',
})
const frozen = await api('trace/' + wb)
assert.equal(frozen.totals[0].yield_pct, 90)
assert.equal(frozen.totals[0].output_kg, 18)
assert.equal(frozen.usage.find((x) => x.material === 'W01').kg, 12.5)
assert.equal(
  (await api('trace/B-1')).usage.find((x) => x.material === 'RM01').kg,
  null,
)
const nextPlan = await act('order', { line: 13, qty: 5, product: 'W-P' })
const nextBatch = await act('start', { wo: nextPlan.wo })
const nextTrace = await api('trace/' + nextBatch.batch)
assert.equal(nextTrace.batches[0].rules.caseKg, 2)
assert.equal(nextTrace.usage.find((x) => x.material === 'W01').kg, 15)
console.log(
  checks,
  'HTTP checks passed including PostgreSQL transactions, permissions, trace, replay and freeze',
)
