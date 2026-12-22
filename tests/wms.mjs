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
const today = (await api('state')).today;
const read = (section, q = '') =>
  api('wms?' + new URLSearchParams({ section, q }));
const note = '仓储验收',
  lot = 'WMS-L01',
  material = 'M24';
const bin = {
  bin: 'A-01',
  warehouse: '一号仓',
  zone: '原料库',
  area: '常温区',
  rack: 'A排',
  route: 1,
  cycle: 7,
  slots: 1,
  enabled: true,
  revision: 0,
  note,
};
const receive = {
  lot,
  material,
  made: today,
  supplier: '演示供应商',
  qty: 10,
  zone: '原料库',
};
await act('material', {
  code: material,
  name: '高筋粉',
  kind: '主料',
  unit: '袋',
  days: 90,
  kg: 5,
});
await act('receive', receive);
await act('receive', {
  ...receive,
  lot: 'WMS-L02',
  made: new Date(Date.parse(today) - 86400000).toISOString().slice(0, 10),
});
await act('wmsBin', bin);
await act('wmsBin', bin, 409);
await act('wmsBin', {
  ...bin,
  warehouse: '二号仓',
  bin: 'B-01',
  route: 2,
  slots: 3,
});
await act('wmsBin', { ...bin, bin: 'C-01', zone: '冷库' });
await act('wmsBin', { ...bin, bin: 'F-01', zone: '成品库' });
assert.equal((await read('staging', lot)).rows[0].suggested, bin.bin);
const put = { lot, pallet: 'PL-001', destination: bin.bin, qty: 8, note };
await login('warehouse');
await act('wmsBin', { ...bin, bin: 'W-03' }, 403);
await act('wmsPut', { ...put, destination: 'C-01' }, 422);
const race = await Promise.all(
  [put, { ...put, lot: 'WMS-L02', pallet: 'PL-002' }].map((x) =>
    act('wmsPut', x, 'race'),
  ),
);
assert.deepEqual([...race].sort(), [200, 409]);
const winner =
  race[0] === 200 ? put : { ...put, lot: 'WMS-L02', pallet: 'PL-002' };
const move = {
  ...winner,
  origin: bin.bin,
  destination: 'B-01',
  revision: 1,
  id: randomUUID(),
};
await act('wmsMove', { ...move, origin: 'B-01', id: randomUUID() }, 409);
const receipt = await act('wmsMove', move);
assert.deepEqual(await act('wmsMove', move), receipt);
await act('wmsMove', { ...move, id: randomUUID() }, 409);
const second = {
  ...put,
  destination: 'B-01',
  lot: winner.lot === lot ? 'WMS-L02' : lot,
  pallet: winner.pallet === put.pallet ? 'PL-002' : put.pallet,
};
await act('wmsPut', second);
await act('wmsPut', { ...put, pallet: 'PL-003', qty: 3 }, 409);
await act('wmsPut', { ...put, qty: 1 }, 409);
assert.equal((await read('picking', material)).rows[0].lot, 'WMS-L02');
assert.equal((await read('cycle', material)).rows.length, 2);
assert.equal((await read('capacity', '二号仓')).rows[0].used, 2);
await act('move', { lot, revision: 1, zone: '冷库', note }, 409);
const row = async () => (await read('pallets', 'PL-001')).rows[0];
const pallet = async (qty) => ({
  lot,
  pallet: put.pallet,
  origin: 'B-01',
  qty,
  revision: (await row()).revision,
  note,
});
await act('wmsPick', await pallet(9), 422);
await act('wmsPick', await pallet(1.5));
assert.equal((await row()).qty, 6.5);
const count = await act('wmsCount', await pallet(6));
assert.equal(count.difference, -0.5);
await act('wmsPick', await pallet(1), 422);
const review = { lot, count: count.id, decision: '通过', note };
await act('review', review, 403);
await login('admin');
await act(
  'wmsBin',
  { ...bin, bin: 'B-01', warehouse: '二号仓', revision: 1, slots: 1 },
  409,
);
await act('review', review);
assert.equal((await row()).qty, 6);
const ledger = await api('lot-ledger?lot=' + lot);
assert.equal(ledger.balance.warehouse, 9.5);
assert.equal(ledger.balance.difference, 0);
assert.equal((await read('staging', lot)).rows[0].staging, 3.5);
const own = await act('wmsCount', await pallet(8));
await act('review', { ...review, count: own.id }, 403);
await act('freeze', { lot: 'WMS-L02', value: true, note });
const other = (await read('pallets', 'PL-002')).rows[0];
await act(
  'wmsPick',
  {
    lot: other.lot,
    pallet: other.code,
    origin: other.bin,
    revision: other.revision,
    qty: 1,
    note,
  },
  422,
);
assert.equal((await read('picking', other.lot)).rows.length, 0);
await act('freeze', { lot: other.lot, value: false, note });
assert.ok((await read('history', 'PL-001')).rows.length >= 5);
assert.equal((await read('turnover', material)).rows[0].qty, 19.5);
const finished = (await read('staging', '成品库')).rows.find(
  (x) => !x.blocked && x.staging > 0,
);
assert.ok(finished);
const fp = {
  batch: finished.source,
  destination: 'F-01',
  pallet: 'FG-001',
  qty: finished.staging,
  note,
};
await act('wmsPut', { ...fp, qty: 0.5 }, 422);
await act('wmsPut', fp);
await act('ship', { batch: fp.batch, qty: 1, customer: '仓储验收门店' }, 409);
await act('wmsPick', {
  batch: fp.batch,
  qty: 1,
  pallet: fp.pallet,
  origin: 'F-01',
  revision: 1,
  note,
});
assert.equal((await read('staging', fp.batch)).rows[0].staging, 1);
await login('viewer');
await act('wmsPut',put,403);
await act('wmsMove',move,403);
await act('wmsCount',await pallet(4),403);
await login('worker');
await api('wms?section=bins', undefined, 403);
console.log(
  'WMS passed',
  checks,
  'HTTP checks + concurrent capacity, replay, cycle variance, bin transfer, FEFO, finished stock',
);
