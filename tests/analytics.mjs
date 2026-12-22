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

import { execFileSync } from 'node:child_process';
import { readFileSync } from 'node:fs';
const schema = readFileSync('.local/test-server.log', 'utf8').match(
  /^MES_TEST_SCHEMA=(test_[0-9a-f]{32})$/m,
)?.[1];
assert(schema);
const sql = (s) =>
  execFileSync(
    'psql',
    [
      '-XAtqw',
      '-h',
      '127.0.0.1',
      '-p',
      process.env.HEGU_TEST_PORT || '55437',
      '-U',
      'hegu',
      '-d',
      'postgres',
      '-v',
      'ON_ERROR_STOP=1',
      '-c',
      'set search_path=' + schema + ';' + s,
    ],
    { encoding: 'utf8' },
  ).trim();
const design = {
  name: '产线计划',
  query: { ...query, kind: 'orders' },
  rows: 'place',
  columns: 'status',
  metric: 'sum',
  chart: 'bar',
  frequency: 'day',
  hour: 0,
};
const preview = (override = {}, code = 200) =>
  api('analytics/preview', { ...design, ...override }, code);
const list = async () => {
  const result = await api('analytics');
  assert.ok(result.designs, JSON.stringify(result).slice(0, 500));
  return result;
};
await api('analytics', undefined, 401);
await login('admin');
for (const kind of ['orders', 'qc', 'purchase', 'stock']) {
  const { cells } = await preview({ query: { ...query, kind } });
  const rows = (await api('lookup', { ...query, kind })).items;
  assert.equal(
    cells.reduce((a, c) => a + c.n, 0),
    rows.length,
  );
  for (const c of cells) {
    const matching = rows.filter(
      (r) =>
        r.place === c.label && r.status === c.series && r.unit === c.measure,
    );
    assert.equal(matching.length, c.n);
    assert(Math.abs(matching.reduce((a, r) => a + r.qty, 0) - c.value) < 1e-5);
  }
}
for (const metric of ['avg', 'min', 'max', 'count'])
  assert((await preview({ metric, columns: '', rows: 'month' })).cells.length);
for (const bad of [
  { rows: 'qty' },
  { columns: 'place' },
  { metric: 'x' },
  { chart: 'bad' },
  { hour: 24 },
  { query },
  { query: { ...design.query, page: 1 } },
])
  await preview(bad, 422);
const created = await api('analytics', { revision: 0, design });
assert(created.due && created.revision === 1);
await api('analytics', { revision: 0, design }, 409);
const change = { id: created.id, revision: 1, design };
assert.deepEqual(
  (
    await Promise.all([1, 2].map(() => api('analytics', change, 'race')))
  ).sort(),
  [200, 409],
);
assert.equal((await list()).designs.length, 1);
assert.match(created.id, /^[a-f0-9-]{36}$/);
sql(
  "update report_designs set due=current_date::timestamptz where id='" +
    created.id +
    "'",
);
let history;
for (let i = 0; i < 40; i++) {
  history = (await list()).deliveries;
  if (history.length) break;
  await new Promise((resolve) => setTimeout(resolve, 500));
}
assert.equal(history.length, 1);
const id = history[0].id;
const snapshot = await api('analytics/open', { id });
assert.equal(snapshot.design.query.from, sql('select (current_date-1)::text'));
assert.equal(snapshot.design.query.to, snapshot.design.query.from);
const msg = (await api('messages?category=analytics')).items;
assert.equal(msg.length, 1);
assert.equal(msg[0].code, id);
await api('messages/read', { tokens: [msg[0].token], seen: true });
assert.equal((await list()).canExport, true);
await api('analytics/open?export=true', { id });
await login('worker');
assert.equal((await list()).canExport, false);
await api('analytics/preview?export=true', design, 403);
await preview();
assert.equal((await list()).designs.length, 0);
await api('analytics/open', { id }, 403);
await preview({ query: { ...query, kind: 'purchase' } }, 403);
await api('analytics', { ...change, revision: 2, delete: true }, 409);
await login('admin');
assert.equal((await api('messages?category=analytics')).items[0].seen, true);
sql("update report_deliveries set audience='revoked'");
await api('analytics/open', { id }, 403);
assert.equal((await api('messages?category=analytics')).items.length, 0);
const stopped = await api('analytics', {
  ...change,
  revision: 2,
  design: { ...design, frequency: '' },
});
assert.equal(stopped.due, null);
await api('analytics', { id: created.id, revision: 3, delete: true });
assert.equal(sql('select count(*) from report_deliveries'), '0');
console.log(
  'Analytics pivot, unit separation, access, concurrency, delivery and revocation passed',
  checks,
);
