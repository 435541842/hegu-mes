import assert from 'node:assert/strict'
import { randomUUID } from 'node:crypto'
import { readFileSync } from 'node:fs'
const base = process.env.BASE
assert.equal(base, 'http://127.0.0.1:5281')
let cookie = ''
const headers = {
  'X-Mes-Envelope': '1',
  'X-Mes': '1',
  'Content-Type': 'application/json',
}
const traces = new Set()
const secret = 'hidden-' + randomUUID()
async function send(path, body, status = 200, override = {}) {
  const r = await fetch(base + '/api/v1/' + path, {
    method: body === undefined ? 'GET' : 'POST',
    headers: { ...headers, Cookie: cookie, ...override },
    body: typeof body === 'string' ? body : JSON.stringify(body),
  })
  const data = await r.json()
  assert.equal(r.status, status, JSON.stringify(data).slice(0, 220))
  assert.equal(r.headers.get('x-mes-envelope'), '1')
  assert.equal(r.headers.get('x-trace-id'), data.traceId)
  assert.ok(data.traceId && !traces.has(data.traceId))
  traces.add(data.traceId)
  assert.equal(data.success, status === 200)
  if (status !== 200) {
    assert.ok(data.error && data.code && data.data === null)
    return data
  }
  assert.equal(data.code, 'OK')
  if (r.headers.has('set-cookie'))
    cookie = r.headers.get('set-cookie').split(';')[0]
  return data.data
}
const docs = (path) => fetch(base + path, { headers: { Cookie: cookie } })
assert.equal((await docs('/openapi/v1.json')).status, 401)
assert.equal((await docs('/docs/')).status, 401)
assert.equal((await docs('/docs/scalar.js')).status, 401)
assert.equal((await send('operations', undefined, 401)).code, 'UNAUTHENTICATED')
assert.equal((await send('unknown', undefined, 404)).code, 'NOT_FOUND')
await send('industry', undefined, 401)
await send('lot-ledger?lot=L-RM01', undefined, 401)
await send('session', {}, 405)
await send('login', {}, 403, { 'X-Mes': '' })
await send('login', '{', 400)
assert.ok((await send('login', { login: ' ' }, 422)).fields.login)
await send('login', { login: 'viewer' })
assert.equal((await docs('/docs/')).status, 403)
assert.equal((await docs('/openapi/v1.json')).status, 403)
assert.equal((await send('session')).apiDocs, false)
assert.deepEqual((await send('lot-ledger?lot=L-RM01')).balance.issues, [])
await send('lot-ledger?lot=missing', undefined, 404)
await send('lot-ledger?lot=L-RM01&size=101', undefined, 422)
await send('industry', undefined, 403)
await send('operations', undefined, 403)
assert.equal(await send('logout', {}), null)
assert.equal(
  (await send('login?key=' + secret, { login: 'admin', password: secret }))
    .user,
  'admin',
)
assert.equal((await send('session')).apiDocs, true)
const industry = await send('industry')
assert.deepEqual(industry.templates.map(t=>t.code), ['food','cosmetics','household'])
assert.equal(industry.production.code,'food')
assert.equal(industry.board.published,null)
assert.ok((await send('state')).minutes > 0)
assert.ok(Array.isArray(await send('access-log')))
assert.ok(Array.isArray(await send('transfers')))
assert.deepEqual(
  (await send('operations')).migrations.map((m) => m.version),
  Array.from({length:61},(_,i)=>61-i),
)
const metrics = (await send('operations')).performance
assert.equal(metrics.trend.length, 10)
assert.equal(metrics.total.count, metrics.trend.reduce((n, x) => n + x.count, 0))
assert.ok(metrics.total.denied >= 1)
assert.ok(metrics.incidents.some(x => x.status === 403 && x.route === 'GET /api/v1/operations'))
assert.ok(!JSON.stringify(metrics).includes(secret))
assert.ok(!metrics.routes.some(x => x.route.includes('?') || x.route.includes('L-RM01')))
const invalid = await send(
  'actions/feed',
  { id: randomUUID(), device: 'D01', batch: 'B-2', qty: 0 },
  422,
)
assert.equal(invalid.code, 'VALIDATION_FAILED')
assert.ok(invalid.fields.qty && invalid.fields.lot)
assert.ok(
  (
    await send(
      'transfers/' + randomUUID() + '/control',
      { op: '取消', stage: '预检' },
      422,
    )
  ).fields.attempt,
)
assert.ok(
  (
    await send(
      'transfers/export',
      { id: 'bad', kind: '生产工单', format: 'csv' },
      422,
    )
  ).fields.id,
)
await send('photos/' + secret, undefined, 404)
const spec = await docs('/openapi/v1.json')
assert.equal(spec.status, 200, spec.ok ? '' : await spec.text())
const { paths, components, info } = await spec.json()
assert.equal(info.version, '8.1.0')
const previousRoutes = readFileSync(new URL('./fixtures/6.1.0-routes.txt', import.meta.url), 'utf8').trim().split(/\r?\n/)
const actualRoutes = Object.entries(paths).flatMap(([path, methods]) =>
  Object.keys(methods).map(method => method.toUpperCase() + ' ' + path))
