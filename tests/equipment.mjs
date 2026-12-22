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
const machine = 'EQ-025',
  note = '设备验收',
  part = 'BR-25';
const asset = {
  machine,
  name: '自动包装机',
  model: 'PK-800',
  line: 1,
  owner: '包装班组',
  unit: '箱',
  ideal: 10,
  inspectDays: 1,
  maintainDays: 30,
  instructions: '检查传动与温控',
  protocol: 'OPC UA',
  point: 'Line1.Packer',
  enabled: true,
  revision: 0,
  note,
};
const read = (section, q = '') =>
  api(
    (['parts', 'ledger'].includes(section)
      ? 'spares'
      : ['metrics', 'versions', 'entry', 'loss'].includes(section)
        ? 'oee'
        : 'equipment') +
      '?' +
      new URLSearchParams({ section, q }),
  );
await act('machineSave', asset);
await act('machineSave', asset, 409);
await act('machineSave', { ...asset, line: 2, revision: 1 }, 409);
await act('machineSave', { ...asset, machine: 'OTHER', ideal: 0 }, 422);
assert.equal((await read('assets')).rows[0].name, asset.name);
assert.equal((await read('plans')).due, 1);
const service = { machine, kind: '点检', result: '正常', revision: 1, note };
await act('serviceLog', service);
await act('serviceLog', service, 409);
await act('serviceLog', { ...service, kind: '保养', revision: 2 });
assert.equal((await read('plans')).due, 0);
const { ticket } = await act('serviceLog', {
  ...service,
  revision: 3,
  result: '异常',
  note: '传动异响',
});
const task = { machine, ticket, note };
await act('machineSave', { ...asset, enabled: false, revision: 4 }, 409);
await act('repairAssign', { ...task, revision: 1, assignee: 'nobody' }, 422);
await act('repairAssign', { ...task, revision: 1, assignee: 'leader' });
await act('repairFinish', { ...task, revision: 2 }, 403);
const spare = {
  part,
  name: '传动轴承',
  unit: '件',
  minimum: 2,
  revision: 0,
  note,
};
await act('spareSave', spare);
await login('warehouse');
const stock = {
  part,
  kind: '入库',
  qty: 3,
  voucher: 'IN-25',
  note,
  id: randomUUID(),
};
assert.deepEqual(await act('sparePost', stock), await act('sparePost', stock));
await act('sparePost', { ...stock, id: randomUUID() }, 409);
const take = { part, kind: '领用', ticket, qty: 2, note };
assert.deepEqual(
  (
    await Promise.all(
      ['A', 'B'].map((voucher) =>
        act('sparePost', { ...take, voucher }, 'race'),
      ),
    )
  ).sort(),
  [200, 409],
);
assert.equal((await read('parts')).rows[0].balance, 1);
await act('sparePost', { ...take, kind: '退回', qty: 3, voucher: 'RT' }, 409);
await act('sparePost', { ...take, kind: '退回', qty: 1, voucher: 'RT' });
assert.equal((await read('ledger')).rows.length, 3);
await login('leader');
await act('repairFinish', { ...task, revision: 2 });
await act('repairAccept', { ...task, revision: 3, decision: '通过' }, 403);
await login('admin');
await act('repairAccept', { ...task, revision: 3, decision: '返工' });
await act('repairAssign', { ...task, revision: 4, assignee: 'admin' });
await act('repairFinish', { ...task, revision: 5 });
await login('leader');
await act('repairAccept', { ...task, revision: 6, decision: '通过' });
await login('admin');
const result = (await read('repairs')).rows[0];
assert.equal(result.status, '已验收');
assert.equal(result.parts[0].net, 1);
await act('sparePost', { ...take, voucher: 'closed' }, 409);
assert.ok((await read('history', ticket)).rows.length >= 6);
const day = '2026-01-12';
const detail = {
  machine,
  day,
  shift: '白班',
  starts: day + 'T19:00',
  ends: day + 'T20:00',
  total: 240,
  rejects: 12,
  source: '设备计数',
  ideal: 10,
  revision: 0,
  note,
};
const stop = {
  machine,
  reason: '设备故障',
  started: day + 'T19:50',
  ended: day + 'T20:10',
  note,
};
await act('stopLog', stop);
await act('stopLog', { ...stop, started: day + 'T18:30' }, 409);
await act('stopLog', { ...stop, ended: stop.started }, 422);
await act('oeeSave', { ...detail, ends: day + 'T21:00' }, 422);
await act('oeeSave', { ...detail, rejects: 241 }, 422);
await act('oeeSave', detail);
await act('oeeSave', detail, 409);
await act('oeeSave', { ...detail, revision: 1 });
assert.equal((await read('versions')).rows.length, 2);
const preview = await api(
  'oee?' +
    new URLSearchParams({ section: 'preview', day, shift: '夜班', machine }),
);
assert.equal(preview.starts, day + 'T20:00');
const night = {
  ...detail,
  starts: preview.starts,
  ends: preview.ends,
  shift: '夜班',
  source: '产线报工',
  total: preview.total,
  rejects: 0,
};
await act('oeeSave', { ...night, total: night.total + 1 }, 409);
await act('oeeSave', night);
const metrics = (await read('metrics')).rows;
assert.equal(metrics.length, 2);
assert.deepEqual(
  metrics.map((x) => x.lost),
  [600, 600],
);
assert.deepEqual(metrics.find((x) => x.shift === '白班').rates, {
  availability: 83.33,
  performance: 80,
  quality: 95,
  oee: 63.33,
  abnormal: false,
});
assert.equal((await read('loss')).rows[0].seconds, 1200);
const current = await act('stopLog', { machine, reason: '保养', note });
await act('repairOpen', { machine, stopped: true, note }, 409);
await act('stopEnd', { machine, stop: current.stop, note });
await act('stopEnd', { machine, stop: current.stop, note }, 409);
assert.equal((await read('stops')).rows.length, 2);
await login('viewer');
await act('machineSave', asset, 403);
await act('oeeSave', detail, 403);
await login('worker');
await api('equipment?section=assets', undefined, 403);
await api('spares?section=parts', undefined, 403);
await api('oee?section=metrics', undefined, 403);
console.log(
  'Equipment passed',
  checks,
  'HTTP checks, repair identity, spare race, loss overlap, cross-shift, OEE and revisions',
);
