import { photo } from './inspection-photo.mjs'
import {subscribe} from './erp-facts.mjs';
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
const checkErp=await subscribe(api,['inventory','delivery','completion']);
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
const profile = {
  customer,
  contact: '陈经理',
  phone: '000-000000',
  address: '测试配送点',
  credit: 40,
  days: 10,
  enabled: true,
  revision: 0,
  note,
};
await act('customerSave', profile);
await act('customerSave', profile, 409);
const price = { customer, product, price: 20, valid: day(5), version: 0, note };
await act('salesPrice', price);
await act('salesPrice', price, 409);
const request = { customer, product, qty: 4, due: day(3), version: 1, note };
const { sale } = await act('sell', request);
await act('salesPrice', { ...price, version: 1, price: 22 });
await act('sell', request, 409);
assert.equal((await order()).price, 20);
await act('receive', {
  lot,
  material,
  made,
  qty: 2,
  zone: '原料库',
  supplier: '演示供方',
});
async function produce(sale) {
  const { wo } = await act('planOrder', {
    sale,
    product,
    qty: 4,
    line,
    day: today,
  });
  const { batch } = await act('start', { wo });
  await inspect(batch, '清场');
  await act('issue', { batch, lot, qty: 1, target: 'D01', overrideReason: note });
  await act('feed', { batch, lot, qty: 1 });
  const report = await act('report', { batch, qty: 6, scrap: 0, loose: 0 });
  if (!report.confirmed) await act('confirm', { batch, report: report.id });
  await act('close', { batch });
  await act('stock', { batch });
  for (const test of ['首袋喷码', '巡检', '终检']) await inspect(batch, test);
  const job = await act('print', { batch, qty: 6 });
  await act('printed', { batch, qty: 6, job: job.id });
  await act('label', { batch, qty: 6 });
  await act('release', { batch, qty: 1 });
  return batch;
}
const batch = await produce(sale);
const ship = { sale, batch, qty: 3, customer };
await act('ship', { ...ship, customer: '错误客户' }, 422);
await act('ship', { ...ship, qty: 5 }, 409);
const receipt = { ...ship, id: randomUUID() };
const { slip } = await act('ship', receipt);
assert.equal((await act('ship', receipt)).slip, slip);
assert.equal((await order()).remaining, 1);
assert.equal((await read('sales', 'customers')).rows[0].excess, 20);
assert.equal((await read('profit', 'orders')).profit, null);
assert.equal((await api('overview')).sales.find(r=>r.linked).profit,null);
const balance = async () => (await read('receivables', 'balances')).rows[0];
const charge = async (kind, amount) => ({
  kind,
  amount,
  reference: randomUUID(),
  booked: today,
  sale,
  revision: (await balance()).revision,
  note,
});
await act('collection', await charge('收款', 61), 422);
const paid = await charge('收款', 60);
assert.deepEqual(
  (
    await Promise.all(
      [paid, { ...paid, reference: randomUUID() }].map((x) =>
        act('collection', x, 'race'),
      ),
    )
  ).sort(),
  [200, 409],
);
const back = {
  batch,
  slip,
  kind: '退货',
  qty: 1,
  reference: 'RT-' + suffix,
  note,
};
await act('salesReturn', back);
await act('salesReturn', back, 409);
await act('salesReturn', { ...back, qty: 3, reference: randomUUID() }, 409);
assert.equal((await balance()).balance, -20);
await act('collection', await charge('退款', 20));
const { returnCode } = await act('salesReturn', {
  ...back,
  kind: '换货',
  reference: randomUUID(),
});
assert.equal((await order()).exchange_due, 1);
await act('ship', { ...ship, qty: 2, exchange: returnCode }, 409);
await act('ship', { ...ship, qty: 1, exchange: returnCode });
await act('ship', { ...ship, qty: 1, exchange: returnCode }, 409);
assert.equal((await order()).revenue, 40);
await act('ship', { batch, customer, qty: 1 });
const result = await order();
assert.deepEqual(
  [result.delivered, result.remaining, result.revenue, result.exchange_due],
  [3, 0, 60, 0],
);
assert.equal((await balance()).balance, 20);
assert.equal((await read('receivables', 'history')).rows.length, 2);
assert.equal((await read('delivery', 'returns')).rows.length, 2);
assert.equal((await read('delivery', 'shipments', sale)).rows.length, 3);
assert.equal((await read('delivery', 'orders')).rows[0].price, undefined);
await act('costInput', {
  target: lot,
  kind: '批号价',
  revision: 0,
  price: 30,
  note,
});
await act('costInput', {
  target: batch,
  kind: '加工费',
  revision: 0,
  price: 5,
  labor: 3,
  overhead: 3,
  note,
});
await act('costRun', { note });
const business=(await api('overview')).sales.filter(r=>r.linked);
assert.equal(business.reduce((n,r)=>n+r.revenue,0),60);
assert.equal(business.reduce((n,r)=>n+r.profit,0),30);
for (const group of ['orders', 'products', 'customers']) {
  const r = await read('profit', group);
  assert.deepEqual(
    [r.revenue, r.profit, r.outstanding, r.rows[0].cost, r.rows[0].margin],
    [60, 30, 20, 30, 50],
  );
}
const { id: recall } = await act('recallHold', { batch, note });
const held = (await api('trace/' + slip)).recalls.find((x) => x.id === recall);
assert.equal(held.deliveries.reduce((n, d) => n + d.recovered, 0), 2);
await act('salesReturn', { ...back, reference: randomUUID() }, 422);
await login('qc');
await act('recallClear', { batch, recall, revision: 1, note });
await login('warehouse');
await api('profit?section=orders', undefined, 403);
await api('sales?section=prices', undefined, 403);
await act('collection', paid, 403);
await login('admin');
const legacy = await act('sale', { customer, product, qty: 2, due: day(2) });
await act('sell', {
  ...request,
  qty: 2,
  version: 2,
  sale: legacy.sale,
  due: day(2),
});
assert.equal((await read('sales', 'orders', legacy.sale)).rows[0].price, 22);
const previous = '历史门店' + suffix;
const old = await act('sale', { customer: previous, product, qty: 4, due: day(3) });
const oldBatch = await produce(old.sale);
await act('ship', { batch: oldBatch, customer: previous, qty: 1 });
await act('customerSave', { ...profile, customer: previous });
await act('salesPrice', { ...price, customer: previous });
await act('sell', { ...request, sale: old.sale, customer: previous }, 409);
assert.equal((await read('sales', 'orders', old.sale)).rows[0].price, null);
assert.equal((await read('profit', 'orders', old.sale)).orders, 0);
console.log(
  'Sales and gross profit passed',
  checks,
  'HTTP checks, partial delivery, quarantine, exchange, collections, price versions, missing costs and margins',
  sale,
  batch,
);

await login('admin');
await checkErp();
