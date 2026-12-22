import { Latencies, monitor, publish, targets } from './capacity.mjs'
const limits = targets()
import assert from 'node:assert/strict'
import { setTimeout as pause } from 'node:timers/promises'

const base = process.env.BASE
assert.equal(base, 'http://127.0.0.1:5381')
const clients = Number(process.env.CLIENTS ?? 24)
const seconds = Number(process.env.SOAK_SECONDS ?? 180)
const think = Number(process.env.THINK_MS ?? 120)
for (const [n, min, max] of [
  [clients, 1, 80],
  [seconds, 1, 28800],
  [think, 0, 10000],
])
  assert(Number.isInteger(n) && n >= min && n <= max)
const sessions = []
for (let i = 0; i < clients; i++) {
  const login = ['admin', 'operator', 'viewer', 'warehouse'][i % 4]
  const res = await fetch(base + '/api/v1/login', {
    method: 'POST',
    headers: { 'X-Mes': '1', 'Content-Type': 'application/json' },
    body: JSON.stringify({ login }),
  })
  assert.equal(res.status, 200)
  assert.equal((await res.json()).user, login)
  sessions.push({ login, Cookie: res.headers.get('set-cookie').split(';')[0] })
}
const latency = new Latencies()
const results = {}
let total = 0,
  failures = 0
const finish = monitor()
const start = performance.now()
await Promise.all(
  sessions.map(async ({ Cookie, login }, i) => {
    let round = i
    while (performance.now() - start < seconds * 1000) {
      const path =
        login === 'admin' && round % 10 === 0
          ? 'operations'
          : round % 3 === 0
            ? 'state'
            : 'session'
      round++
      const before = performance.now()
      try {
        const r = await fetch(base + '/api/v1/' + path, {
          headers: { Cookie },
          signal: AbortSignal.timeout(15000),
        })
        const obj = await r.json()
        assert.equal(r.status, 200)
        assert(
          path === 'session'
            ? obj.user === login
            : path === 'operations'
              ? obj.performance && obj.worker
              : obj.minutes > 0,
        )
        results[path] = (results[path] ?? 0) + 1
      } catch (e) {
        if (++failures <= 3) console.error(login, path, e.message)
      }
      const ms = Math.ceil(performance.now() - before)
      latency.add(ms)
      total++
      if (think) await pause(think)
    }
  }),
)
publish({
  kind: 'read',
  clients,
  seconds,
  think,
  total,
  results,
  errors: failures,
  timing: finish(),
  latency: latency.summary(),
  expected: total,
  replay: false,
  limits,
})
assert.equal(failures, 0)
assert(total >= clients)