assert.equal(previousRoutes.length, 225)
assert.deepEqual(actualRoutes.sort(), [...previousRoutes, 'GET /api/v1/identity', 'POST /api/v1/identity', 'GET /api/v1/operations/rollout-review', 'GET /api/v1/industry', 'POST /api/v1/industry','GET /api/v1/metrology','POST /api/v1/metrology','POST /api/v1/weighing/preview','GET /api/v1/process','POST /api/v1/process/routes','POST /api/v1/process/steps','GET /api/v1/lab/standards','POST /api/v1/lab/standards','GET /api/v1/lab/samples','POST /api/v1/lab/samples','POST /api/v1/process/industry','POST /api/v1/process/clearance','GET /api/v1/process/bulk','POST /api/v1/process/bulk'].sort())
assert.ok(components.schemas.FeedRequest?.properties.lot)
assert.ok(components.schemas.CountRequest?.properties.revision)
assert.ok(components.schemas.LotLedger?.properties.balance)
for (const section of ['sales','delivery','receivables','profit']) assert.ok(paths['/api/v1/'+section].get)
for (const action of ['wmsRule','wmsTask','wmsCancel','ioBind','overviewRule','overviewAct','hrEmployee','hrSkill','hrRoster','hrTime','hrRate','hrClose','hrExport','apsLine','apsPublish','plmFacts','plmCreate','plmTrial','plmSubmit','plmReview','plmRelease','plmRetire','plmWithdraw','qSpec','qInspect','qPlan','qApprove','qExecute','qVerify','qDispose','machineSave', 'serviceLog', 'repairOpen', 'repairAssign', 'repairFinish', 'repairAccept', 'stopLog', 'stopEnd', 'spareSave', 'sparePost', 'oeeSave','wmsBin','wmsPut','wmsMove','wmsPick','wmsCount','customerSave','salesPrice','sell','salesReturn','collection']) assert.ok(paths['/api/v1/actions/'+action].post)
assert.ok(paths['/api/v1/energy'].get && paths['/api/v1/energy/push'].post)
assert.ok(paths['/api/v1/finance'].get && paths['/api/v1/costing'].get)
for (const action of ['postPayable','payment','invoice','costInput','costRun','costPool','groupCreate','groupGrant','groupCatalog','groupImport','groupPlan','groupAccept','groupRoute','groupShip','groupReceive','groupBack','energyMeter','energyRead','energyRate','energyPost','costClose','costReopen']) assert.ok(paths['/api/v1/actions/'+action].post)
assert.ok(paths['/api/v1/sourcing'].get && paths['/api/v1/incoming'].get)
for (const action of ['vendorSave','inquire','quote','matchBill','incomingCheck'])
  assert.ok(paths['/api/v1/actions/'+action].post)
assert.ok(paths['/api/v1/purchases'].get&&paths['/api/v1/actions/poReceive'].post)
assert.ok(paths['/api/v1/mdm'].get && paths['/api/v1/mdm'].post)
assert.ok(paths['/api/v1/automation'].get && paths['/api/v1/automation'].post)
assert.ok(paths['/api/v1/security'].get && paths['/api/v1/security'].post)
assert.ok(paths['/api/v1/lot-ledger'].get)
assert.ok(paths['/api/v1/actions/stageWip'].post)
assert.ok(paths['/api/v1/actions/releaseWip'].post)
assert.ok(paths['/api/v1/actions/supplierReturn'].post)
assert.ok(paths['/api/v1/actions/replacement'].post)
assert.ok(components.schemas.SessionResponse?.properties.apiDocs)
assert.ok(!components.schemas.FeedRequest.required.includes('note'))
assert.ok(
  paths['/api/v1/transfers/upload'].post.requestBody.content[
    'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet'
  ],
)
assert.ok(paths['/api/v1/actions/feed'].post.responses['422'])
assert.ok(
  Object.values(paths).every((p) =>
    Object.values(p).every((method) => method.responses['200']),
  ),
)
assert.ok(
  paths['/api/v1/actions/feed'].post.parameters.some(
    (p) => p.name === 'X-Mes-Envelope',
  ),
)
assert.ok(
  paths['/api/v1/transfers/export'].post.requestBody.content[
    'application/json'
  ].schema.$ref.endsWith('ExportRequest'),
)
assert.ok((await docs('/docs/')).ok)
const log = readFileSync('.local/test-server.log', 'utf8')
assert.ok(!log.includes(secret))
const records = log
  .split('\n')
  .filter((l) => l.startsWith('{'))
  .map((l) => JSON.parse(l).Properties)
assert.ok(
  records.some(
    (r) =>
      r.Service === 'Api' &&
      r.Status === 422 &&
      r.RequestTrace === invalid.traceId &&
      r.ElapsedMs >= 0,
  ),
)
console.log(
  'Platform passed:',
  traces.size,
  'traces, protected API docs,',
  Object.keys(paths).length,
  'paths, schemas, validation, log privacy',
)
