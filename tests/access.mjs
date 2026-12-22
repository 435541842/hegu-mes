import { photo } from './inspection-photo.mjs'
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
    assert.equal(res.status, expected, path + ' ' + text.slice(0, 250))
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
  staff = client(),
  station = client(),
  other = client(station.terminal)
await admin.login('admin')
await admin.api(
  'actions/printer',
  {
    name: '不可入账',
    available: true,
    note: '旧标签页',
    id: randomUUID(),
    device: 'D01',
  },
  401,
  { 'X-Expected-User': 'operator' },
)
await admin.api('state', undefined, 200, { 'X-Expected-User': 'admin' })
const password = randomUUID(),
  note = '集成测试'
const leader = {
  login: 'lead.01',
  fullName: '王主管',
  roleKey: 'leader',
  enabled: true,
  emergency: false,
  password,
  note,
}
const worker = {
  ...leader,
  login: 'worker.01',
  fullName: '李操作员',
  roleKey: 'worker',
}
await admin.api('accounts', { ...leader, password: '123' }, 422)
await admin.api('accounts', leader)
await admin.api('accounts', worker)
await staff.login(leader.login, 'wrong', 401)
await staff.login(leader.login, password)
assert.equal((await staff.state()).people, null)
await staff.api('operations', undefined, 403)
const status = await admin.api('operations')
assert.equal(status.writable, true)
assert(Array.isArray(status.replicas))
await staff.api('accounts', worker, 403)
const lot = 'Y-RM03'
const stock = (await admin.state()).lots.find((l) => l.code === lot)
const { id: count } = await admin.act('count', {
  lot,
  qty: stock.qty - 1,
  revision: stock.revision,
  note,
})
const review = { count, lot, decision: '通过', note }
await staff.act('review', review, 403)
const updated = { ...leader, emergency: true, password: '', revision: 1 }
await admin.api('accounts', updated)
await admin.api('accounts', updated, 409)
await staff.api('state', undefined, 401)
await staff.login(leader.login, password)
await staff.act('review', review)
await admin.api('accounts', { ...updated, enabled: false, revision: 2 })
await staff.api('state', undefined, 401)
await staff.login(leader.login, password, 401)

const batch = 'B-3',
  p = { batch, lot: 'L-RM04', qty: 1 }
await admin.act('inspect', { batch, kind: '清场', passed: true, photo })
await station.login(worker.login, password)
await other.login(worker.login, password)
await station.act('feed', p, 403)
const enroll = { mode: 'enroll', line: 3, target: 'D01', note }
await station.api('terminal', enroll, 403)
await admin.api('terminal', { ...enroll, target: 'D99' }, 422)
const first = await admin.api('terminal', enroll)
const { code } = await admin.api('terminal', { ...enroll, revision: 1 })
await station.api('terminal', { mode: 'activate', code: first.code }, 422)
await station.api('terminal', { mode: 'activate', code })
await other.api('terminal', { mode: 'activate', code }, 422)
assert.equal((await station.state()).terminals.find((t) => t.local).line, 3)
await other.act('feed', p, 403)
await station.act('feed', { ...p, device: 'D02' }, 403)
await station.act('feed', { ...p, batch: 'B-1' }, 403)
await station.act('feed', p)
const { id: grant } = await station.act('reserve', p)
await admin.api('terminal', { ...enroll, mode: 'revoke', revision: 3 })
await station.act(
  'sync',
  { batch, grant, qty: 1, occurred: new Date().toISOString() },
  403,
)
const state = await admin.state()
assert.equal(state.grants.find((g) => g.id === grant).blocked, true)
assert.equal(
  state.events.find((e) => e.id === grant).full_name,
  worker.fullName,
)
assert(!JSON.stringify(state).includes(password))
assert(!JSON.stringify(state).includes(code))
await admin.api('terminal', { ...enroll, revision: 4 }, 422)
await admin.act('reconcile', { batch, grant, qty: 0, note })
await admin.api('terminal', { ...enroll, revision: 4 })
const viewer = { ...worker, login: 'view.01', roleKey: 'viewer' }
await admin.api('accounts', viewer)
for (let i = 0; i < 5; i++) await staff.login(viewer.login, 'invalid', 401)
await staff.login(viewer.login, password, 401)
const main = '包装区 01',
  backup = '包装区 02'
const printer = (name, revision, available, exclusive = 0, status) =>
  admin.act('printer', { name, revision, available, exclusive, note }, status)
await station.act('printer', { name: '其他', available: true, note }, 403)
await printer(main, 1, true, 3, 422)
await printer(main, 1, false)
const print = { batch: 'B-5', qty: 10 }
const getJob = async (id) => (await admin.state()).jobs.find((j) => j.id === id)
const a = await admin.act('print', print)
assert.equal((await getJob(a.id)).printer, backup)
const check = { job: a.id, batch: print.batch, revision: 1 }
await admin.act('printcheck', check)
await station.act('printcheck', check, 403)
await printer(backup, 1, false)
await admin.act('printcheck', check, 422)
const b = await admin.act('print', print)
assert.equal((await getJob(b.id)).state, '待恢复')
const route = { batch: print.batch, revision: 1, job: b.id, note }
await admin.act('reroute', route, 422)
await admin.act('printed', { ...route, qty: 10 }, 422)
await printer(main, 2, true)
await admin.act('reroute', route)
assert.equal((await getJob(b.id)).printer, main)
await admin.act('printcheck', route, 409)
await admin.act('printed', { ...route, qty: 10 }, 409)
const partial = { ...route, revision: 2, qty: 6, id: randomUUID() }
await admin.act('printed', partial)
await admin.act('printed', partial)
await admin.act('printed', { ...partial, id: randomUUID() }, 409)
const leftover = await getJob(partial.id)
assert.equal(leftover.qty, 4)
assert.equal(leftover.origin, b.id)
assert.equal(leftover.state, '待恢复')
await printer(backup, 2, true)
await admin.act('reroute', { ...route, job: leftover.id })
await admin.act('printed', { ...route, job: leftover.id, revision: 2, qty: 4 })
assert.equal((await getJob(leftover.id)).actual, 4)
assert.equal((await getJob(b.id)).actual, 6)
console.log(
  checks,
  'HTTP checks passed for named accounts, device pairing, revocation, printer failover and partial output',
)
