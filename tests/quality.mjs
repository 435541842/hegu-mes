import { photo } from './inspection-photo.mjs'
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5281');
let cookie = '',
  checks = 0;
async function api(path, body, expected = 200) {
  const res = await fetch(base + '/api/v1/' + path, {
    method: body ? 'POST' : 'GET',
    headers: {
      Cookie: cookie,
      'Content-Type': 'application/json',
      'X-Mes': '1',
    },
    body: JSON.stringify(body),
  });
  const text = await res.text();
  if (expected === 'race') return res.status;
  assert.equal(res.status, expected, path + ' ' + text.slice(0, 300));
  if (res.headers.has('set-cookie'))
    cookie = res.headers.get('set-cookie').split(';')[0];
  checks++;
  return text ? JSON.parse(text) : {};
}
const login = (login) => api('login', { login });
const act = (name, p, status) =>
  api(
    'actions/' + name,
    { device: 'D01', terminal: 'test-a', id: randomUUID(), ...p },
    status,
  );
await login('admin');
const state = await api('state'),
  made = state.today;
const free = state.lines.filter(
  (l) =>
    !state.orders.some((o) => o.line === l.id && o.state === '生产中') &&
    !l.config.stations,
);
const line =
  free.at(-1)?.id ||
  state.lines.find(
    (l) => !state.orders.some((o) => o.line === l.id && o.state === '生产中'),
  )?.id;
assert.ok(line);

const ledger = async (lot) => (await api('lot-ledger?lot=' + lot)).balance;
const inspect = (batch, kind) =>
  act('inspect', {
    batch,
    kind,
    passed: true,
    photo,
    metal: true,
    seal: true,
    weightOk: true,
    grams: 100,
  });
const suffix = randomUUID().slice(0, 6),
  customer = '南岭商行' + suffix,
  material = 'G' + suffix,
  product = 'F' + suffix,
  lot = 'LOT-' + suffix;
const note = '销售验收',
  today = made,
  day = (n) =>
    new Date(Date.parse(today) + 86400000 * n).toISOString().slice(0, 10);
const read = (menu, section, q = suffix) =>
  api(menu + '?' + new URLSearchParams({ section, q }));
const order = async () => (await read('sales', 'orders')).rows[0];
await act('material', {
  code: material,
  name: '原麦',
  unit: '袋',
  kg: 10,
  kind: '主料',
  days: 60,
});
await act('product', {
  code: product,
  name: '原麦脆片',
  mode: '手动',
  bom: material,
  caseKg: 1,
  rates: '0.25',
});

const spec = (stage) => ({
  stage,
  item: stage === 'IQC' ? material : product,
  version: 0,
  samples: 2,
  accept: 0,
  enabled: true,
  retention: stage === 'FQC' ? 7 : 0,
  tests: [
    { name: '净含量', unit: 'g', low: 95, high: 105 },
    { name: '水分', unit: '%', low: 0, high: 5 },
  ],
  note,
});
const pass = [
    [98, 2],
    [100, 3],
  ],
  fail = [
    [106, 7],
    [100, 3],
  ];
const qread = async (section, q = '') =>
  (
    await api(
      (['versions', 'current'].includes(section)
        ? 'qstandards'
        : ['vendors', 'spc', 'loss'].includes(section)
          ? 'qanalysis'
          : 'qms') +
        '?' +
        new URLSearchParams({ section, q }),
    )
  ).rows;
for (const s of ['IQC', 'IPQC', 'FQC']) await act('qSpec', spec(s));
await act('qSpec', spec('IPQC'), 409);
await act('qSpec', { ...spec('IQC'), version: 1, accept: 2 }, 422);
await act('qSpec', { ...spec('IQC'), item: 'ABSENT' }, 422);
assert.equal((await qread('current')).length, 3);
const supplier = '测试供方' + suffix,
  zone = '原料库';
await act('receive', { material, zone, supplier, made, qty: 8, lot }, 422);
const { po } = await act('poCreate', {
  material,
  supplier,
  zone,
  qty: 10,
  due: day(2),
  price: 22,
  note,
});
await login('leader');
await act('poApprove', { po, revision: 1, note });
await login('admin');
await act('poReceive', { po, lot, made, qty: 6, revision: 2, note });
const iq = { stage: 'IQC', target: lot, revision: 1, readings: pass, note };
const check = { lot, verdict: '合格', report: 'IQ-26', note };
await act('incomingCheck', check, 422);
await act('qInspect', { ...iq, readings: [pass[0]] }, 422);
await act('qInspect', { ...iq, readings: [[null, 2], pass[0]] }, 422);
assert.deepEqual(
  (await Promise.all([1, 2].map(() => act('qInspect', iq, 'race')))).sort(),
  [200, 409],
);
await act('incomingCheck', check);
const second = (await act('poReceive', { po, made, qty: 4, revision: 3, note }))
  .lot;
