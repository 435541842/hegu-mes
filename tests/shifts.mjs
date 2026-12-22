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
await api('production-day', undefined, 401)
await login('admin')
await api('production-day?day=2025-02-29', undefined, 422)
if (process.env.SHIFT_FIXTURES) {
  const edge = (await read('2024-02-29')).details
  assert.equal(edge.length, 2)
  const day = edge.find((x) => x.shift === '白班'),
    night = edge.find((x) => x.shift === '夜班')
  assert.deepEqual(
    [day.confirmed, day.pending, day.scrap, day.loose],
    [6, 0, null, 0],
  )
  assert.deepEqual(
    [night.confirmed, night.pending, night.scrap, night.loose],
    [24, 64, 0.2, 0],
  )
  assert.equal((await read('2024-03-01')).details[0].confirmed, 32)
  assert.equal((await read('2024-02-28')).details[0].confirmed, 1)
}
const batch = 'B-7',
  line = 7

await act('inspect', { batch, kind: '清场', passed: true, photo })
const grant = (await act('reserve', { batch, lot: 'L-RM04', qty: 1 })).id
const occurred = new Date().toISOString()
await act('report', { batch, qty: 2, occurred, grant })
const trace = await api('trace/' + batch)
assert.equal(
  Date.parse(trace.reports.find((x) => x.qty === 2).occurred_at),
  Date.parse(occurred),
)
const data = await read()
assert.equal(data.slots.length, 30)
const { day, shift } = data
const order = await act('order', { line: 7, product: 'P003', qty: 123 })
assert.equal(
  (await api('state')).orders.find((x) => x.code === order.wo).day,
  day,
)
const slot = (d) => d.slots.find((x) => x.line === line && x.shift === shift)
const { confirmed, pending } = slot(data)
const submit = {
  id: randomUUID(),
  day,
  shift,
  line,
  note: '预留一笔待处理',
  snapshot: { batch, confirmed, pending, grants: 1 },
}
await act('shiftSubmit', { ...submit, day: '2999-02-01' }, 422)
await act('shiftSubmit', { ...submit, snapshot: {} }, 409)
await act('shiftSubmit', { ...submit, line: 3 }, 403)
await login('worker')
await act('shiftSubmit', submit, 403)
await login('operator')
const result = await act('shiftSubmit', submit)
assert.deepEqual(await act('shiftSubmit', submit), result)
await act('shiftSubmit', { ...submit, id: randomUUID() }, 409)
const accept = { line, day, shift, note: '接班已核对' }
await act('shiftAccept', accept, 403)
await act('report', { batch, qty: 5, occurred: '2024-02-29T04:00:00Z' })
const changed = await read()
assert.equal(slot(changed).confirmed, confirmed + 5)
assert.equal(
  changed.handoffs.find((x) => x.line === line).snapshot.confirmed,
  confirmed,
)
await login('leader')
const race = await Promise.all(
  [1, 2].map(() => act('shiftAccept', accept, [200, 409])),
)
assert.equal(race.filter((x) => x.ok).length, 1)
const signed = (await read()).handoffs.find((x) => x.line === line)
assert.equal(signed.accepted_by, 'leader')
assert.equal(signed.submitted_by, 'operator')
assert.equal(signed.receipt, accept.note)
await login('admin')
await act('settle', { batch, grant })
console.log(
  'Shift API passed',
  checks,
  'HTTP checks, boundary fixtures',
  !!process.env.SHIFT_FIXTURES,
)
