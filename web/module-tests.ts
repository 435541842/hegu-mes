import assert from 'node:assert/strict';
import test from 'node:test';
import { ref } from 'vue';
import menus from '../tests/fixtures/6.1.0-menus.json';
import { useWorkspaceAccess } from './src/workspace/useWorkspaceAccess';
import { changeScheduler } from './src/workspace/changeScheduler';
import { scanDenial, reportDenial } from './src/production/offlinePolicy';

for (const [roleKey, expected] of Object.entries(menus)) {
  test('6.1 menu compatibility / ' + roleKey, () => {
    const session = ref({ roleKey, onsite: true });
    const access = useWorkspaceAccess({ session, s: ref({}) });
    const allowed = [...expected];
    if (['admin', 'qc', 'leader', 'operator', 'viewer', 'worker', 'data', 'warehouse'].includes(roleKey))
      allowed.splice(allowed.indexOf('sop'), 0, 'process');
    assert.deepEqual(access.visibleNav.value.map(n => n.k), allowed);
    session.value.onsite = false;
    assert.equal(access.canScan.value, false);
    assert.equal(access.canReconcile.value, false);
    assert.equal(access.canImport.value, false);
  });
}

test('expiring roles and remote access', () => {
  const session = ref({ roleKey: 'custom', onsite: true, management: ['poCreate'] });
  const actions = ['poCreate', 'reserve', 'reconcile'];
  const s = ref({ access: { actions, roles: [{ menus: ['purchase'], actions, until: '2027-01-01T00:00:00Z' }] } });
  const access = useWorkspaceAccess({ session, s });
  const expires = Date.parse(s.value.access.roles[0].until);
  access.accessTime.value = expires - 1;
  assert.deepEqual(access.visibleNav.value.map(n => n.k), ['purchase']);
  assert(access.allowed('hold') && access.allowed('settle') && access.canCleanQueue.value);
  session.value.onsite = false;
  assert(!access.allowed('hold') && !access.canCleanQueue.value);
  assert(access.purchaseWrite.value);
  access.accessTime.value = expires;
  assert.deepEqual(access.visibleNav.value, []);
  assert(!access.purchaseWrite.value);
});

test('offline scan fences', () => {
  const now = Date.parse('2026-12-21T02:00:00Z');
  const iso = (ms: number) => new Date(now + ms).toISOString();
  const grant = { expires: iso(1) };
  const batch = { rules: { mode: '数量', limit: 12, strict: true }, qty: 11 };
  assert.equal(scanDenial(grant, batch, {}, iso(10000), now), '');
  assert(scanDenial(grant, batch, {}, iso(10001), now));
  assert(scanDenial(grant, batch, {}, iso(0), now+1));
  for (const lot of [{ frozen: true }, { upstream: true }, undefined])
    assert(scanDenial(grant, batch, lot, iso(0), now));
  for (const g of [undefined, { ...grant, blocked: true }, { ...grant, cutoff: true }])
    assert(scanDenial(g, batch, {}, iso(0), now));
  batch.qty++;
  assert.match(scanDenial(grant, batch, {}, iso(0), now), /严格分批/);
  batch.rules.strict = false;
  assert.equal(scanDenial(grant, batch, {}, iso(0), now), '');
});

test('offline reports reject invalid measurements and unauthorized workers', () => {
  assert(reportDenial({ qty: 1 }, '线长统一', 'worker'));
  assert.equal(reportDenial({ qty: 1, scrap: 0.125 }, '线长统一', 'leader'), '');
  for (const qty of [0, -1, NaN, 0.1, 2 ** 53]) assert(reportDenial({ qty }, '', 'worker'));
  for (const loose of [-1, 0.0001, Infinity]) assert(reportDenial({ qty: 1, loose }, '', 'leader'));
});

test('coalesce changes, drain once and cancel scheduled callbacks on disposal', async () => {
  const tick = () => new Promise(resolve => setTimeout(resolve, 5));
  let complete!: () => void;
  const pending = new Promise<void>(resolve => { complete = resolve; });
  let calls = 0;
  const scheduler = changeScheduler(async () => { calls++; await pending; }, 0);
  for (let i=0; i<100; i++) scheduler.changed();
  await tick();
  assert.equal(calls, 1);
  for (let i=0; i<100; i++) scheduler.changed();
  await tick();
  assert.equal(calls, 1);
  complete();
  await Promise.resolve();
  await tick();
  assert.equal(calls, 2);
  scheduler.changed();
  scheduler.dispose();
  scheduler.changed();
  await tick();
  assert.equal(calls, 2);
});

import { effectScope } from 'vue';
import { HubConnectionBuilder, HubConnectionState } from '@microsoft/signalr';
import { useLiveWorkspace } from './src/workspace/useLiveWorkspace';

