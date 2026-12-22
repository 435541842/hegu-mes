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
const key = randomUUID().slice(0, 6);
const supplier = '南溪合作社' + key,
  second = '云田农场' + key,
  material = 'Z' + key,
  note = '协同验收';
const zone = '原料库',
  qty = 10;
await act('material', {
  code: material,
  name: '精选小米',
  kind: '主料',
  unit: '袋',
  kg: 1,
  days: 15,
});
const vendor = {
  supplier,
  contact: '林师傅',
  phone: '000-12345678',
  certificate: 'TEST-' + key,
  valid: day(50),
  revision: 0,
  enabled: true,
  note,
};
const query = (section, q = key) =>
  api('sourcing?section=' + section + '&q=' + encodeURIComponent(q)).then(
    (x) => x.rows,
  );
await act('vendorSave', vendor);
await act('vendorSave', vendor, 409);
await act('vendorSave', { ...vendor, supplier: second });
assert.equal((await query('vendors')).length, 2);
const { inquiry } = await act('inquire', {
  material,
  zone,
  qty,
  due: day(2),
  note,
});
const offerBody = {
  inquiry,
  supplier,
  price: 25.1234,
  delivery: day(1),
  valid: day(3),
  note,
};
await act('quote', { ...offerBody, valid: day(-1) }, 422);
const { offer } = await act('quote', offerBody);
await act('quote', offerBody, 409);
await act('quote', { ...offerBody, supplier: second, price: 28.5 });
const rfq = (await query('inquiries'))[0];
assert.equal(rfq.offers[0].code, offer);
assert.equal(rfq.offers[0].total, 251.23);
const create = {
  material,
  zone,
  qty,
  supplier,
  due: day(1),
  price: 25.1234,
  offer,
  note,
};
await act('poCreate', { ...create, price: 1 }, 409);
await act('vendorSave', { ...vendor, enabled: false, revision: 1 });
await act('poCreate', create, 422);
await act('vendorSave', { ...vendor, revision: 2 });
assert.deepEqual(
  (await Promise.all([1, 2].map(() => act('poCreate', create, 'race')))).sort(),
  [200, 409],
);
const { po } = (await query('inquiries'))[0];
await act('poCreate', create, 409);
await login('leader');
await act('poApprove', { po, revision: 1, note });
assert.equal((await query('prices'))[0].price, 25.1234);
await login('warehouse');
await api('sourcing?section=vendors', undefined, 403);
const { lot } = await act('poReceive', {
  po,
  qty,
  made: today,
  revision: 2,
  note,
});
const check = { lot, verdict: '合格', report: 'QC-' + key, note };
await act('incomingCheck', check, 403);
await login('qc');
await act('freeze', { lot, value: false, note }, 422);
const lots = () => api('incoming?section=全部&q=' + po).then((x) => x.rows);
assert.ok((await lots())[0].frozen);
const reject = { ...check, id: randomUUID(), verdict: '不合格' };
await act('incomingCheck', reject);
await act('incomingCheck', reject);
await act('incomingCheck', check, 409);
await act('freeze', { lot, value: false, note }, 422);
await login('admin');
const bill = () => query('bills', po).then((rows) => rows[0]);
assert.equal((await bill()).ready, false);
const back = async (lot, mode, qty, slip) => {
  const revision = (await api('catalog?kind=lots&page=0&q=' + lot)).items.find(
    (x) => x.code === lot,
  ).revision;
  return act('supplierReturn', { lot, mode, qty, revision, slip, note });
};
const returned = await back(lot, '换货', 10, 'TH-' + key);
assert.equal((await bill()).outstanding, 10);
const next = await act('replacement', {
  returnId: returned.id,
  qty,
  slip: 'RE-' + key,
  made: today,
});
assert.equal((await bill()).payable, 0);
await act('incomingCheck', { ...check, lot: next.lot });
const b = await bill();
assert.equal(b.payable, 251.23);
assert.equal(b.ready, true);
const match = {
  po,
  previous: b.previous,
  snapshot: b.snapshot,
  claimed: 250,
  reference: 'DZ-' + key,
  note,
};
assert.equal((await act('matchBill', match)).status, '有差异');
await act('matchBill', match, 409);
const current = await bill();
await act('matchBill', {
  ...match,
  previous: current.previous,
  claimed: 251.23,
});
assert.equal((await bill()).result, '已核对');
await back(next.lot, '退货', 2, 'TH2-' + key);
const changed = await bill();
assert.equal(changed.result, '需重核');
assert.equal(changed.payable, 200.99);
assert.equal(changed.history.length, 2);
await act('matchBill', { ...match, previous: changed.previous }, 409);
const perf = (await query('performance'))[0];
assert.deepEqual(
  [perf.passed, perf.failed, perf.timely, perf.returns],
  [1, 1, 1, 1],
);
console.log(
  'Sourcing passed',
  checks,
  'HTTP checks',
  po,
  'inquiry, inspection, exchange, statements, performance',
);
