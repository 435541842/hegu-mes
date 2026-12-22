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
const note = '财务核算测试',
  suffix = randomUUID().slice(0, 6),
  material = 'M' + suffix,
  product = 'P' + suffix,
  supplier = '金禾原料' + suffix;
const today = made,
  day = (n) =>
    new Date(Date.parse(today) + 86400000 * n).toISOString().slice(0, 10);
const query = async (section, q = suffix, run = '') =>
  (
    await api(
      (['payables', 'aging', 'journal'].includes(section)
        ? 'finance'
        : 'costing') +
        '?' +
        new URLSearchParams({ section, q, run }),
    )
  ).rows;
await act('material', {
  code: material,
  name: '试制原料',
  kind: '主料',
  kg: 3,
  unit: '袋',
  days: 30,
});
await act('product', {
  code: product,
  name: '核算成品',
  bom: material,
  mode: '手动',
  rates: '0.5',
  caseKg: 1,
});
const { po } = await act('poCreate', {
  supplier,
  material,
  qty: 10,
  price: 10,
  zone: '原料库',
  due: today,
  note,
});
await login('leader');
await api('finance?section=payables', undefined, 403);
await act('costRun', { note }, 403);
await act('poApprove', { po, revision: 1, note });
await login('admin');
const { lot } = await act('poReceive', {
  po,
  qty: 10,
  revision: 2,
  made,
  note,
});
await act('incomingCheck', {
  lot,
  verdict: '合格',
  report: 'QC-' + suffix,
  note,
});
const bill = async (claimed) => {
  const b = (await api('sourcing?section=bills&q=' + po)).rows[0];
  await act('matchBill', {
    po,
    snapshot: b.snapshot,
    previous: b.previous,
    claimed,
    reference: 'AP' + suffix,
    note,
  });
};
const ap = async () => {
  const { statement, revision } = (await query('payables', po))[0];
  return { statement, revision, po, note };
};
await bill(98);
await act('postPayable', { ...(await ap()), due: today }, 409);
await bill(100);
const post = { ...(await ap()), due: day(-35), id: randomUUID() };
await act('postPayable', post);
await act('postPayable', post);
assert.equal((await query('aging'))[0].age60, 100);
const entry = async (kind, amount, reference = randomUUID()) => ({
  ...(await ap()),
  kind,
  amount,
  reference,
  booked: today,
});
await act('payment', await entry('付款', 100.01), 422);
await act('payment', await entry('付款', 1.001), 422);
const pay = await entry('付款', 90);
assert.deepEqual(
  (
    await Promise.all(
      [pay, { ...pay, reference: randomUUID() }].map((x) =>
        act('payment', x, 'race'),
      ),
    )
  ).sort(),
  [200, 409],
);
const invoice = await entry('发票', 75);
await act('invoice', invoice);
await act('invoice', { ...invoice, amount: 2, ...(await ap()) }, 409);
await act('invoice', await entry('付款', 2), 422);
const item = (await api('catalog?kind=lots&page=0&q=' + lot)).items.find(
  (i) => i.code === lot,
);
await act('supplierReturn', {
  lot,
  mode: '退货',
  qty: 2,
  revision: item.revision,
  slip: 'T-' + suffix,
  note,
});
assert.equal((await query('payables', po))[0].current_bill, false);
await act('payment', await entry('付款', 1), 409);
await bill(80);
await act('postPayable', { ...(await ap()), due: day(-1) });
assert.equal((await query('aging'))[0].refund, 10);
await act('payment', await entry('退款', 10));
await act('invoice', await entry('红字', 5));
const final = (await query('payables', po))[0];
assert.deepEqual([final.paid, final.balance, final.unbilled], [80, 0, 10]);
assert.equal((await query('journal', po)).length, 6);
const { wo } = await act('order', { line, product, qty: 2 });
const { batch } = await act('start', { wo });
await inspect(batch, '清场');
await act('issue', { batch, lot, qty: 1, target: 'D01', overrideReason: note });
await act('feed', { batch, lot, qty: 1 });
const other = 'LOT-' + suffix;
await act('receive', {
  material,
  supplier,
  lot: other,
  made,
  qty: 7,
  zone: '原料库',
});
await act('issue', {
  batch,
  lot: other,
  qty: 1,
  target: 'D01',
  overrideReason: note,
});
await act('feed', { batch, lot: other, qty: 1 });
const reported = await act('report', { batch, qty: 2, scrap: 0.2, loose: 0.1 });
if (!reported.confirmed) await act('confirm', { batch, report: reported.id });
await act('close', { batch });
const first = await act('costRun', { note });
assert.equal((await query('batches', batch))[0].actual, null);
const set = (kind, target, price, extra = {}, status) =>
  act(
    'costInput',
    { kind, target, revision: 0, price, note, ...extra },
    status,
  );
await set('标准价', material, 9);
await set('标准价', material, 9, {}, 409);
await set('批号价', lot, 1, {}, 422);
await set('批号价', other, 20);
await set('加工费', batch, 4, { labor: 4, overhead: 6 });
const run = { note, id: randomUUID() };
const result = await act('costRun', run);
assert.equal((await act('costRun', run)).run, result.run);
const costs = (await query('batches', batch))[0];
assert.deepEqual(
  [
    costs.actual,
    costs.standard,
    costs.variance,
    costs.perunit,
    costs.detail.materials,
    costs.detail.loss,
  ],
  [35, 17, 18, 17.5, 25, 3.9],
);
assert.equal((await query('orders', wo))[0].actual, 35);
assert.equal((await query('stocks', material))[0].price, 15);
assert.equal((await query('batches', batch, first.run))[0].actual, null);
assert.equal((await query('expenses', batch))[0].labor, 4);
assert.equal((await query('lots', other))[0].price, 20);
assert.equal((await query('standards', material))[0].price, 9);
console.log(
  'Finance and moving costs passed',
  checks,
  'HTTP checks, AP race, credit, refund, price snapshot, material/processing cost, loss and variance',
  po,
  wo,
  batch,
);
