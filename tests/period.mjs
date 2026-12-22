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
const checkErp=await subscribe(api,['finance']);

const note = '月结验收',
  month = '2024-03';
const read = (m = month) => api('cost-period?month=' + m);
const pool = {
  month,
  basis: '产量',
  revision: 0,
  labor: 10.01,
  depreciation: 5,
  water: 2,
  power: 3.01,
  note,
};
const run = async () => (await act('costRun', { note })).run;
const set = (kind, target, price, extra = {}, status) =>
  act(
    'costInput',
    { kind, target, price, revision: 0, note, ...extra },
    status,
  );
const close = (run, revision = 0, m = month) => ({
  run,
  revision,
  month: m,
  note,
});
await api('cost-period?month=2024-13', undefined, 422);
await act('costPool', { ...pool, water: 1.012 }, 422);
await act('costPool', { ...pool, water: undefined }, 422);
await act('costPool', pool);
await act('costPool', pool, 409);
await act('costClose', close(await run()), 422);
assert.equal((await read()).summary.missing, 2);
for (const [code, price] of [
  ['F33', 2],
  ['PK33', 1],
]) {
  await set('批号价', code, price);
  await set('标准价', code, price);
}
await set('加工费', 'CP-33-1', 1, { labor: 4, overhead: 1 });
await set('加工费', 'CP-33-2', 1, { labor: 6, overhead: 3 });
await set('加工费', 'CP-33-3', 1, { labor: 1, overhead: 1 });
let r = await run();
let data = await read();
assert.equal(data.rows.length, 2);
assert.deepEqual(
  data.rows.map((x) => x.allocation.labor),
  [3.34, 6.67],
);
assert.equal(data.summary.actual, 125.02);
assert.equal(data.summary.standard, 120);
assert.equal(
  (await api('costing?section=orders&q=MO-33')).rows[0].actual,
  125.02,
);
const item = (
  await api('costing?section=batches&q=CP-33-1')
).rows[0].detail.inputs.find((x) => x.material === 'PK33');
assert.deepEqual(
  [item.variance, item.packaging_loss_pct, item.usage_delta],
  [1, 9.09, 1],
);
await act('costPool', { ...pool, basis: '生产时长', revision: 1 });
await act('costClose', close(r), 409);
r = await run();
assert.deepEqual(
  (await read()).rows.map((x) => x.allocation.labor),
  [6.67, 3.34],
);
await act('costClose', close(r, 0, (await read()).today), 422);
const req = { ...close(r), id: randomUUID() };
const resp = await act('costClose', req);
assert.deepEqual(await act('costClose', req), resp);
await act('costClose', close(r), 409);
await act('costPool', { ...pool, revision: 2 }, 409);
await set('加工费', 'CP-33-1', 3, { revision: 1, labor: 1, overhead: 5 }, 409);
await set('批号价', 'F33', 3, { revision: 1 });
await run();
assert.equal(
  (await api('costing?section=orders&q=MO-33')).rows[0].actual,
  125.02,
);
for (const section of ['products', 'orders']) {
  const profit = (await api('profit?section=' + section + '&q=SO-33')).rows[0];
  assert.deepEqual(
    [profit.revenue, profit.cost, profit.profit],
    [300, 125.02, 174.98],
  );
}
const journal = (await read()).journal;
assert.equal(journal.amount, 125.02);
const cents = (a, k) => a.reduce((s, x) => s + Math.round(x[k] * 100), 0);
assert.equal(cents(journal.lines, 'debit'), 12502);
assert.equal(cents(journal.lines, 'credit'), 12502);
const april = await read('2024-04');
assert.equal(april.summary.actual, 6);
const next = await act('costClose', close(april.run, 0, '2024-04'));
await act('costReopen', close(resp.run, 1), 409);
await act('costReopen', close(next.run, 1, '2024-04'));
await act('costReopen', close(resp.run, 1));
await act('costReopen', close(resp.run, 1), 409);
data = await read();
assert.equal(data.locked, false);
assert.equal(data.journal.reversal_of, resp.voucher);
assert.deepEqual(
  data.journal.lines,
  journal.lines.map(({ account, debit, credit }) => ({
    account,
    debit: credit,
    credit: debit,
  })),
);
const latest = await run();
assert.equal((await read()).summary.actual, 155.02);
const race = await Promise.all(
  [1, 2].map(() => act('costClose', close(latest, 2), 'race')),
);
assert.deepEqual(race.sort(), [200, 409]);
const active = await read();
assert.equal(active.history.length, 3);
await act('costReopen', close(active.run, 3));
await login('viewer');
await read();
await act('costPool', pool, 403);
await act('costClose', close(latest, 4), 403);
await act('costReopen', close(latest, 4), 403);
await login('warehouse');
await api('cost-period?month=' + month, undefined, 403);
await api('erp/cost-vouchers', undefined, 403);
const exportPage = async (
  after = 0,
  limit = 2,
  key = process.env.ERP_TEST_KEY,
  status = 200,
) => {
  const res = await fetch(
    base + '/api/v1/erp/cost-vouchers?after=' + after + '&limit=' + limit,
    { headers: { Authorization: 'Bearer ' + key, 'X-Mes': '1' } },
  );
  const data = await res.json();
  assert.equal(res.status, status, JSON.stringify(data).slice(0, 200));
  checks++;
  return data.data ?? data;
};
await exportPage(0, 1, '0'.repeat(64), 403);
await exportPage(0, 101, undefined, 422);
const first = await exportPage();
assert.deepEqual(first, await exportPage());
assert.equal(first.items[0].voucher, resp.voucher);
assert.equal(first.more, true);
const rest = await exportPage(first.next, 100);
assert.equal(rest.items.length, 4);
assert.equal(rest.more, false);
assert.equal(
  new Set([...first.items, ...rest.items].map((x) => x.voucher)).size,
  6,
);
assert.equal((await exportPage(rest.next)).items.length, 0);
await login('admin');
await set('加工费', 'WIP33', 1, { labor: 1, overhead: 1 });
await set('加工费', 'FIN33', 1, { labor: 1, overhead: 1 });
await set('标准价', 'WP33', 5);
await act('costPool', {
  ...pool,
  month: '2024-05',
  labor: 10,
  water: 0,
  power: 0,
  depreciation: 0,
});
const upstream = await run();
assert.equal((await read('2024-05')).summary.intermediate, 18);
assert.equal((await read('2024-06')).summary.actual, 20);
const posted = await act('costClose', close(upstream, 0, '2024-05'));
await set('批号价', 'F33', 4, { revision: 2 });
await run();
assert.equal((await read('2024-06')).summary.actual, 20);
await act('costReopen', close(posted.run, 1, '2024-05'));
await set('批号价', 'F33', 3, { revision: 3 });
await run();
console.log(
  'Period cost passed',
  checks,
  'checks plus concurrent close, cent allocation, loss, repricing, locks, reversal, ERP replay and access',
);

await login('admin');
await checkErp();
