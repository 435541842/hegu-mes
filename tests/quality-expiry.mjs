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

const samples = () => api('qms?section=samples');
const record = (await samples()).rows[0];
assert.equal(record.remaining, 0);
const command = { stage: 'FQC', target: record.target, note: '到期留样处置' };
assert.deepEqual(
  (
    await Promise.all([1, 2].map(() => act('qDispose', command, 'race')))
  ).sort(),
  [200, 409],
);
const after = await samples();
assert.ok(after.rows[0].disposal);
assert.equal(after.stats.due, 0);
console.log('QMS sample expiry boundary and concurrent disposal verified');