const rejected = await act('qInspect', {
  ...iq,
  target: second,
  readings: fail,
});
assert.equal(rejected.defects, 1);
await act('incomingCheck', { ...check, lot: second }, 422);
async function handle(stage, target, issue, plan, rev = 2) {
  const base = { stage, target, issue, note };
  const draft = {
    ...base,
    revision: rev,
    plan,
    cause: '温控偏差',
    owner: '品控组',
    prevention: '增加校准频次',
    due: day(3),
  };
  await act('qPlan', draft);
  await act('qApprove', { ...base, revision: rev + 1, decision: '通过' }, 403);
  await login('leader');
  await act('qApprove', { ...base, revision: rev + 1, decision: '驳回' });
  await login('admin');
  await act('qPlan', { ...draft, revision: rev + 2 });
  await login('leader');
  await act('qApprove', { ...base, revision: rev + 3, decision: '通过' });
  await act('qExecute', { ...base, revision: rev + 4, cost: 15.4 });
  await login('admin');
  return { ...base, revision: rev + 5 };
}
const nc = await handle('IQC', second, rejected.issue, '退货');
await act('incomingCheck', { ...check, lot: second }, 422);
await act('incomingCheck', { ...check, lot: second, verdict: '不合格' });
await act('qVerify', nc);
assert.equal((await qread('vendors', supplier))[0].score, 50);
const { wo } = await act('order', { product, line, qty: 6 });
const { batch } = await act('start', { wo });
await act('qSpec', { ...spec('IPQC'), version: 1, enabled: false });
assert.equal((await qread('versions')).length, 4);
const ip = { stage: 'IPQC', target: batch, revision: 1, note, readings: pass };
const fq = { ...ip, stage: 'FQC' };
await act('qInspect', fq, 422);
await inspect(batch, '清场');
await act('issue', { batch, lot, qty: 1, target: 'D01', overrideReason: note });
await act('feed', { batch, lot, qty: 1 });
const report = await act('report', { batch, qty: 6, scrap: 0, loose: 0 });
if (!report.confirmed) await act('confirm', { batch, report: report.id });
await act('close', { batch }, 422);
for (const [n, g] of [97, 98, 100, 99, 98, 104].entries()) {
  const result = await act('qInspect', {
    ...ip,
    revision: n + 1,
    readings: [
      [g, 2],
      [g, 3],
    ],
  });
  assert.ok(result.passed);
}
const spc = await qread('spc', product);
assert.ok(spc.find((r) => r.test.name === '净含量').band.signal);
await act('close', { batch });
await act('qInspect', { ...ip, revision: 7 }, 422);
await act('stock', { batch });
for (const kind of ['首袋喷码', '巡检', '终检']) await inspect(batch, kind);
const job = await act('print', { batch, qty: 6 });
await act('printed', { batch, qty: 6, job: job.id });
await act('label', { batch, qty: 6 });
const release = { batch, qty: 1 };
await act('release', release, 422);
const failed = { ...fq, id: randomUUID(), readings: fail };
const result = await act('qInspect', failed);
assert.deepEqual(await act('qInspect', failed), result);
assert.equal((await qread('cases', result.issue))[0].status, '隔离');
await act('release', release, 422);
const rework = await handle('FQC', batch, result.issue, '返工');
await act('qVerify', rework, 409);
await act('qInspect', { ...fq, revision: rework.revision });
await act('release', release, 422);
await login('leader');
await act('qVerify', { ...rework, revision: 8 }, 403);
await login('admin');
await act('qVerify', { ...rework, revision: 8 });
await act('release', release);
assert.equal((await qread('samples'))[0].sample, 1);
await act('qDispose', { stage: 'FQC', target: batch, note }, 409);
assert.equal(
  (await qread('loss', product)).find((t) => t.stage === 'FQC').loss,
  15.4,
);
assert.equal((await qread('records', batch)).length, 8);
const nextOrder = await act('order', { product, line, qty: 6 });
const scrap = (await act('start', { wo: nextOrder.wo })).batch;
assert.deepEqual(
  (await qread('tasks', scrap)).map((t) => t.stage),
  ['FQC'],
);
await inspect(scrap, '清场');
await act('issue', {
  batch: scrap,
  lot,
  qty: 1,
  target: 'D01',
  overrideReason: note,
});
await act('feed', { batch: scrap, lot, qty: 1 });
const post = await act('report', { batch: scrap, qty: 6, scrap: 0, loose: 0 });
if (!post.confirmed) await act('confirm', { batch: scrap, report: post.id });
await act('close', { batch: scrap });
const unusable = await act('qInspect', {
  ...fq,
  target: scrap,
  readings: fail,
});
const disposed = await handle('FQC', scrap, unusable.issue, '报废');
await act('qVerify', disposed);
await act('stock', { batch: scrap }, 422);
await act('release', { batch: scrap, qty: 1 }, 422);
await act('qInspect', { ...fq, target: scrap, revision: 8 }, 409);
await act('qSpec', { ...spec('IPQC'), version: 2 });
const lineOrder = await act('order', { product, line, qty: 4 });
const live = (await act('start', { wo: lineOrder.wo })).batch;
await inspect(live, '清场');
await act('issue', {
  batch: live,
  lot,
  qty: 1,
  target: 'D01',
  overrideReason: note,
});
const { id: grant } = await act('reserve', { batch: live, lot, qty: 1 });
const badRun = await act('qInspect', { ...ip, target: live, readings: fail });
const off = {
  batch: live,
  lot,
  grant,
  occurred: new Date().toISOString(),
  qty: 1,
};
await act('sync', off, 422);
await act('report', { batch: live, qty: 1, scrap: 0, loose: 0 }, 422);
const recover = await handle('IPQC', live, badRun.issue, '返工');
await act('qInspect', { ...ip, target: live, revision: recover.revision });
await act('qVerify', { ...recover, revision: 8 });
await act('sync', off, 422);
await act('reconcile', { batch: live, grant, qty: 0, note });
await act('feed', { batch: live, lot, qty: 1 });
const ui = await act('poCreate', {
  material,
  supplier,
  zone,
  qty: 5,
  due: day(2),
  price: 22,
  note,
});
await login('leader');
await act('poApprove', { po: ui.po, revision: 1, note });
await login('admin');
await act('poReceive', {
  po: ui.po,
  lot: 'QMS-UI-26',
  made,
  qty: 5,
  revision: 2,
  note,
});
await login('viewer');
await act('qInspect', ip, 403);
await login('warehouse');
await api('qms?section=tasks', undefined, 403);
console.log('QMS passed', checks, 'HTTP checks plus concurrent recording');
