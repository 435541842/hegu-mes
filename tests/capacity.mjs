// Pure scoring functions are shared by the local read soak and the isolated HA drill.
import { writeFileSync } from 'node:fs'

export class RuntimeClock {
  constructor(mono = performance.now(), wall = Date.now()) {
    this.start = this.last = mono
    this.wall = this.firstWall = wall
    this.maxGapMs = this.driftMs = this.elapsedMs = 0
  }
  tick(mono = performance.now(), wall = Date.now()) {
    this.maxGapMs = Math.max(this.maxGapMs, mono - this.last, wall - this.wall)
    this.elapsedMs = mono - this.start
    this.driftMs = Math.max(
      this.driftMs,
      Math.abs(wall - this.firstWall - this.elapsedMs),
    )
    this.last = mono
    this.wall = wall
  }
  snapshot() {
    return {
      elapsedMs: Math.round(this.elapsedMs),
      wallMs: this.wall - this.firstWall,
      maxGapMs: Math.round(this.maxGapMs),
      driftMs: Math.round(this.driftMs),
      interrupted: this.maxGapMs > 5000 || this.driftMs > 2000,
    }
  }
}

export function monitor() {
  const clock = new RuntimeClock()
  const id = setInterval(() => clock.tick(), 500)
  id.unref()
  return () => {
    clearInterval(id)
    clock.tick()
    return clock.snapshot()
  }
}

export class Latencies {
  buckets = new Uint32Array(60001)
  count = 0
  maxMs = 0
  add(ms) {
    const n = Math.ceil(ms)
    this.buckets[Math.min(n, 60000)]++
    this.count++
    this.maxMs = Math.max(this.maxMs, n)
  }
  percentile(q) {
    if (!this.count) return null
    let sum = 0
    return this.buckets.findIndex(
      (n) => (sum += n) >= Math.ceil(this.count * q),
    )
  }
  summary() {
    return {
      samples: this.count,
      p50Ms: this.percentile(0.5),
      p95Ms: this.percentile(0.95),
      p99Ms: this.percentile(0.99),
      maxMs: this.maxMs,
      overRange: this.maxMs > 60000,
    }
  }
}

export function targets(env = process.env) {
  const p95 = env.MES_CAPACITY_P95_MS,
    p99 = env.MES_CAPACITY_P99_MS
  if (p95 === undefined && p99 === undefined) return null
  if (
    ![p95, p99].every((n) => /^[1-9]\d{0,4}$/.test(n)) ||
    Number(p95) > Number(p99) ||
    Number(p99) > 60000
  )
    throw new Error('请同时设置 1–60000 毫秒的 P95、P99 目标，P95 不得高于 P99')
  return { p95Ms: Number(p95), p99Ms: Number(p99) }
}

export function evaluate({
  timing,
  latency,
  errors,
  seconds,
  expected,
  replay,
  limits,
}) {
  if (timing.interrupted) return 'interrupted'
  if (
    errors ||
    !latency.samples ||
    latency.samples !== expected ||
    latency.overRange
  )
    return 'incomplete'
  if (replay) return 'replay'
  if (
    timing.elapsedMs < seconds * 1000 - 5 ||
    timing.elapsedMs > seconds * 1050 + 1000
  )
    return 'off-pace'
  if (!limits) return 'measured'
  return latency.p95Ms <= limits.p95Ms && latency.p99Ms <= limits.p99Ms
    ? 'within-target'
    : 'over-target'
}

export function publish(data, path) {
  const verdict = evaluate(data)
  const report = {
    ...data,
    verdict,
    rps:
      data.timing.interrupted || data.replay
        ? null
        : Math.round(
            (1000 * data.latency.samples) / Math.max(1, data.timing.elapsedMs),
          ),
  }
  const { before, after, ...summary } = report
  console.log(JSON.stringify(summary))
  if (path)
    writeFileSync(path, JSON.stringify(report, null, 2) + '\n', { mode: 0o600 })
  if (!['within-target', 'measured', 'replay'].includes(verdict))
    process.exitCode = 1
}
