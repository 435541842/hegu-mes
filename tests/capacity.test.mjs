import { test } from 'node:test'
import assert from 'node:assert/strict'
import { RuntimeClock, Latencies, targets, evaluate } from './capacity.mjs'
const sample = {
  timing: { elapsedMs: 60000, interrupted: false },
  latency: { samples: 1800, p95Ms: 120, p99Ms: 250 },
  errors: 0,
  expected: 1800,
  seconds: 60,
  limits: { p95Ms: 120, p99Ms: 250 },
}
test('Clock discontinuities, suspension and scheduling gaps invalidate the run', () => {
  for (const [m, w] of [
    [500, 4000],
    [500, -4000],
    [6500, 6500],
  ]) {
    const clock = new RuntimeClock(0, 0)
    clock.tick(m, w)
    assert.equal(
      evaluate({ ...sample, timing: clock.snapshot() }),
      'interrupted',
    )
  }
  const clock = new RuntimeClock(0, 0)
  for (let i = 500; i <= 60000; i += 500) clock.tick(i, i)
  assert.equal(
    evaluate({ ...sample, timing: clock.snapshot() }),
    'within-target',
  )
})
test('Missing targets, shortened runs, low pace, failures and compressed replay are distinct', () => {
  assert.equal(evaluate({ ...sample, limits: null }), 'measured')
  assert.equal(evaluate({ ...sample, seconds: 61 }), 'off-pace')
  assert.equal(evaluate({ ...sample, seconds: 45 }), 'off-pace')
  assert.equal(evaluate({ ...sample, expected: 1801 }), 'incomplete')
  assert.equal(evaluate({ ...sample, errors: 1 }), 'incomplete')
  assert.equal(evaluate({ ...sample, replay: true }), 'replay')
  assert.equal(
    evaluate({ ...sample, limits: { p95Ms: 120, p99Ms: 249 } }),
    'over-target',
  )
})
test('Latency distribution uses nearest rank, detects overflow and rejects invalid targets', () => {
  const bins = new Latencies()
  assert.equal(bins.percentile(0.95), null)
  for (let n = 1; n <= 100; n++) bins.add(n - 0.3)
  assert.equal(bins.summary().p95Ms, 95)
  assert.equal(bins.summary().p99Ms, 99)
  bins.add(60001)
  assert.equal(bins.summary().overRange, true)
  assert.throws(() => targets({ MES_CAPACITY_P95_MS: 100 }))
  assert.throws(() =>
    targets({ MES_CAPACITY_P95_MS: 200, MES_CAPACITY_P99_MS: 100 }),
  )
  assert.equal(targets({}), null)
})
