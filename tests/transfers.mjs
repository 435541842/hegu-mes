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
    cookies,
    terminal,
    act,
    state: () => api('state'),
    login: (login, password, status) =>
      api('login', { login, password }, status),
  }
}
import {
  zipSync,
  unzipSync,
  strToU8,
  strFromU8,
} from '../web/node_modules/fflate/esm/index.mjs'
import { setTimeout as delay } from 'node:timers/promises'
const admin = client(),
  viewer = client(),
  worker = client()
await admin.login('admin')
await viewer.login('viewer')
await worker.login('worker')
const day = (await admin.state()).today
const prefix = 'ASY-' + randomUUID().slice(0, 6)
const header = [
  '类型',
  '批号或工单号',
  '客商名称',
  '物料或产品编码',
  '数量',
  '生产日期',
  '收货日或计划日',
  '仓区',
  '产线号',
]
function workbook(data) {
  const rows = [header, ...data]
    .map(
      (values, i) =>
        '<row r="' +
        (i + 1) +
        '">' +
        values
          .map(
            (s, j) =>
              '<c r="' +
              String.fromCharCode(65 + j) +
              (i + 1) +
              '" t="inlineStr"><is><t>' +
              s +
              '</t></is></c>',
          )
          .join('') +
        '</row>',
    )
    .join('')
  // Keep the ZIP timestamp fixed so a retry has the same file digest.
  return zipSync({
    'xl/worksheets/sheet1.xml': strToU8(
      '<worksheet><sheetData>' + rows + '</sheetData></worksheet>',
    ),
  }, { mtime: new Date(2026, 0, 1) })
}
async function raw(user, path, body, status = 200) {
  const r = await fetch(base + '/api/v1/transfers/' + path, {
    method: body ? 'POST' : 'GET',
    headers: {
      'X-Mes': '1',
      ...(!body && { 'X-Mes-Envelope': '1' }),
      Cookie: [...user.cookies.values()].join('; '),
    },
    body,
  })
  assert.equal(r.status, status, path + ' ' + r.status)
  checks++
  return r
}
async function upload(data, user = admin, status = 200, key = randomUUID()) {
  const r = await raw(user, 'upload?id=' + key, workbook(data), status)
  if (status === 200) assert.equal((await r.json()).id, key)
  return key
}
async function wait(id, status, user = admin) {
  for (let i = 0; i < 150; i++) {
    const t = (await user.api('transfers')).find((r) => r.id === id)
    if (t && t.status === status) return t
    if (t && !['排队中', '处理中'].includes(t.status))
      assert.fail(JSON.stringify(t))
    await delay(200)
  }
  assert.fail('transfer timeout ' + id)
}
const control = (t, op, status = 200) =>
  admin.api(
    'transfers/' + t.id + '/control',
    { op, attempt: t.attempt, stage: t.stage, note: '盘点核对' },
    status,
  )
const open = [
  '期初库存',
  prefix,
  '客户' + prefix,
  'RM01',
  '132.125',
  day,
  day,
  '原料库',
]
const order = ['计划工单', prefix + 'WO', '', 'P001', '100', '', day, '', '11']
const data = [
  open,
  order,
  ['供应商', '', '客户' + prefix],
  ['客户', '', '分销' + prefix],
]
await worker.api('transfers', undefined, 403)
await upload(data, viewer, 403)
const id = await upload(data)
await upload(data, admin, 200, id)
await upload(data, admin, 409)
const preview = await wait(id, '待确认')
assert.equal(preview.total, 4)
await admin.api('transfers/' + preview.id + '/control',
  { op: ' 确认 ', attempt: preview.attempt, stage: preview.stage, note: ' ' }, 422)
await control({ ...preview, attempt: preview.attempt + 1 }, '确认', 409)
await control({ ...preview, stage: '入账' }, '确认', 409)
assert.equal((await wait(preview.id, '待确认')).attempt, preview.attempt)
const mine = 'messages?category=transfers&q='+id
const pending = (await admin.api(mine)).items[0]
assert.equal(pending.code,id)
assert.deepEqual((await admin.api('transfers?focus='+id)).map(t=>t.id),[id])
assert.deepEqual(await viewer.api('transfers?focus='+id),[])
assert.equal((await viewer.api(mine)).matched,0)
const seenJob={tokens:[pending.token],seen:true}
await admin.api('messages/read',seenJob)
assert(!(await admin.state()).lots.some((l) => l.code === prefix))
await control(preview, '确认')
await control(preview, '确认', 409)
const applied = await wait(id, '已完成')
assert.equal(applied.stage, '入账')
assert.equal((await admin.api(mine)).items[0].seen,false)
await admin.api('messages/read',seenJob,409)
assert.equal(
  (await admin.state()).lots.find((l) => l.code === prefix).qty,
  132.125,
)
const invalid = await upload([
  ...data,
  ['客户', '', '合法' + prefix],
  ['期初库存', 'Z' + prefix, 'X', 'RM01', 1, '2025-02-29', day],
])
const failed = await wait(invalid, '有错误')
assert.equal(failed.errors, 5)
const file = async (key) =>
  unzipSync(
    new Uint8Array(await (await raw(admin, key + '/file')).arrayBuffer()),
  )
