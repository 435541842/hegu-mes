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
const path = 'preferences';
const settings = { revision: 0, pins: [], density: 'standard' };
await api(path, undefined, 401);
await login('viewer');
assert.deepEqual(await api(path), settings);
await api(path, { ...settings, pins: ['workflow'] }, 403);
await api(path, { ...settings, pins: ['settings'] }, 403);
await api(path, { ...settings, pins: ['trace', 'trace'] }, 422);
await api(path, { ...settings, density: 'large' }, 422);
await api(path, { ...settings, pins: null }, 422);
await api(
  path,
  {
    ...settings,
    pins: [
      'trace',
      'home',
      'group',
      'qc',
      'pda',
      'ship',
      'print',
      'base',
      'orders',
    ],
  },
  422,
);
const concurrent = await Promise.all(
  ['qc', 'home'].map((k) => api(path, { ...settings, pins: [k] }, 'race')),
);
assert.deepEqual(concurrent.sort(), [200, 409]);
const saved = await api(path, {
  revision: 1,
  density: 'compact',
  pins: ['orders', 'erp'],
});
assert.equal(saved.revision, 2);
assert.deepEqual((await api(path)).pins, saved.pins);
await login('admin');
assert.deepEqual(await api(path), settings);
await login('viewer');
assert.deepEqual(await api(path), saved);
console.log(
  'Personal settings, validation, race, account boundaries passed',
  checks,
);
