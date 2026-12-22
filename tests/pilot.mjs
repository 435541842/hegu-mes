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
const incidents = () => api('incidents')
await api('incidents', undefined, 401)
await login('admin')
const { policy, today } = await state()
assert.equal(policy.method, 'FEFO')
const note = '现场复核'
const printer = '试验断连',
  backup = '试验备机'
for (const name of [printer, backup])
  await act('printer', { name, available: true, note })
await act('configure', {
  line: 11,
  minutes: 30,
  report: '线长确认',
  allocation: '指定设备',
  interval: 30,
  printing: '按需打印',
  printer,
  backup,
  failure: '暂停装箱',
  stations: '投料=D01,D02',
})
await act('material', {
  code: 'PILOT',
  kind: '主料',
  name: '试点物料',
  unit: '袋',
  days: 60,
})
await act('product', {
  code: 'TEST09',
  name: '试点产品',
  bom: 'PILOT',
  mode: '手动',
})
const { wo } = await act('order', { line: 11, product: 'TEST09', qty: 20 })
const { batch } = await act('start', { wo })
const received = {
  material: 'PILOT',
  made: today,
  supplier: '试点供应商',
  qty: 5,
}
const first = (await act('receive', received)).lot
const earlier = new Date(Date.parse(today) - 57 * 86400000)
  .toISOString()
  .slice(0, 10)
const soon = (await act('receive', { ...received, made: earlier })).lot
const preferred = async () =>
  (await state()).lots.find((l) => l.code === first).preferred_code
assert.equal(await preferred(), soon)
const next = {
  ...policy,
  method: 'FIFO',
  mandatory: true,
  warning: 10,
  critical: 5,
}
await act('policy', { ...next, critical: 11 }, 422)
await login('warehouse')
await act('policy', next, 403)
await login('admin')
await act('policy', next)
await act('policy', next, 409)
assert.equal(await preferred(), first)
const pick = { batch, lot: soon, target: 'D01', qty: 5 }
await act('issue', pick, 422)
const override = await act('issue', { ...pick, overrideReason: note })
assert(
  (await state()).events.find((e) => e.id === override.id).note.includes(first),
)
const alert = (await incidents()).find((i) => i.code === soon)
assert(alert && alert.category === '物料', 'only line stock remains')
const claim = { key: alert.key, revision: 0 }
await login('operator')
await act('incidentClaim', claim, 403)
await login('warehouse')
await Promise.all([
  act('incidentClaim', claim, [200, 409]),
  act('incidentClaim', claim, [200, 409]),
])
let row = (await incidents()).find((i) => i.key === alert.key)
assert.equal(row.owner, 'warehouse')
assert.equal(row.revision, 1)
await act('incidentClaim', claim, 409)
await login('admin')
await act('incidentNote', { ...claim, revision: 1, note }, 409)
await act('incidentClaim', { ...claim, revision: 1, note })
await act('incidentNote', { ...claim, revision: 2, note })
assert.equal((await incidents()).find((i) => i.key === alert.key).note, note)
await act('policy', { ...next, critical: 1, revision: 2 })
assert(!(await incidents()).some((i) => i.key === alert.key))
await act('incidentNote', { ...claim, revision: 3, note }, 409)
await act('policy', { ...policy, revision: 3 })
const waitJob = async (id, expected) => {
  for (let i = 0; i < 40; i++) {
    const j = (await state()).jobs.find((r) => r.id === id)
    if (j.state === expected) return j
    if (!['待发送', '发送中'].includes(j.state)) throw Error(JSON.stringify(j))
    await new Promise((r) => setTimeout(r, 150))
  }
  throw Error('dispatcher timeout')
}
const big = (await act('print', { batch, qty: 10000 })).id
const limited = await waitJob(big, '待恢复')
assert(!limited.opened_at && limited.dispatch_note.includes('9999'))
const job = (await act('print', { batch, qty: 10 })).id
const unknown = await waitJob(job, '待核实')
assert(
  (await incidents()).some((i) => i.code === batch && i.category === '打印'),
)
const confirm = { batch, job, revision: unknown.revision, qty: 4 }
await act('printcheck', confirm, 422)
await act('reroute', { ...confirm, note }, 422)
await act('printed', confirm, 422)
await act('printed', { ...confirm, revision: 1, note }, 409)
const request = { ...confirm, id: randomUUID(), note }
await act('printed', request)
await act('printed', request)
const supplement = await waitJob(request.id, '待核对')
assert.equal(supplement.printer, backup)
assert.equal(supplement.origin, job)
assert.equal(supplement.qty, 6)
assert(supplement.dispatch_note.includes('^PQ6^XZ'))
assert(supplement.dispatch_note.includes('^FDLA,' + batch + '^FS'))
assert.equal((await state()).jobs.filter((j) => j.origin === job).length, 1)
await act('printed', {
  batch,
  job: supplement.id,
  revision: supplement.revision,
  qty: 6,
})
assert(!(await incidents()).some((i) => i.key.startsWith('print:' + job + ':')))
const zero = (await act('print', { batch, qty: 2 })).id
const z = await waitJob(zero, '待核实')
const zreq = { batch, job: zero, qty: 0, revision: z.revision }
await act('printed', zreq, 422)
const replacement = await act('printed', { ...zreq, note })
assert.equal((await waitJob(replacement.id, '待核对')).qty, 2)
console.log(
  checks,
  'HTTP checks including dispatcher polling passed for priority, incidents, unknown outcome, exact supplement, replay and zero output',
)
