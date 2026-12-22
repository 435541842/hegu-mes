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

const { today, policy } = await api('state');
const warehouse = '中央仓',
  material = 'S32',
  note = '仓储自动化联调';
const gateway = async (body, status = 200, key = process.env.WH_TEST_KEY) => {
  const res = await fetch(base + '/api/v1/wms/gateway', {
    method: 'POST',
    headers: {
      'X-Mes': '1',
      'Content-Type': 'application/json',
      Authorization: 'Bearer ' + key,
    },
    body: JSON.stringify({ warehouse, ...body }),
  });
  const data = await res.json();
  assert.equal(res.status, status, JSON.stringify(data).slice(0, 300));
  checks++;
  return data.data ?? data;
};
const read = (section, q = '') =>
  api('wms?' + new URLSearchParams({ section, q }));
const bin = {
  warehouse,
  zone: '原料库',
  area: '常温区',
  rack: 'A排',
  slots: 1,
  route: 1,
  cycle: 7,
  enabled: true,
  revision: 0,
  note,
};
for (let n = 1; n <= 12; n++)
  await act('wmsBin', {
    ...bin,
    bin: 'A-' + String(n).padStart(2, '0'),
    rack: n <= 6 ? 'A排' : 'B排',
    route: n,
    slots: n == 2 ? 3 : 1,
  });