assert.match(
  strFromU8((await file(invalid))['xl/worksheets/sheet1.xml']),
  /批号已存在/,
)
await raw(viewer, invalid + '/file', null, 409)
const race = [
  ['客户', '', '并发' + prefix],
  ['客户', '', '回滚' + prefix],
]
const ready = await wait(await upload(race), '待确认')
await admin.act('partner', { partnerKind: '客户', name: '并发' + prefix })
await control(ready, '确认')
await wait(ready.id, '有错误')
assert(!(await admin.state()).partners.some((p) => p.name === '回滚' + prefix))
const bad = await raw(admin, 'upload?id=' + randomUUID(), Buffer.from('broken'))
const retry = await wait((await bad.json()).id, '失败')
await control(retry, '重试')
await wait(retry.id, '失败')
const cancel = await wait(
  await upload([['客户', '', '取消' + prefix]]),
  '待确认',
)
await control(cancel, '取消')
await control(cancel, '确认', 409)
const submit = (kind, format = 'xlsx') =>
  admin.api('transfers/export', {
    id: randomUUID(),
    kind,
    format,
    from: '2020-01-01',
    to: day,
  })
for (const kind of [
  '库存明细',
  '生产工单',
  '报工记录',
  '质检记录',
  '出货记录',
  '客商档案',
  '操作流水',
]) {
  const exportId = (await submit(kind, kind === '操作流水' ? 'csv' : 'xlsx')).id
  const exported = await wait(exportId, '已完成')
  const archive = await file(exportId)
  if (kind === '操作流水')
    assert.match(strFromU8(archive['MES-001.csv']), /businessImport/)
  else assert(archive['xl/worksheets/sheet1.xml'])
  if (kind === '库存明细')
    assert.match(
      strFromU8(archive['xl/worksheets/sheet1.xml']),
      new RegExp(prefix),
    )
}
console.log(
  'Transfer queue, COPY, revalidation, rollback, role isolation, cancel, retry and 7 exports passed',
)
for (const kind of [
  'counts',
  'lots',
  'orders',
  'partners',
  'jobs',
  'shipments',
]) {
  const page = await admin.api('catalog?kind=' + kind + '&page=0')
  assert(page.items.length <= 100)
  if (kind === 'lots')
    assert.equal(
      (await admin.api('catalog?kind=lots&page=0&q=' + prefix)).items[0].qty,
      132.125,
    )
}
const lots = Array.from({ length: 270 }, (_, i) => [
  '期初库存',
  'PG-' + prefix + i,
  prefix,
  'RM01',
  12,
  day,
  day,
  '冷库',
])
const many = await wait(await upload(lots), '待确认')
await control(many, '确认')
await wait(many.id, '已完成')
const compact = await admin.api('state?compact=1')
assert(compact.paged.lots)
assert(compact.lots.length < 270)
const pages = await Promise.all(
  [0, 1, 2].map((n) =>
    admin.api(
      'catalog?kind=lots&zone=' +
        encodeURIComponent('冷库') +
        '&q=' +
        prefix +
        '&page=' +
        n,
    ),
  ),
)
assert.deepEqual(
  pages.map((p) => p.items.length),
  [100, 100, 70],
)
assert.equal(
  new Set(pages.flatMap((p) => p.items.map((l) => l.code))).size,
  270,
)
console.log(
  'Catalog filters, pagination, bounded inventory and 270 real balances verified',
)
for(const [,lot] of lots.slice(0,21)) await admin.act('freeze',{lot,value:true,note:'分批预警验证'})
const alertsPath='messages?category=stock&q=PG-'+prefix
const pageA=await admin.api(alertsPath)
const pageB=await admin.api(alertsPath+'&page=1')
assert.deepEqual([pageA.matched,pageA.items.length,pageB.items.length],[21,20,1])
const tokens=pageA.items.map(r=>r.token)
assert.ok(!tokens.includes(pageB.items[0].token))
await admin.api('messages/read',{tokens:[...tokens,pageB.items[0].token],seen:true},422)
await admin.api('messages/read',{tokens,seen:true})
assert.equal((await admin.api(alertsPath+'&filter=unread')).matched,1)
for(const [,lot] of lots.slice(0,21)) await admin.act('freeze',{lot,value:false,note:'已复核测试批次'})
await admin.api('messages/read',{tokens,seen:true},409)
console.log('Stock alerts 20+1 pagination, batch receipt and resolved alert rejection passed')


// Alter only these two fixtures in the throwaway schema supplied by scripts/test.sh.
if (process.argv[2]) {
  const {execFileSync} = await import('node:child_process')
  const schema = process.argv[2]
  assert.match(schema, /^test_[a-f0-9]{32}$/)
  const task = await wait(await upload([['客户', '', '改权' + prefix]]), '待确认')
  const done = await wait((await submit('库存明细')).id, '已完成')
  assert.equal(done.downloadable, true)
  for (const id of [task.id, done.id]) assert.match(id, /^[a-f0-9-]{36}$/)
  execFileSync('psql', [
    '-XAtqw', '-h', '127.0.0.1', '-p', process.env.HEGU_TEST_PORT || '55437', '-U', 'hegu', '-d', 'postgres',
    '-v', 'ON_ERROR_STOP=1', '-c',
    `update ${schema}.transfers set actor_version='old' where id in ('${task.id}','${done.id}')`,
  ])
  const list = await admin.api('transfers')
  for (const id of [task.id, done.id]) {
    const row = list.find(t => t.id === id)
    assert.equal(row.stale, true)
    assert.equal(row.downloadable, false)
  }
  await raw(admin, done.id + '/file', undefined, 403)
  await admin.api('transfers/' + done.id + '/permit', {}, 403)
  await control(task, '确认', 409)
  await control(task, '取消')
  assert.equal((await admin.api('transfers')).find(r => r.id === task.id).status, '已取消')
  console.log('Stale transfer versions blocked for file, permit and confirmation, cancellation passed')
}
