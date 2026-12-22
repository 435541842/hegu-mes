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
await api('planning?days=32', undefined, 422);
await login('worker');
await api('planning', undefined, 403);
await login('admin');
for (const [code, name, kind] of [
  ['R18', '燕麦', '主料'],
  ['S18', '脆燕麦', '半成品'],
  ['K18', '纸盒', '包材'],
])
  await act('material', {
    code,
    name,
    kind,
    unit: '袋',
    days: 2,
    ...(kind === '包材' ? {} : { kg: 1 }),
  });
await act('product', {
  code: 'P18',
  name: '燕麦脆礼盒',
  bom: 'S18,K18',
  mode: '手动',
});
await act('product', {
  code: 'B18',
  name: '烘焙燕麦脆',
  bom: 'R18',
  rates: '2',
  wipMaterial: 'S18',
  unitsPerCase: 4,
  mode: '手动',
});
const raw = (
  await act('receive', {
    material: 'R18',
    qty: 3,
    supplier: '测试',
    made: today,
  })
).lot;
const sale = { customer: '禾谷便利店', product: 'P18', qty: 10, due: day(2) };
await act('sale', { ...sale, due: day(-1) }, 422);
await act('sale', { ...sale, product: 'B18' }, 422);
await login('leader');
const key = randomUUID();
const { sale: ref } = await act('sale', { ...sale, id: key });
assert.equal((await act('sale', { ...sale, id: key })).sale, ref);
assert.equal(
  (await read()).jobs.find((x) => x.job.code === ref).status,
  '待补标准',
);
await act('standards', { product: 'P18', rates: '1,1' }, 403);
await login('admin');
await act('standards', { product: 'P18', rates: '1,1' });
await act('standards', { product: 'P18', rates: '2,2' }, 409);
const summary = async (code) =>
  (await read()).suggestions.find((x) => x.item.code === code);
assert.equal((await summary('S18')).cases, 3);
assert.equal((await summary('R18')).purchase, 3);
await act('freeze', { lot: raw, value: true, note: '检验' });
assert.equal((await summary('R18')).purchase, 6);
await act('freeze', { lot: raw, value: false, note: '复核' });
await login('leader');
const plan = { sale: ref, product: 'P18', line: 11, qty: 6, day: day(2) };
await act('planOrder', { ...plan, product: 'B18' }, 409);
assert.deepEqual(
  (
    await Promise.all([
      act('planOrder', plan, 'race'),
      act('planOrder', plan, 'race'),
    ])
  ).sort(),
  [200, 409],
);
const progress = (await read()).sales.find((x) => x.code === ref);
assert.equal(progress.remaining, 4);
assert.equal((await summary('K18')).purchase, 10);
const wo = progress.work[0].wo;
await act('cancelSale', { sale: ref, note: '已排' }, 409);
await act('planOrder', { ...plan, qty: 4, line: 12 });
await act('planOrder', { product: 'B18', line: 10, qty: 3, day: day(1) });
const move = {
  wo,
  previousDay: day(2),
  previousLine: 11,
  day: day(3),
  line: 12,
};
await act('movePlan', move);
await act('movePlan', move, 409);
await act('capacity', { line: 12, day: day(3), boxes: 5 });
await act('capacity', { line: 12, day: day(2), boxes: 0 });
await act('capacity', { line: 12, day: day(1), boxes: -1 }, 422);
const test = await act('sale', { ...sale, customer: '取消测试' });
await act('cancelSale', { sale: test.sale, note: '撤销' });
await act('planOrder', { ...plan, sale: test.sale }, 409);
// A stale reschedule cannot move a running job, whichever transaction wins.
const free = (await api('state')).lines.filter((l) => l.id >= 1);
const active = new Set(
  (await api('state')).orders
    .filter((o) => o.state === '生产中')
    .map((o) => o.line),
);
const choices = free.filter((l) => !active.has(l.id));
assert.ok(choices.length);
const line = choices[0].id;
const race = (
  await act('planOrder', { product: 'P001', qty: 2, day: today, line })
).wo;
const adjust = {
  wo: race,
  previousLine: line,
  previousDay: today,
  line,
  day: day(1),
};
const outcomes = await Promise.all([
  act('start', { wo: race }, 'race'),
  act('movePlan', adjust, 'race'),
]);
assert.equal(outcomes[0], 200);
assert.ok([200, 409].includes(outcomes[1]));
await act(
  'movePlan',
  { ...adjust, previousDay: outcomes[1] === 200 ? day(1) : today },
  409,
);
await login('viewer');
await act('sale', sale, 403);
const final = await read();
assert.equal(
  final.capacity.find((c) => c.line === 12 && c.day === day(3)).boxes,
  5,
);
assert.equal(final.sales.find((s) => s.code === ref).remaining, 0);
assert(!final.sales.find((s) => s.code === test.sale));
assert.equal(
  final.needs
    .filter((n) => n.material === 'S18')
    .reduce((a, n) => a + n.expected, 0),
  10,
);
assert.equal((await summary('R18')).purchase, 3);
assert.equal((await summary('S18')).cases, 0);
assert.equal((await summary('K18')).purchase, 10);
console.log(
  'Planning passed',
  checks,
  'HTTP checks + 4 concurrent writes: standards, shared stock, dated supply, cancellation, capacity and reschedule',
);