await act('wmsBin', { ...bin, bin: 'B-01', warehouse: '周转仓' });
await act('material', {
  code: material,
  name: '燕麦粉',
  unit: '袋',
  kind: '主料',
  days: 90,
  kg: 5,
});
const rule = {
  bin: 'A-01',
  material,
  minimum: 3,
  target: 10,
  enabled: true,
  revision: 0,
  note,
};
await act('wmsRule', { ...rule, minimum: 11 }, 422);
await act('wmsRule', rule);
await act('wmsRule', rule, 409);
await act(
  'wmsBin',
  { ...bin, bin: rule.bin, revision: 1, enabled: false },
  409,
);
for (let n = 1; n <= 4; n++) {
  const lot = 'LOT-32-' + n;
  await act('receive', {
    lot,
    material,
    qty: 12,
    zone: bin.zone,
    supplier: '演示供应商',
    made: new Date(Date.parse(today) - n * 86400000).toISOString().slice(0, 10),
  });
  await act('wmsPut', {
    lot,
    pallet: 'PT-0' + n,
    qty: 8,
    destination: n === 4 ? 'B-01' : 'A-0' + (n + 1),
    note,
  });
}
await act('freeze', { lot: 'LOT-32-3', value: true, note });
const supply = async () => (await read('supply')).rows[0];
assert.equal((await supply()).suggestion.code, 'PT-02');
await act('policy', { ...policy, method: 'FIFO' });
assert.equal((await supply()).suggestion.code, 'PT-01');
await act('policy', { ...policy, revision: 2 });
assert.equal((await supply()).suggestion.code, 'PT-02');
const move = {
  lot: 'LOT-32-2',
  pallet: 'PT-02',
  origin: 'A-03',
  revision: 1,
  qty: 8,
  destination: 'A-01',
  note,
};
const other = { ...move, lot: 'LOT-32-1', pallet: 'PT-01', origin: 'A-02' };
await login('warehouse');
await act(
  'wmsTask',
  {
    pallet: 'PT-04',
    lot: 'LOT-32-4',
    origin: 'B-01',
    qty: 8,
    channel: 'RFID',
    revision: 1,
    note,
  },
  422,
);
await act('wmsRule', { ...rule, revision: 1 }, 403);
await act('wmsTask', { ...move, channel: 'AGV', destination: 'B-01' }, 409);
const job = await act('wmsTask', { ...move, channel: 'AGV' });
const task = job.task;
await act('wmsTask', { ...other, channel: 'AGV' }, 409);
await act('wmsTask', { ...move, channel: 'AGV', destination: 'A-05' }, 409);
await act('wmsMove', move, 409);
await act('wmsMove', { ...move, task }, 409);
await act(
  'wmsPut',
  { lot: other.lot, pallet: 'PT-99', qty: 1, destination: rule.bin, note },
  409,
);
assert.equal((await supply()).held, 1);
assert.equal((await read('map', rule.bin)).rows[0].available, 0);
assert.equal((await read('picking', move.pallet)).rows.length, 0);
assert.equal((await read('contents', move.origin)).rows[0].pending, task);
const req = { channel: 'AGV', claim: randomUUID() };
await gateway(req, 403, '0'.repeat(64));
await gateway({ ...req, warehouse: '周转仓' }, 403);
const claims = [req, { ...req, claim: randomUUID() }];
const results = await Promise.all(claims.map((c) => gateway(c)));
assert.equal(results.filter((x) => x.job).length, 1);
const winner = claims[results.findIndex((x) => x.job)];
const instruction = (await gateway(winner)).job;
assert.equal(instruction.task, task);
assert.equal(instruction.executable, true);
const ok = { ...winner, task, success: true, observed: move.pallet };
await gateway({ ...ok, observed: 'PT-01' }, 422);
await gateway(ok);
await gateway(ok);
await gateway({ ...ok, success: false, detail: '冲突' }, 409);
assert.equal((await gateway(winner)).job.executable, false);
assert.equal((await read('contents', move.origin)).rows[0].code, move.pallet);
await act('wmsMove', { ...move, task, destination: 'A-07' }, 409);
await login('admin');
await act('freeze', { lot: move.lot, value: true, note });
await act('wmsMove', { ...move, task }, 422);
await act('freeze', { lot: move.lot, value: false, note });
const confirm = { ...move, task, id: randomUUID() };
assert.deepEqual(await act('wmsMove', confirm), await act('wmsMove', confirm));
assert.equal((await supply()).balance, 8);
const light = {
  ...move,
  origin: rule.bin,
  destination: undefined,
  revision: 2,
  channel: '电子标签',
  qty: 6,
};
const lightTask = (await act('wmsTask', light)).task;
const claim = { channel: light.channel, claim: randomUUID() };
assert.equal((await gateway(claim)).job.task, lightTask);
await gateway({
  ...claim,
  task: lightTask,
  observed: light.pallet,
  success: true,
});
await act('wmsPick', { ...light, task: lightTask, qty: 5 }, 409);
await act('wmsPick', { ...light, task: lightTask });
assert.equal((await supply()).balance, 2);
assert.equal((await supply()).low, true);
const rfid = { ...other, destination: undefined, channel: 'RFID' };
const check = async (success) => {
  const task = (await act('wmsTask', rfid)).task;
  const claim = { claim: randomUUID(), channel: 'RFID' };
  await gateway(claim);
  await gateway({
    ...claim,
    task,
    success,
    observed: success ? rfid.pallet : '错误托盘',
    detail: success ? '' : '核验不符',
  });
  return task;
};
await check(true);
const failed = await check(false);
await act('wmsCancel', { task: failed, note, verified: false }, 422);
await login('warehouse');
await act('wmsCancel', { task: failed, note, verified: true }, 403);
await login('admin');
await act('wmsCancel', { task: failed, note, verified: true });
assert.equal((await read('tasks', failed)).rows[0].status, '已撤销');
assert.equal((await api('lot-ledger?lot=' + move.lot)).balance.difference, 0);
await act('wmsRule', { ...rule, bin: 'A-05', target: 8 });
await act('wmsRule', { ...rule, bin: 'A-06', target: 7 });
const suggestions = (await read('supply')).rows.filter((x) => x.suggestion);
assert.equal(suggestions.length, 1);
assert.equal(suggestions[0].code, 'A-05');
assert.equal((await read('supply', 'A-06')).rows[0].suggestion, null);
for (let n = 13; n <= 45; n++)
  await act('wmsBin', { ...bin, bin: 'A-' + n, rack: 'C排', route: n });
const first = await read('map');
const last = await api('wms?section=map&page=1');
assert.equal(first.rows.length, 40);
assert.equal(first.more, true);
assert.equal(last.rows.length, 6);
assert.equal(last.more, false);
assert.equal(
  new Set([...first.rows, ...last.rows].map((x) => x.code)).size,
  46,
);
await login('viewer');
await act('wmsTask', rfid, 403);
await login('worker');
await api('wms?section=tasks', undefined, 403);
console.log(
  'Smart storage passed',
  checks,
  'HTTP checks, FEFO/FIFO, reservations, parallel claims, RFID, AGV, light picking, freeze, replay and ledger',
);
