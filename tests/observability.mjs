// One disposable database schema, one loopback collector. Never connect to a production API.
import assert from 'node:assert/strict'
import { randomBytes, randomUUID } from 'node:crypto'
import { createServer } from 'node:http'
import { execFileSync, spawn } from 'node:child_process'
import { mkdtempSync, openSync, readFileSync } from 'node:fs'
import { setTimeout as sleep } from 'node:timers/promises'

const base = 'http://127.0.0.1:5406'
const dir = mkdtempSync('.local/observe-')
const log = dir + '/test.log'
const fd = openSync(log, 'w', 0o600)
const secret = randomBytes(32).toString('hex')
const sentinel = 'secret-' + randomUUID()
const packets = []
const sink = createServer(async (req, res) => {
  const chunks = []
  for await (const chunk of req) chunks.push(chunk)
  assert.equal(req.url, '/v1/traces')
  assert.match(req.headers['content-type'], /protobuf/)
  packets.push(Buffer.concat(chunks))
  res.writeHead(200, { 'Content-Type': 'application/x-protobuf' })
  res.end()
})
await new Promise((resolve) => sink.listen(0, '127.0.0.1', resolve))
const server = spawn('bash', ['scripts/start.sh'], {
  stdio: ['ignore', fd, fd],
  env: {
    ...process.env,
    MES_API_DOCS: '0',
    PORT: '5406',
    MES_TEST: '1',
    MES_METRICS_TOKEN: secret,
    MES_TRACE_RATIO: '1',
    OTEL_BSP_SCHEDULE_DELAY: '250',
    MES_OTLP_TRACES: 'http://127.0.0.1:' + sink.address().port + '/v1/traces',
  },
})
const headers = {
  'Content-Type': 'application/json',
  'X-Mes': '1',
  'X-Terminal': randomUUID(),
}
async function api(path, body, status = 200, more = {}) {
  const r = await fetch(base + '/api/v1/' + path, {
    method: body ? 'POST' : 'GET',
    headers: { ...headers, ...more },
    body: body ? JSON.stringify(body) : undefined,
    signal: AbortSignal.timeout(12000),
  })
  const raw = await r.text()
  assert.equal(r.status, status, path + ' ' + raw.slice(0, 90))
  if (r.headers.has('set-cookie'))
    headers.Cookie = r.headers.get('set-cookie').split(';')[0]
  return raw ? JSON.parse(raw) : null
}
const readLog = () => readFileSync(log, 'utf8')
try {
  let schema
  for (let i = 0; i < 180; i++) {
    if (server.exitCode !== null) throw new Error('Startup failed: ' + log)
    schema = readLog().match(/^MES_TEST_SCHEMA=(test_[a-f0-9]{32})$/m)?.[1]
    if (schema && (await fetch(base + '/health/worker').catch(() => null))?.ok)
      break
    await sleep(500)
  }
  assert.match(schema, /^test_[a-f0-9]{32}$/)
  assert.equal(Number(readFileSync('.local/server-5406.pid')), server.pid)
  const sql = (q) =>
    execFileSync(
      '.local/pgtools/dist/bin/psql',
      [
        '-XAtqw',
        '-h',
        '127.0.0.1',
        '-p',
        process.env.HEGU_TEST_PORT || '55437',
        '-U',
        'hegu',
        '-d',
        'postgres',
        '-v',
        'ON_ERROR_STOP=1',
        '-c',
        'set search_path=' + schema + ';' + q,
      ],
      {
        encoding: 'utf8',
        env: {
          ...process.env,
          PGPASSWORD: readFileSync('.local/dbpass', 'utf8').trim(),
        },
      },
    ).trim()
  const scrape = (token) =>
    fetch(base + '/metrics', {
      headers: token ? { Authorization: 'Bearer ' + token } : {},
    })
  assert.equal((await scrape()).status, 401)
  assert.equal((await scrape('wrong')).status, 401)
  await api('login', { login: 'viewer' })
  await api('operations', null, 403)
  await api('login', { login: 'admin' })
  const status = await api('operations?q=' + sentinel)
  assert(status.telemetry.tracing)
  assert(status.telemetry.latest.host.workingSet > 0, log)
  assert(status.telemetry.history.length > 0)
  assert(!JSON.stringify(status.telemetry).includes(sentinel))
  const response = await scrape(secret)
  assert.equal(response.status, 200)
  const text = await response.text()
  assert.match(text, /hegu_sample_fresh 1\n/)
  assert.match(text, /hegu_http_errors_total \d+/)
  assert.match(text, /hegu_process_resident_bytes [1-9]/)
  const bucket = [
    ...text.matchAll(/hegu_http_duration_seconds_bucket\{le="[^"]+"\} (\d+)/g),
  ].map((m) => Number(m[1]))
  assert.equal(bucket.length, 11)
  assert.deepEqual(
    bucket,
    [...bucket].sort((a, b) => a - b),
  )
  assert.equal(
    bucket.at(-1),
    Number(text.match(/hegu_http_duration_seconds_count (\d+)/)[1]),
  )
  assert(!text.includes(secret) && !text.includes(sentinel))
  console.log(
    'Protected metrics, bounded histogram, history and administrator access passed',
  )
  const trace = randomBytes(16).toString('hex')
  const id = randomUUID()
  const job = {
    id,
    kind: '库存明细',
    format: 'xlsx',
    from: '2020-01-01',
    to: new Date().toISOString().slice(0, 10),
  }
  await api('transfers/export', job, 200, {
    traceparent: '00-' + trace + '-0123456789abcdef-01',
  })
  const parent = sql("select traceparent from transfers where id='" + id + "'")
  assert.equal(parent.split('-')[1], trace)
  for (let n = 0; n < 120; n++) {
    if (
      packets.some(
        (b) =>
          b.includes('transfer.process') &&
          b.includes(Buffer.from(trace, 'hex')),
      )
    )
      break
    await sleep(200)
  }
  assert.equal(
    sql("select status from transfers where id='" + id + "'"),
    '已完成',
  )
  const worker = packets.find(
    (b) =>
      b.includes('transfer.process') && b.includes(Buffer.from(trace, 'hex')),
  )
  assert(
    worker &&
      worker.includes(Buffer.from(parent.split('-')[2], 'hex')) &&
      worker.includes('Hegu.MES.Worker'),
  )
  assert(
    packets.some(
      (b) =>
        b.includes('Hegu.MES.Api') &&
        b.includes('db.Create') &&
        b.includes(Buffer.from(trace, 'hex')),
    ),
  )
  for (const b of packets)
    for (const privateText of [
      secret,
      sentinel,
      id,
      'insert into transfers',
      '库存明细',
      headers.Cookie,
    ])
      assert(!b.includes(privateText))
  console.log(
    'OTLP HTTP protobuf received from API and Worker with shared trace and parent span',
  )
  const fake = randomUUID()
  sql(
    "insert into ops_samples(instance,sampled_at,summary) select '" +
      fake +
      "',now()-n*interval '15 seconds',jsonb_build_object('waitMs',50000,'locks',1) from generate_series(0,2)n",
  )
  await api('operations/alerts/scan', {})
  await api('operations/alerts/scan', {})
  assert.equal(
    sql("select count(*) from ops_alerts where code='db-wait' and active"),
    '1',
  )
  console.log('Repeated sustained lock warning created exactly one incident')
  if (process.env.BROWSER_TEST === '1') {
    const { check } = await import('../web/observability.mjs')
    await check(base)
  }
} finally {
  if (server.exitCode === null) server.kill('SIGTERM')
  sink.close()
  sink.closeAllConnections()
}
