import assert from 'node:assert/strict'
import { randomUUID } from 'node:crypto'
const base = process.env.BASE
assert.equal(base, 'http://127.0.0.1:5281')
let cookie = '',
  count = 0
const terminal = randomUUID()
async function api(path, { body, since, status = 200, id = terminal } = {}) {
  const res = await fetch(base + '/api/v1/' + path, {
    method: body ? 'POST' : 'GET',
    headers: {
      Cookie: cookie,
      'X-Terminal': id,
      'X-Mes': '1',
      'Content-Type': 'application/json',
      ...(since ? { 'X-Mes-Since': since } : {}),
    },
    body: JSON.stringify(body),
  })
  if (res.headers.has('set-cookie'))
    cookie = res.headers.get('set-cookie').split(';')[0]
  const data = await res.text()
  assert.equal(res.status, status, path + ' ' + data.slice(0, 150))
  count++
  return data ? JSON.parse(data) : null
}
await api('events', { status: 401 })
await api('login', { body: { login: 'admin' } })
const state = 'state?compact=1'
const full = await api(state)
assert.equal(full.partial, false)
assert.equal(full.events.length, 25)
const idle = await api(state, { since: full.cursor })
assert.deepEqual(Object.keys(idle).sort(), [
  'cursor',
  'now',
  'partial',
  'today',
])
assert.equal(idle.cursor, full.cursor)
assert(idle.partial)
assert.equal(
  (await api(state, { since: full.cursor, id: randomUUID() })).partial,
  false,
)
assert.equal((await api(state, { since: 'invalid' })).partial, false)
await api('events?size=999', { status: 422 })
const before = await api('events?size=12')
const payload = {
  id: randomUUID(),
  device: 'D01',
  terminal,
  partnerKind: '客户',
  name: '同步检验客户',
}
await api('actions/partner', { body: payload })
const delta = await api(state, { since: idle.cursor })
assert(delta.partial)
assert(delta.partners.some((x) => x.name === payload.name))
assert.equal(delta.events[0].id, payload.id)
assert(!('materials' in delta) && !('orders' in delta))
await api('actions/partner', { body: payload })
assert.equal((await api(state, { since: delta.cursor })).cursor, delta.cursor)
const after = await api(
  'events?size=12&before=' + encodeURIComponent(before.next),
)
assert.equal(
  new Set([...before.items, ...after.items].map((x) => x.id)).size,
  24,
)
const all = await api('events?size=25')
assert.deepEqual(all.items.slice(13), after.items)
const selected = await api('events?q=' + payload.id + '&action=partner')
assert.equal(selected.items.length, 1)
assert.equal(selected.items[0].id, payload.id)
assert(!('payload' in selected.items[0]))
const invalid = {
  id: randomUUID(),
  device: 'D01',
  terminal,
  lot: 'NO-SUCH-LOT',
  qty: 1,
  batch: 'B-1',
}
await api('actions/feed', { body: invalid, status: 422 })
assert.equal((await api(state, { since: delta.cursor })).cursor, delta.cursor)
await api('login', { body: { login: 'viewer' } })
const viewer = await api(state, { since: delta.cursor })
assert.equal(viewer.partial, false)
assert.equal(viewer.people, null)
console.log(
  count,
  'HTTP sync and pagination checks passed',
  Buffer.byteLength(JSON.stringify(full)),
  Buffer.byteLength(JSON.stringify(idle)),
  'bytes for full and idle',
)
