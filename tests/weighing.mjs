import assert from 'node:assert/strict';
import { randomUUID, randomBytes, createHash } from 'node:crypto';
import { writeFileSync } from 'node:fs';
import { photo } from './inspection-photo.mjs';
const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5281');
let cookie = '',
  checks = 0;
async function api(path, body, expected = 200, token = '') {
  const res = await fetch(base + '/api/v1/' + path, {
    method: body ? 'POST' : 'GET',
    headers: {
      'Content-Type': 'application/json',
      'X-Mes': '1',
      ...(token ? { Authorization: 'Bearer ' + token } : { cookie }),
    },
    body: JSON.stringify(body),
  });
  const text = await res.text();
  checks++;
  if (expected === 'race') return res.status;
  assert.equal(res.status, expected, path + ' ' + text.slice(0, 230));
  if (res.headers.has('set-cookie'))
    cookie = res.headers.get('set-cookie').split(';')[0];
  return text ? JSON.parse(text) : {};
}
const device = 'D01',
  note = '称量精度演练',
  login = (login) => api('login', { login });
const act = (name, p, status) =>
  api('actions/' + name, { id: randomUUID(), device, ...p }, status);
const policy = {
  factory: 'MAIN',
  id: randomUUID(),
  material: 'RM01',
  revision: 0,
  tolerance: '1',
  note,
};
await login('viewer');
await api('metrology', undefined, 403);
await api('metrology', policy, 403);
await login('admin');
await api('metrology', { ...policy, factory: 'EAST' }, 422);
await api('metrology', { ...policy, tolerance: '100' }, 422);
await api('metrology', policy);
await api('metrology', policy);
await api('metrology', { ...policy, id: randomUUID() }, 409);
assert.equal((await api('metrology?q=RM01')).rows[0].revision, 1);
await act('weight', { code: 'RM01', weight: 2, note });
await act('product', {
  code: 'W77',
  name: '精准称量演练',
  mode: '手动',
  bom: 'RM01',
  rates: '0.25',
});
const { wo } = await act('order', { line: 12, product: 'W77', qty: 25 });
const { batch } = await act('start', { wo });
const { lot } = await act('receive', {
  material: 'RM01',
  made: (await api('state')).today,
  qty: 10,
  supplier: '计量验证',
});
const ref = { batch, lot, device };
await act('issue', { batch, lot, target: device, qty: 5 });
const preview = (reading, status) =>
  api('weighing/preview', { ...ref, reading }, status);
await login('viewer');
await preview(undefined, 403);
await login('admin');
const { basis } = await preview();
assert.equal(basis.perCase, 0.25);
const reading = {
  stamp: basis.stamp,
  unit: 'g',
  gross: '520',
  tare: '20',
  cases: 1,
};
const request = { ...ref, id: randomUUID(), weighing: reading, qty: 0.25 };
assert.equal(
  (await preview({ ...reading, gross: '530' })).result.passed,
  false,
);
await preview({ ...reading, unit: 'mL' }, 422);
await preview({ ...reading, tare: '520' }, 422);
await preview({ ...reading, gross: '520.001' }, 422);
await act('feed', request, 422);
await act('inspect', { batch, kind: '清场', passed: true, photo });
await act(
  'feed',
  { ...request, qty: 0.255, weighing: { ...reading, gross: '530' } },
  422,
);
await act('feed', { ...request, qty: 1 }, 409);
await act('reserve', request, 422);
await act('feed', { ...ref, qty: 0.25 }, 422);
const receipt = await act('feed', request);
assert.equal(receipt.remaining, 4.75);
assert.equal(receipt.weighing.net, 500);
assert.deepEqual(await act('feed', request), receipt);
assert.equal((await act('checkfeed', request)).recorded, true);
const balance = async () => (await api('lot-ledger?lot=' + lot)).balance;
assert.equal((await balance()).consumed, 0.25);
await act('undoFeed', { batch, original: request.id, note });
assert.equal((await balance()).consumed, 0);
assert.equal((await act('feed', request)).reversed, true);
assert.equal((await act('feed', { ...ref, qty: 1 })).remaining, 4);
const machine = 'SCALE77',
  token = randomBytes(32).toString('hex');
const point = { machine, protocol: '电子秤 TCP', point: 'scale.weight' };
await act('machineSave', {
  ...point,
  name: '演练电子秤',
  model: 'WT',
  line: 12,
  owner: '计量岗',
  unit: 'g',
  ideal: 1,
  inspectDays: 1,
  maintainDays: 30,
  instructions: '检查量程和零点',
  enabled: true,
  revision: 0,
  note,
});
await act('ioBind', {
  ...point,
  enabled: true,
  revision: 0,
  timeoutSeconds: 60,
  digest: createHash('sha256').update(token).digest('hex'),
  note,
});
const sample = (grams, seconds) => ({
  grams,
  id: randomUUID(),
  observed: new Date(Date.now() - seconds * 1000).toISOString(),
});
const send = (samples) =>
  api('telemetry/push', { ...point, samples }, 200, token);
await send([sample(520, 120), sample(520, 110)]);
assert.equal((await preview()).scales.length, 0);
await send([sample(510, 10), sample(520, 9)]);
assert.equal((await preview()).scales.length, 0);
const recent = sample(520, 5);
await send([recent]);
assert.equal((await preview()).scales[0].id, recent.id);
const live = { ...reading, machine, sample: recent.id };
await preview({ ...live, gross: '522' }, 409);
assert.equal((await preview(live)).result.quantity, 0.25);
const use = () => act('feed', { ...ref, weighing: live, qty: 0.25 }, 'race');
assert.deepEqual((await Promise.all([use(), use()])).sort(), [200, 409]);
assert.equal((await preview()).scales.length, 0);
assert.equal((await balance()).consumed, 1.25);
assert.deepEqual(
  (await preview()).history.map((r) => r.reversed),
  [false, true],
);
await api('metrology', {
  ...policy,
  id: randomUUID(),
  revision: 1,
  tolerance: '0.5',
});
await preview(reading, 409);
assert.deepEqual((await balance()).issues, []);
writeFileSync('.local/weighing-fixture.json', JSON.stringify(ref));
console.log(
  '可选称量、超差、精度、清场、重试、原量撤销、采样时效及并发去重通过',
  checks,
);
