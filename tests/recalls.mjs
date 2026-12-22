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
const state = () => api('state')
await api('recalls', undefined, 401)
await api('access-log', undefined, 401)
await api(
  'login',
  { login: 'auditcheck', password: 'fake-pwd-not-for-logs' },
  401,
)
await login('admin')
const audit = await api('access-log')
assert(audit.some((x) => x.login === 'auditcheck' && x.outcome === '登录失败'))
assert(!JSON.stringify(audit).includes('fake-pwd'))
const data = await state()
const { batch, slip } = data.shipments.find((s) => s.customer === '连锁店')
const closed = data.batches.find(
  (b) => b.product === 'W-P' && b.state === '已结批',
).code
const note = '复核凭证 QA-2026'
const hold = { batch, note, id: randomUUID() }
await act('recallHold', { batch: 'B-1', note }, 422)
await login('viewer')
await api('access-log', undefined, 403)
await act('recallHold', hold, 403)
await login('qc')
const { id: temporary } = await act('recallHold', { batch: closed, note })
await act(
  'recallClear',
  { batch: closed, recall: temporary, revision: 1, note },
  403,
)
await login('admin')
await act('stock', { batch: closed }, 422)
await act('recallClear', {
  batch: closed,
  recall: temporary,
  revision: 1,
  note,
})
assert.equal(
  (await state()).batches.find((b) => b.code === closed).recall,
  null,
)
await act('stock', { batch: closed })
const second = await act('recallHold', { batch: closed, note })
await act('release', { batch: closed, qty: 1 }, 422)
await login('qc')
await act('recallClear', {
  batch: closed,
  recall: second.id,
  revision: 1,
  note,
})
const { id: recall } = await act('recallHold', hold)
assert.equal((await act('recallHold', hold)).id, recall)
await act('recallHold', { batch, note }, 409)
const item = { batch, recall, revision: 1, note }
await act('recallConfirm', item, 403)
assert((await api('incidents')).some((x) => x.key === 'recall:' + recall))
await login('warehouse')
const ship = { batch, customer: '连锁店', qty: 1 }
await act('ship', ship, 422)
await act('recallNotify', { ...item, slip }, 422)
await act('recallConfirm', item, 403)
await login('admin')
await act('print', { batch, qty: 1 }, 422)
await act('recallConfirm', { ...item, batch: closed }, 409)
await act('recallConfirm', item)
await act('recallClear', { ...item, revision: 2 }, 422)
await act('recallClose', { ...item, revision: 2 }, 403)
await login('warehouse')
const delivery = { ...item, slip, revision: 2 }
await act('recallReceive', { ...delivery, qty: 1 }, 422)
await act('recallNotify', { ...delivery, slip: 'SO-BAD' }, 409)
await act('recallIsolate', { ...delivery, qty: 44 }, 422)
await act('recallIsolate', { ...delivery, qty: 45 })
await act('recallNotify', delivery, 409)
await act('recallNotify', { ...delivery, revision: 3 })
const part = { ...delivery, revision: 4, qty: 3, id: randomUUID() }
await act('recallReceive', { ...part, qty: 6 }, 422)
await Promise.all([act('recallReceive', part), act('recallReceive', part)])
await login('qc')
await act('recallClose', { ...item, revision: 5 }, 422)
await login('warehouse')
const dispose = { ...delivery, revision: 5, qty: 2 }
const results = await Promise.all([
  act('recallDispose', dispose, [200, 409]),
  act('recallDispose', dispose, [200, 409]),
])
assert.equal(results.filter((x) => x.ok).length, 1)
await login('qc')
await act('recallClose', { ...item, revision: 6 })
assert(!(await api('incidents')).some((x) => x.key === 'recall:' + recall))
await login('admin')
await act('ship', ship, 422)
await act('recallClear', { ...item, revision: 7 }, 409)
await act('recallHold', { batch, note }, 409)
const rec = (await api('trace/' + slip)).recalls.find((x) => x.id === recall)
assert.equal(rec.status, '已结案')
assert.equal(rec.history.length, 7)
assert.equal(rec.deliveries[0].recovered, 3)
assert.equal(rec.deliveries[0].disposed, 2)
assert.equal(rec.onsite, 45)
assert.equal(rec.shipped, 5)
assert.equal(
  (await state()).batches.find((x) => x.code === batch).recall,
  '已结案',
)
console.log(
  checks,
  'HTTP checks for recall containment, dual review, access logs, stale updates, replay, closure and trace passed',
)
