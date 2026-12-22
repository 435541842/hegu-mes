import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5281');
let checks = 0;
function client(terminal = randomUUID()) {
  const cookies = new Map();
  async function api(path, body, expected = 200, headers = {}) {
    const res = await fetch(base + '/api/v1/' + path, {
      method: body ? 'POST' : 'GET',
      headers: {
        Cookie: [...cookies.values()].join('; '),
        'Content-Type': 'application/json',
        'X-Mes': '1',
        'X-Terminal': terminal,
        ...headers,
      },
      body: JSON.stringify(body),
    });
    const text = await res.text();
    assert.equal(res.status, expected, path + ' ' + text.slice(0, 250));
    for (const raw of res.headers.getSetCookie())
      cookies.set(raw.split('=')[0], raw.split(';')[0]);
    checks++;
    return text ? JSON.parse(text) : {};
  }
  const act = (action, p, status) =>
    api(
      'actions/' + action,
      { id: randomUUID(), device: 'D01', terminal, ...p },
      status,
    );
  return {
    api,
    terminal,
    act,
    state: () => api('state'),
    login: (login, password, status) =>
      api('login', { login, password }, status),
  };
}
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
    { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] },
  ).trim();
const admin = client(),
  staff = client(),
  bad = client();
await admin.login('admin');
await staff.login('leader');
const read = (suffix = '') => admin.api('governance' + suffix);
const act = (op, args = {}, status = 200) =>
  admin.api(
    'governance',
    { op, note: '测试数据安全管理 13912345678', ...args },
    status,
  );
await bad.api('governance', undefined, 401);
await staff.api('governance', undefined, 403);
const original = (await read()).policy;
assert.equal(original.approval, false);
const policy = { ...original, approval: true, threshold: 3 };
await act('policy', { ...policy, retention: 1 }, 422);
await act('policy', policy);
await act('policy', policy, 409);
for (let i = 0; i < 3; i++)
  await bad.login('security.sample', 'dont-store-this', 401);
let board = await read('?kind=变更');
const update = board.items.find((r) => r.subject === 'audit_policy · UPDATE');
assert.equal(update.previous.approval, false);
assert.equal(update.current_value.approval, true);
assert.equal(update.actor, 'admin');
const alert = board.alerts.find((a) => a.actor === 'security.sample');
assert.equal(alert.hits, 3);
await act('ack', { eventId: alert.event_id });
await act('ack', { eventId: alert.event_id }, 409);
assert(!(await read()).alerts.some((a) => a.actor === 'security.sample'));
assert.equal(
  sql(
    "select count(*) from audit_trail a where a::text like '%dont-store-this%' or a::text like '%13912345678%'",
  ),
  '0',
);
const design = {
  name: '生产审计',
  query: { kind: 'orders', status: '', q: '', zone: '', sort: 'day' },
  frequency: '',
  hour: 8,
  rows: 'place',
  columns: 'status',
  chart: 'bar',
  metric: 'sum',
};
const preview = (u, apply = false, extra = {}) =>
  u.api('analytics/preview?export=true&apply=' + apply, {
    ...design,
    ...extra,
  });