test('logout and unmount release listeners, hub and timers, even after a delayed start', async () => {
  const original = HubConnectionBuilder.prototype.build;
  const events = new EventTarget();
  const timers = new Set<number>();
  const handlers = new Map<string, Function>();
  let opened = 0, closed = 0, reconnects = 0, reads = 0;
  let next = 0;
  const fake = {
    state: HubConnectionState.Disconnected,
    on: (name: string, f: Function) => handlers.set(name, f),
    off: (name: string) => handlers.delete(name),
    onreconnected() {},
    async start() { opened++; this.state = HubConnectionState.Connected; },
    async stop() { closed++; this.state = HubConnectionState.Disconnected; },
  };
  const realClear = globalThis.clearInterval;
  Object.assign(globalThis, { window: Object.assign(events, {
    setInterval() { timers.add(++next); return next; }
  }), clearInterval: (id: number) => timers.delete(id) });
  HubConnectionBuilder.prototype.build = () => fake as any;
  const scope = effectScope();
  try {
    const logged = ref(true);
    const start = scope.run(() => useLiveWorkspace({
      logged, offline: ref(false),
      async reload() { reads++; },
      async reconnect() { reconnects++; return false; },
      tick() {}, async poll() {}, onError: assert.fail,
    }))!;
    start();
    start();
    assert.equal(opened, 1);
    assert.equal(timers.size, 2);
    handlers.get('changed')!();
    logged.value = false;
    assert.equal(timers.size, 0);
    assert.equal(handlers.size, 0);
    events.dispatchEvent(new Event('online'));
    assert.equal(reconnects, 0);
    logged.value = true;
    start();
    events.dispatchEvent(new Event('online'));
    await new Promise(resolve => setTimeout(resolve, 900));
    assert.equal(reconnects, 2, 'retry a missed reconnect only once');
    events.dispatchEvent(new Event('online'));
    await Promise.resolve();
    events.dispatchEvent(new Event('offline'));
    await new Promise(resolve => setTimeout(resolve, 900));
    assert.equal(reconnects, 3, 'a new outage cancels the pending retry');
    scope.stop();
    start();
    events.dispatchEvent(new Event('offline'));
    assert.equal(reads, 1);
    assert.equal(opened, 2);
    assert.equal(closed, 2);
    assert.equal(timers.size, 0);
  } finally {
    scope.stop();
    HubConnectionBuilder.prototype.build = original;
    globalThis.clearInterval = realClear;
    Reflect.deleteProperty(globalThis, 'window');
  }
});

import { useInspectionPhoto } from './src/quality/useInspectionPhoto';
test('inspection evidence belongs to the current form and check only', async () => {
  const form = ref<Record<string, any>>({ kind: '清场' });
  const modal = ref('inspect');
  const finish: Array<(value: string) => void> = [];
  const { loadingPhoto, photo } = useInspectionPhoto(form, modal,
    () => new Promise(resolve => finish.push(resolve)), error => assert.equal(error, undefined));
  const event = { target: { files: [{}] } } as unknown as Event;
  const pending = photo(event);
  form.value = { kind: '清场' };
  assert.equal(loadingPhoto.value, false);
  const next = photo(event);
  finish[0]('old');
  await pending;
  assert.equal(loadingPhoto.value, true);
  assert.equal(form.value.photo, undefined);
  finish[1]('new');
  await next;
  assert.equal(form.value.photo, 'new');
  form.value.kind = '巡检';
  assert.equal(form.value.photo, undefined);
});

import { mergeWorkspace, SnapshotReads } from './src/workspace/snapshot';

test('a late read cannot detach the newer request', () => {
  const reads = new SnapshotReads();
  const prior = reads.begin();
  const next = reads.begin();
  assert(prior.aborted);
  reads.finish(prior);
  assert(!next.aborted);
  reads.cancel();
  assert(next.aborted);
  const done = reads.begin();
  reads.finish(done);
  reads.cancel();
  assert(!done.aborted);
});

test('reject stale scalar patches, mismatched ranges and malformed offsets', () => {
  const old = { cursor: 'old', lots: [{ id: 'L' }, { id: 'M' }] };
  const fresh = { cursor: 'new', partial: true, baseCursor: 'old' };
  const updated = mergeWorkspace(old, { ...fresh, delta: { lots: [[1, 1], {id:'N'}] } })!;
  assert.deepEqual(updated.lots, [{id:'M'},{id:'N'}]);
  assert.equal(old.lots[0].id,'L');
  assert.equal(mergeWorkspace(updated, { ...fresh, minutes: 999 }), null);
  assert.equal(mergeWorkspace(updated, { ...fresh, delta: { lots: [[0, 1]] } }), null);
  for (const range of [[-1, 1], [0, 3], [0.5, 1], [0, 0]]) {
    assert.equal(mergeWorkspace(old, { ...fresh, delta: { lots: [range] } }), null);
  }
});
