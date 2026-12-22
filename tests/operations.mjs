import assert from 'node:assert/strict'
import { randomUUID } from 'node:crypto'
const base = process.env.BASE
assert.equal(base, 'http://127.0.0.1:5281')
let checks = 0
function client(terminal = randomUUID()) {
  const cookies = new Map()
  async function api(path, body, expected = 200, headers = {}) {
    const res = await fetch(base + '/api/v1/' + path, {
      method: body ? 'POST' : 'GET',
      headers: {
        Cookie: [...cookies.values()].join('; '),
        'Content-Type': 'application/json',
        'X-Mes': '1',
        'X-Terminal': terminal,
        ...headers,
      },
      body: JSON.stringify(body),
    })
    const text = await res.text()
    assert(
      [expected].flat().includes(res.status),
      path + ' ' + res.status + ' ' + text.slice(0, 250),
    )
    for (const raw of res.headers.getSetCookie())
      cookies.set(raw.split('=')[0], raw.split(';')[0])
    checks++
    return text ? JSON.parse(text) : {}
  }
  const act = (action, p, status) =>
    api(
      'actions/' + action,
      { id: randomUUID(), device: 'D01', terminal, ...p },
      status,
    )
  return {
    api,
    terminal,
    act,
    state: () => api('state'),
    login: (login, password, status) =>
      api('login', { login, password }, status),
  }
}
const admin = client(),
  operator = client()
await admin.login('admin')
await operator.login('operator')
const { api, act, state } = admin
const report = (from, to = from) => 'management?from=' + from + '&to=' + to
await operator.api(report('2025-01-02'), undefined, 403)
for (const path of [
  report('2025-02-29'),
  report('2025-01-02', '2025-01-01'),
  report('2025-01-02', '2025-04-05'),
])
  await api(path, undefined, 422)
if (process.env.SHIFT_FIXTURES) {
  const { activity } = await api(report('2024-02-29'))
  assert.equal(activity.length, 2)
  const day = activity.find((a) => a.shift === '白班'),
    night = activity.find((a) => a.shift === '夜班')
  assert.deepEqual(
    [day.confirmed, day.pending, day.scrap, day.loose],
    [6, 0, null, 0],
  )
  assert.deepEqual(
    [night.confirmed, night.pending, night.scrap, night.loose],
    [24, 64, 0.2, 0],
  )
  const full = await api(report('2025-01-02', '2025-01-03'))
  assert.equal(full.activity.length, 15)
  assert(
    full.activity.every(
      (a) => a.day === '2025-01-02' && a.shift === '夜班' && a.confirmed === 48,
    ),
  )
  assert.equal(full.orders.length, 15)
  assert(full.orders.every((r) => r.done === 48 && r.plan === 48))
  const production = await api('production-day?day=2025-01-02')
  assert.equal(
    production.details.reduce((n, r) => n + r.confirmed, 0),
    720,
  )
}
const { today } = await state()
const note = '期初盘点复核',
  name = '期初供应商',
  code = 'OPEN-A01'
const opening = {
  kind: '期初库存',
  name,
  code,
  sku: 'RM01',
  qty: '32.125',
  made: today,
  day: today,
  zone: '原料库',
}
const order = {
  kind: '计划工单',
  code: 'PLAN-A01',
  sku: 'P001',
  qty: '40',
  day: today,
  line: '12',
}
const items = [
  opening,
  order,
  { kind: '供应商', name },
  { kind: '客户', name: '期初客户' },
]
const preview = (items) => api('business-preview', { device: 'D01', items })
await operator.api('business-preview', { device: 'D01', items }, 403)
await operator.act('businessImport', { items, note }, 403)
const invalid = [
  opening,
  { ...order, qty: 0 },
  { ...opening, qty: '0.1234' },
  { ...opening, zone: '包材库' },
  { ...opening, made: '2020-02-29' },
  opening,
  { ...order, sku: 'NO-SUCH-PRODUCT' },
]
assert.deepEqual(
  (await preview(invalid)).errors.map((e) => e.index),
  [1, 2, 3, 4, 5, 6],
)
assert.deepEqual((await preview(items)).errors, [])
await act('businessImport', { items: invalid, note }, 422)
const balance = async () =>
  (await state()).lots.find((l) => l.code === code)?.qty
assert.equal(await balance(), undefined)
assert.deepEqual((await preview(items)).errors, [])
const thousand = Array.from({ length: 1000 }, (_, i) => ({
  kind: '客户',
  name: '预检批量' + i,
}))
assert.deepEqual((await preview(thousand)).errors, [])
await api(
  'business-preview',
  { device: 'D01', items: [...thousand, order] },
  422,
)
assert.equal(
  (await preview([{ ...order, name: '不应存在的列' }])).errors.length,
  1,
)
const payload = { items, note, id: randomUUID() }
const receipt = await act('businessImport', payload)
assert.equal(receipt.count, 4)
assert.deepEqual(await act('businessImport', payload), receipt)
await act('businessImport', { ...payload, note: '其他单据' }, 409)
assert.equal(await balance(), 32.125)
const openingLedger = await api('lot-ledger?lot=' + code)
assert.equal(openingLedger.balance.recorded, 32.125)
assert.deepEqual(openingLedger.balance.issues, [])
assert.equal((await preview(items)).errors.length, 4)
const more = { ...order, code: 'PLAN-A02' }
assert.deepEqual((await preview([more])).errors, [])
await act('businessImport', { items: [more, opening], note }, 422)
assert(!(await state()).orders.some((o) => o.code === more.code))
const plans = (await api(report(today))).orders
assert.equal(plans.find((o) => o.code === order.code).plan, 40)
const common = { line: 12, device: 'D02' }
const begin = { ...common, mode: '扫码枪' }
await act('scannerStart', begin, 403)
const enroll = { mode: 'enroll', line: 12, target: 'D02', note }
const pairing = await api('terminal', enroll)
await api('terminal', { mode: 'activate', code: pairing.code })
await act('scannerStart', { ...begin, reference: 'unknown' }, 422)
const first = await act('scannerStart', begin)
assert.match(first.expected, /^MES-SCAN-/)
const second = await act('scannerStart', { ...begin, mode: '相机' })
const finish = { ...common, trial: second.id, scan: second.expected }
await act(
  'scannerFinish',
  { ...finish, trial: first.id, scan: first.expected },
  409,
)
await operator.act('scannerFinish', finish, 403)
assert.equal(
  (await act('scannerFinish', { ...finish, scan: 'wrong' })).passed,
  false,
)
await act('scannerFinish', finish, 409)
const third = await act('scannerStart', { ...begin, reference: code })
assert.equal(
  (await act('scannerFinish', { ...common, trial: third.id, scan: code }))
    .passed,
  true,
)
assert(
  (await state()).scanners.find((t) => t.line === 12 && t.device === 'D02')
    .passed,
)
assert.equal(await balance(), 32.125)
const parallel = await act('scannerStart', begin)
const request = { ...common, trial: parallel.id, scan: parallel.expected }
const results = await Promise.all([
  act('scannerFinish', request, [200, 409]),
  act('scannerFinish', request, [200, 409]),
])
assert.equal(results.filter((r) => r.passed).length, 1)
await api('terminal', { ...enroll, mode: 'revoke', revision: 2 })
assert(
  !(await state()).scanners?.some((t) => t.line === 12 && t.device === 'D02'),
)
console.log(
  checks,
  'HTTP checks passed for atomic import, scanner pairing and management totals. Whole night fixture:',
  !!process.env.SHIFT_FIXTURES,
)
