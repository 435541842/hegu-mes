import { photo } from './inspection-photo.mjs'
import assert from 'node:assert/strict'
import { randomUUID } from 'node:crypto'
import { readFileSync, writeFileSync } from 'node:fs'
const lab = process.env.MES_LAB,
  phase = process.argv[2]
assert.match(lab, /\/\.local\/(drill|auto)-[a-zA-Z0-9_-]+$/)
const saved = lab + '/replay.json'
let requests = 0
const client = (port, terminal = randomUUID(), cookies = {}) => {
  if (process.env.MES_AUTO_LAB === '1') port = port === 5912 ? 5342 : 5341
  const api = async (path, body, expected = 200) => {
    const response = await fetch(
      'https://127.0.0.1:' + port + '/api/v1/' + path,
      {
        method: body ? 'POST' : 'GET',
        signal: AbortSignal.timeout(15000),
        headers: {
          'X-Terminal': terminal,
          'X-Mes': '1',
          'Content-Type': 'application/json',
          Cookie: Object.values(cookies).join('; '),
        },
        body: JSON.stringify(body),
      },
    )
    requests++
    const text = await response.text()
    assert(
      [expected].flat().includes(response.status),
      path + ' ' + response.status + ' ' + text.slice(0, 200),
    )
    for (const raw of response.headers.getSetCookie())
      cookies[raw.split('=')[0]] = raw.split(';')[0]
    return text ? JSON.parse(text) : {}
  }
  return {
    api,
    cookies,
    terminal,
    login: () =>
      api('login', { login: 'admin', password: process.env.MES_PASS_ADMIN }),
    act: (name, p, status) =>
      api(
        'actions/' + name,
        { id: randomUUID(), terminal, device: 'D01', ...p },
        status,
      ),
  }
}
import { setTimeout as delay } from 'node:timers/promises'
import { Readable } from 'node:stream'
import { pipeline } from 'node:stream/promises'
import { createWriteStream } from 'node:fs'
const site = client(5911)
await site.login()
const headers = { 'X-Mes': '1', Cookie: Object.values(site.cookies).join('; ') }
const url = 'https://127.0.0.1:5911/api/v1/transfers/'
if (phase === 'queue') {
  await site.act('material', {
    code: 'MAT',
    name: '混测物料',
    unit: '袋',
    kind: '主料',
    days: 365,
  })
  await site.act('product', {
    code: 'MIX',
    name: '混测',
    bom: 'MAT',
    mode: '手动',
  })
  const r = await fetch(url + 'upload?id=' + randomUUID(), {
    method: 'POST',
    headers,
    body: readFileSync(lab + '/in.xlsx'),
  })
  assert.equal(r.status, 200)
  console.log('Uploaded 500k orders')
} else {
  const importJob = async () =>
    (await site.api('transfers')).find((t) => t.kind === '业务导入')
  const day = new Date().toISOString().slice(0, 10)
  await site.act('receive', {
    material: 'MAT',
    qty: 60000,
    lot: 'MIX-LOT',
    supplier: '混测',
    made: day,
  })
  const stations = []
  for (let line = 1; line <= 15; line++) {
    await site.act('configure', {
      line,
      minutes: 30,
      report: '工位独立',
      allocation: '预分配数量',
      interval: 30,
      printing: '按需打印',
      printer: '包装区 01',
      backup: '包装区 02',
      failure: '暂停装箱',
      stations: '投料=D01,D02,D03,D04',
    })
    const { wo } = await site.act('order', { line, qty: 10000, product: 'MIX' })
    const { batch } = await site.act('start', { wo })
    await site.act('inspect', {
      batch,
      kind: '清场',
      passed: true,
      photo,
    })
    for (const device of ['D01', 'D02', 'D03', 'D04']) {
      const station = client(stations.length % 2 ? 5921 : 5911, randomUUID(), {
        ...site.cookies,
      })
      const { code } = await site.api('terminal', {
        mode: 'enroll',
        line,
        target: device,
        note: '混合测试',
      })
      await station.api('terminal', { mode: 'activate', code })
      await site.act('issue', {
        batch,
        lot: 'MIX-LOT',
        qty: 1000,
        target: device,
      })
      stations.push(() =>
        station.act('feed', { batch, device, lot: 'MIX-LOT', qty: 1 }),
      )
    }
  }
  let t = await importJob()
  for (let i = 0; i < 360 && ['处理中', '排队中'].includes(t.status); i++) {
    await delay(500)
    t = await importJob()
  }
  assert.equal(t.status, '待确认', JSON.stringify(t))
  assert(t.attempt >= 2)
  console.log('Worker recovery verified', t.attempt, t.total)
  const start = performance.now()
  await site.api('transfers/' + t.id + '/control', {
    op: '确认',
    attempt: t.attempt,
    stage: t.stage,
    note: '压测',
  })
  const { id } = await site.api('transfers/export', {
    id: randomUUID(),
    kind: '操作流水',
    format: 'csv',
    from: '2020-01-01',
    to: '2020-12-31',
  })
  const times = []
  for (let i = 0; i < 600; i++) {
    await Promise.all(
      stations.map(async (scan) => {
        const a = performance.now()
        await scan()
        times.push(performance.now() - a)
      }),
    )
    const list = await site.api('transfers')
    if (i % 20 === 0)
      console.log(
        'round',
        i + 1,
        list.map((x) => [x.kind, x.status, x.done]),
      )
    assert(
      !list.some((x) => ['失败', '有错误'].includes(x.status)),
      JSON.stringify(list),
    )
    if (list.every((x) => x.status === '已完成')) break
    await delay(250)
  }
  const all = await site.api('transfers')
  assert(all.every((x) => x.status === '已完成'))
  assert.equal(all.find((x) => x.id === id).done, 5000000)
  times.sort((a, b) => a - b)
  console.log(
    JSON.stringify({
      seconds: (performance.now() - start) / 1000,
      feeds: times.length,
      p95: times[Math.ceil(0.95 * times.length) - 1],
      p99: times[Math.ceil(0.99 * times.length) - 1],
      max: times.at(-1),
    }),
  )
  assert.equal(stations.length, 60)
  writeFileSync(lab + '/scans.txt', String(times.length))
  const began = performance.now()
  const state = await site.api('state?compact=1')
  assert(state.paged.orders && state.orders.length <= 265)
  assert.equal(
    state.orderSummary.reduce((n, g) => n + g.n, 0),
    500015,
  )
  console.log(
    'after import compact state bytes',
    Buffer.byteLength(JSON.stringify(state)),
    'ms',
    Math.round(performance.now() - began),
  )
  const page = await site.api('catalog?kind=orders&page=0&q=PERF-')
  assert.equal(page.items.length, 100)
  assert(page.more)
  const file = await fetch(url + id + '/file', { headers })
  assert.equal(file.status, 200)
  await pipeline(
    Readable.fromWeb(file.body),
    createWriteStream(lab + '/out.zip'),
  )
}
