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
const read = () => api('planning?days=7');
const { today } = await read();
const day = (n) =>
  new Date(Date.parse(today) + 86400000 * n).toISOString().slice(0, 10);
const note = '采购验收',
  supplier = '禾谷测试农场',
  material = 'RM20';
await act('material', {
  code: material,
  name: '试制大米',
  kind: '主料',
  unit: '袋',
  kg: 1,
  days: 15,
});
await act('product', {
  code: 'F20',
  name: '米饼',
  bom: material,
  rates: '1',
  mode: '手动',
});
await act('sale', {
  product: 'F20',
  customer: '试用商店',
  qty: 20,
  due: day(3),
});
const plan = async () =>
  (await read()).suggestions.find((x) => x.item.code === material);
const list = () => api('purchases?q=' + material);
const get = async (po) => (await list()).orders.find((x) => x.code === po);
const form = {
  material,
  zone: '原料库',
  qty: 10,
  supplier,
  price: 4.38,
  due: day(2),
  needDay: day(3),
  openQty: 0,
  note,
};
assert.equal((await plan()).purchase, 20);
await login('worker');
await api('purchases', undefined, 403);
await act('poCreate', form, 403);
await login('leader');
await act('poCreate', { ...form, zone: '包材库' }, 422);
await act('poCreate', { ...form, due: day(-1) }, 422);
await act('poCreate', { ...form, price: -1 }, 422);
const id = randomUUID(),
  { po } = await act('poCreate', { ...form, id });
assert.equal((await act('poCreate', { ...form, id })).po, po);
await act('poCreate', form, 409);
assert.equal((await plan()).pending, 10);
assert.equal((await plan()).purchase, 20);
const decision = { po, revision: 1, note };
await act('poApprove', decision, 403);
await login('warehouse');
await act('poApprove', decision, 403);
await act('poReceive', { ...decision, qty: 1, made: today }, 409);
await login('admin');
const purchaseInbox='messages?category=purchase&q='+po;
assert.equal((await api(purchaseInbox)).items[0].code,po);
await act('poApprove', decision);
await act('poReject', decision, 409);
assert.equal((await plan()).purchase, 10);
assert.equal((await plan()).available, 0);
const incoming = { po, revision: 2, note, made: today, qty: 4 };
await login('warehouse');
await act('poReceive', { ...incoming, made: day(1) }, 422);
await act('poReceive', { ...incoming, made: day(-16) }, 422);
await act('poReceive', { ...incoming, qty: 11 }, 422);
const receiving=(await api(purchaseInbox)).items[0];
assert.ok(receiving.title.includes('待收货'));
const seenDelivery={tokens:[receiving.token],seen:true};
await api('messages/read',seenDelivery);
const receipt = { ...incoming, id: randomUUID() };
const result = await act('poReceive', receipt);
assert.equal(result.status, '部分到货');
assert.equal((await api(purchaseInbox)).items[0].seen,false);
await api('messages/read',seenDelivery,409);
assert.equal((await act('poReceive', receipt)).lot, result.lot);
assert.deepEqual(
  (await api('lot-ledger?lot=' + result.lot)).balance.issues,
  [],
);
assert.equal((await get(po)).received, 4);
assert.equal((await plan()).available, 0);
await login('qc');
await act('incomingCheck', {
  lot: result.lot,
  verdict: '合格',
  report: 'QA-01',
  note,
});
await login('warehouse');
assert.equal((await plan()).purchase, 10);
assert.equal((await plan()).onOrder, 6);
assert.equal((await plan()).available, 4);
await act('poReceive', { ...incoming, revision: 3, lot: result.lot }, 409);
assert.equal((await get(po)).revision, 3);
assert.deepEqual(
  (
    await Promise.all(
      [1, 2].map(() =>
        act('poReceive', { ...incoming, revision: 3, qty: 6 }, 'race'),
      ),
    )
  ).sort(),
  [200, 409],
);
const done = await get(po);
await login('qc');
await act('incomingCheck', {
  lot: done.history[0].lot,
  verdict: '合格',
  report: 'QA-02',
  note,
});
await login('warehouse');
assert.equal(done.received, 10);
assert.equal(done.status, '已收齐');
assert.equal(done.history.length, 4);
assert.equal((await plan()).onOrder, 0);
const manual = { ...form, needDay: undefined, openQty: undefined, due: day(4) };
const create = async () => ({
  po: (await act('poCreate', manual)).po,
  note,
  revision: 1,
});
await act('poCancel', await create());
const rejected = await create(),
  late = await create();
await login('leader');
await act('poReject', rejected);
await act('poApprove', late);
assert.equal((await plan()).purchase, 10);
await act('poClose', { ...late, revision: 2 });
assert.equal((await get(late.po)).remaining, 0);
await act('poClose', { ...decision, revision: 4 }, 409);
console.log(
  'Purchasing passed',
  checks,
  'HTTP checks, two concurrent receipts, MRP, accounting and approval',
);