assert((await preview(staff)).ask);
const pending = await preview(staff, true);
assert(pending.ticket && !pending.cells);
assert.equal((await preview(staff, true)).ticket, pending.ticket);
await staff.api(
  'governance',
  { op: 'approve', id: pending.ticket, note: '试图越权审批' },
  403,
);
await act('approve', { id: pending.ticket });
await act('reject', { id: pending.ticket }, 409);
const visible = await preview(staff);
assert(visible.watermark.includes('leader') && visible.cells.length);
assert((await preview(staff, false, { metric: 'avg' })).ask);
const self = await preview(admin, true);
await act('approve', { id: self.ticket }, 403);
sql(
  "update export_permits set reviewed=now()-interval '16 minutes' where actor='leader'",
);
assert((await preview(staff)).ask);
const event = (await staff.api('events?size=1')).items[0];
assert(event);
const page = await staff.api('events/export?apply=true', { ids: [event.id] });
assert(page.ticket);
await act('reject', { id: page.ticket });
assert((await staff.api('events/export', { ids: [event.id] })).ask);
const transfer = (
  await staff.api('transfers/export', {
    id: randomUUID(),
    kind: '库存明细',
    format: 'xlsx',
    from: '',
    to: '',
    line: 0,
  })
).id;
for (let i = 0; i < 40; i++) {
  const item = (await staff.api('transfers')).find((t) => t.id === transfer);
  if (item.downloadable) break;
  await new Promise((r) => setTimeout(r, 500));
}
const path = 'transfers/' + transfer;
await staff.api(path + '/file', undefined, 403);
const file = await staff.api(path + '/permit?apply=true', {});
assert(file.ticket);
await act('approve', { id: file.ticket });
assert((await staff.api(path + '/permit', {})).ready);
await act('archive');
board = await read();
const archive = board.archives[0];
assert(archive.total > 5 && archive.digest.length === 64);
assert((await read('?archive=' + archive.id)).items.length);
assert.equal((await act('verify', { id: archive.id })).detail, '封存校验一致');
for (const name of [
  'audit_trail',
  'audit_archives',
  'audit_reviews',
  'audit_members',
])
  for (const query of ['delete from ' + name, 'truncate ' + name])
    assert.throws(() => sql(query));
assert.throws(() => sql("update audit_trail set actor='bad'"));
assert.equal((await act('cleanup')).detail, '清理失效会话 0 条');
const expired = randomUUID(), recent = randomUUID();
sql(`insert into access_sessions(id,login,onsite,revision,expires) values
  ('${expired}','retention.fixture',true,'1',now()-interval '91 days'),
  ('${recent}','retention.fixture',true,'1',now()-interval '89 days')`);
assert.equal((await act('cleanup')).detail, '清理失效会话 1 条');
assert.equal(sql("select id from access_sessions where login='retention.fixture'"), recent);
await act('policy', { ...policy, revision: 2, approval: false });
const request = (await read()).permits.find((r) =>
  r.subject.startsWith('停用全厂'),
);
assert(request && (await read()).policy.approval);
await act('approve', { id: request.id }, 403);
const officer = { login: 'audit.officer', password: randomUUID() + '!Xm' };
await admin.api('accounts', {
  ...officer,
  fullName: '安全复核',
  roleKey: 'admin',
  enabled: true,
  emergency: false,
  note: '仅测试安全复核',
});
const second = client();
await second.login(officer.login, officer.password);
await act('policy', { ...policy, threshold: 4, revision: 2 });
await second.api('governance', {
  op: 'approve',
  id: request.id,
  note: '过时申请不得覆盖新策略',
}, 409);
assert((await read()).policy.approval);
await second.api('governance', {
  op: 'reject',
  id: request.id,
  note: '驳回过时的申请',
});
await act('policy', { ...policy, threshold: 4, revision: 3, approval: false });
const current = (await read()).permits.find((r) =>
  r.subject.startsWith('停用全厂') && r.state === '待审批',
);
await second.api('governance', {
  op: 'approve',
  id: current.id,
  note: '双人复核通过',
});
assert.equal((await read()).policy.approval, false);
await act('policy', { ...original, revision: 4 });
assert.equal(
  sql(
    "select count(*) from audit_trail a where a::text like '%" +
      officer.password +
      "%' or a::text like '%$AQAAAA%'",
  ),
  '0',
);
const masked = (await staff.api('events?action=newUser')).items[0];
assert.equal(masked.note, '权限变更');
assert(!masked.full_name.includes('管理员'));
console.log(
  'Governance: field diff, masking, alerts, approval, export binding, archive, immutable records passed',
  checks,
);
