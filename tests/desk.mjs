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
const query = {
  kind: '',
  q: '',
  status: '',
  line: null,
  zone: '',
  from: null,
  to: null,
  min: null,
  max: null,
  sort: 'day',
  desc: true,
  page: 0,
};
const search = (options = {}, status = 200) =>
  api('lookup', { ...query, ...options }, status);
const get = () => api('desk');
await api('desk', undefined, 401);
await login('admin');
const original = await get();
assert.equal(original.revision, 0);
assert.equal(original.kinds.length, 4);
assert.equal(original.posts.length, 7);
const all = (await search()).items;
assert.ok(all.length && all.length <= 25);
for (const kind of original.kinds)
  assert.ok((await search({ kind })).items.every((r) => r.kind === kind));
const prod = (await search({ kind: 'orders', status: '生产中' })).items[0];
const { code, qty, day, status } = prod;
const result = await search({
  q: code,
  kind: 'orders',
  min: qty,
  max: qty,
  from: day,
  to: day,
  status,
});
assert.deepEqual(result.items, [prod]);
assert.equal(
  (await search({ q: code })).items.some((r) => r.kind === 'qc'),
  true,
);
assert.equal(
  (await search({ q: code, kind: 'orders', min: qty + 1 })).items.length,
  0,
);
const asc = (
  await search({ kind: 'stock', sort: 'qty', desc: false })
).items.map((r) => r.qty);
assert.deepEqual(
  asc,
  [...asc].sort((a, b) => a - b),
);
for (const opts of [
  { sort: 'price' },
  { kind: 'finance' },
  { line: 1 },
  { kind: 'orders', zone: '原料库' },
  { page: -1 },
  { min: 2, max: 1 },
  { q: 'x'.repeat(97) },
])
  await search(opts, 422);
const layout = { widgets: ['progress', 'metrics'], links: ['orders', 'stock'] };
const view = {
  name: '生产清单',
  columns: ['code', 'qty'],
  query: { ...query, kind: 'orders' },
};
const save = { revision: 0, target: 'self', layout, views: [view] };
for (const views of [
  [view, view],
  [{ ...view, columns: ['qty'] }],
  [{ ...view, columns: ['code', 'price'] }],
  [null],
])
  await api('desk', { ...save, views }, 422);
await api(
  'desk',
  { ...save, layout: { ...layout, links: ['arbitrary'] } },
  403,
);
const race = await Promise.all([1, 2].map(() => api('desk', save, 'race')));
assert.deepEqual(race.sort(), [200, 409]);
assert.equal((await get()).views[0].name, view.name);
await api('desk', { ...save, revision: 1, layout: null, views: [] });
const template = { target: 'role:worker', revision: 0, layout, views: [] };
await api('desk', template);
await login('worker');
let cur = await get();
assert.deepEqual(cur.layout, layout);
assert(
  !cur.personal && cur.inherited && !cur.views.length && !cur.posts.length,
);
await api('desk', template, 403);
await search({ kind: 'purchase' }, 403);
await api('desk', { ...save, layout: { ...layout, links: ['erp'] } }, 403);
await api('desk', { ...save, layout: { widgets: ['charts'], links: [] } });
await login('admin');
await api('desk', { ...template, revision: 1, layout: null });
await login('worker');
assert.deepEqual((await get()).layout.widgets, ['charts']);
cur = await api('desk', { ...save, revision: 1, layout: null, views: [] });
assert(!cur.personal && !cur.inherited);
console.log(
  'Desk settings, role inheritance, search, column limits and revision conflicts passed',
  checks,
);
