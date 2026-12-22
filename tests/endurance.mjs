import { Latencies, monitor, publish, targets } from './capacity.mjs'
import assert from 'node:assert/strict'
import { randomUUID } from 'node:crypto'
import { setTimeout as delay } from 'node:timers/promises'

// Run only after scripts/drill.sh has created a disposable TLS cluster and paired 30 devices.
export async function endurance(site, remote, devices, today) {
  const limits = targets()
  const replay = process.env.SHIFT_REPLAY === '1'
  const rounds = Number(process.env.SOAK_SECONDS)
  assert(Number.isInteger(rounds) && rounds > 0 && rounds <= 43200)
  assert.equal(devices.length, 30)
  const lot = 'ENDURANCE'
  await site.act('receive', {
    lot,
    material: 'M',
    qty: rounds * devices.length,
    made: today,
    supplier: '连续负载样本',
  })
  await Promise.all(
    devices.map(({ batch, device }) =>
      site.act('issue', { batch, lot, target: device, qty: rounds }),
    ),
  )
  const scans = new Latencies(),
    traces = new Latencies()
  let retries = 0
  let reports = 0
  const firstDay = (await site.api('production-day')).day
  const baseline = replay ? await remote.api('management?from='+firstDay+'&to='+firstDay) : null
  // Sample each API separately. No connection strings, station cookies or operator data in the report.
  async function inspectNodes() {
    return Promise.all(
      [site, devices[1].station].map(async (node) => {
        const { scanCapacity, connections, replicas } =
          await node.api('operations')
        return {
          scanCapacity,
          connections,
          streaming: replicas.filter((r) => r.state === 'streaming').length,
        }
      }),
    )
  }
  const before = await inspectNodes()
  let after
  const finish = monitor()
  let errors = 0,
    completed = 0,
    renewed = performance.now()
  let next = renewed
  try {
    for (let n = 1; n <= rounds; n++) {
      if (performance.now() - renewed > 8 * 3600000) {
        await site.login()
        await remote.login()
        for (const { station } of devices)
          station.cookies['__Host-hegu-site'] = site.cookies['__Host-hegu-site']
        renewed = performance.now()
      }
      const outcomes = await Promise.allSettled(
        devices.map(async ({ station, batch, device }) => {
          const entry = { id: randomUUID(), batch, device, lot, qty: 1 }
          const t = performance.now()
          await station.act('feed', entry)
          scans.add(performance.now() - t)
          if (n % 10 === 0) {
            await station.act('feed', entry)
            retries++
          }
        }),
      )
      const failed = outcomes.filter((r) => r.status === 'rejected')
      if (failed.length) {
        errors = failed.length
        throw failed[0].reason
      }
      completed = n
      if (replay && n % 15 === 0) {
        await Promise.all(
          devices
            .filter((_, i) => i % 2 === 0)
            .map(async ({ station, batch, device }) => {
              const r = await station.act('report', {
                batch,
                device,
                qty: 1,
                scrap: 0,
                loose: 0,
              })
              assert(r.confirmed)
              reports++
            }),
        )
      }
      if (n % (replay ? 60 : 15) === 0 || n === rounds) {
        const t = performance.now()
        const batch = devices[(Math.ceil(n / 15) * 2) % devices.length].batch
        const result = await remote.api('trace/' + batch)
        traces.add(performance.now() - t)
        assert.equal(
          result.events.filter((e) => e.action === 'feed' && e.lot === lot)
            .length,
          2 * n,
        )
        const state = await site.api('state?compact=1')
        const balances = state.allocations.filter((a) => a.lot === lot)
        assert.equal(balances.length, devices.length)
        assert(balances.every((a) => a.qty === rounds - n && a.reserved === 0))
        assert.equal(state.lots.find((l) => l.code === lot).qty, 0)
        console.log(
          'verified rounds',
          n,
          'feeds',
          scans.count,
          'replayed',
          retries,
        )
      }
      if (!replay) {
        // If an entire interval was missed, start a new cadence, never drain a backlog.
        next += 1000
        if (performance.now() > next) next = performance.now() + 1000
        await delay(Math.max(0, next - performance.now()))
      }
    }
    if (replay) {
      const lastDay = (await site.api('production-day')).day
      const report = await remote.api(
        'management?from=' + firstDay + '&to=' + lastDay,
      )
      assert.equal(reports, 720)
      assert.equal(
        report.activity.reduce((s, r) => s + r.confirmed, 0) - baseline.activity.reduce((s,r)=>s+r.confirmed,0),
        reports,
      )
      assert.equal(
        report.orders.reduce((s, r) => s + r.done, 0) - baseline.orders.reduce((s,r)=>s+r.done,0),
        reports,
      )
      console.log(
        '12-hour workload compressed to 720 scan rounds. Verified',
        reports,
        'production reports in management totals',
      )
    }
    after = await inspectNodes()
    for (let i = 0; i < before.length; i++) {
      const start = before[i].scanCapacity.metrics
      const end = after[i].scanCapacity.metrics
      assert.equal(before[i].streaming, 2)
      assert.equal(after[i].streaming, 2)
      assert.equal(end.since, start.since, 'API restarted during scan run')
      assert.equal(
        end.admitted - start.admitted,
        (rounds + Math.floor(rounds / 10)) * 15,
      )
      assert.equal(end.rejected, start.rejected)
      assert.equal(end.lockTimeouts, start.lockTimeouts)
    }
  } catch (error) {
    errors ||= 1
    throw error
  } finally {
    publish(
      {
        kind: 'scan',
        before,
        after,
        seconds: replay ? null : rounds,
        replay,
        rounds,
        completed,
        reports,
        clients: devices.length,
        expected: rounds * devices.length,
        retries,
        errors,
        timing: finish(),
        latency: scans.summary(),
        trace: traces.summary(),
        limits,
      },
      process.env.MES_LAB + '/capacity.json',
    )
  }
}
