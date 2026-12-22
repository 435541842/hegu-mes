import { photo } from './inspection-photo.mjs'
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
const admin = client(),
  staff = client(),
  station = client(),
  other = client(station.terminal);
await admin.login('admin');
const save = async (kind, body, status = 200) =>
  admin.api('security', { kind, note: 'v1.9 业务验收', ...body }, status);
const read = async () => (await admin.api('security')).data;
const unitCfg = { name: '一车间', lines: [1, 2], zones: ['原料库'] };
const unit = (await save('unit', unitCfg)).id;
const sub = (await save('unit', { ...unitCfg, name: '包装组', parent: unit }))
  .id;
await save('unit', { ...unitCfg, id: unit, revision: 1, parent: sub }, 422);
const post = (await save('post', { name: '车间生产主管', supervisor: true }))
  .id;
const cfg = {
  name: '一车间计划员',
  enabled: true,
  template: 'leader',
  menus: ['orders', 'feed'],
  actions: ['order', 'start', 'undoFeed', 'confirm'],
};
await save('role', { ...cfg, actions: ['release'] }, 422);
await save('role', { ...cfg, actions: ['configure'] }, 422);
const role = (await save('role', cfg)).id;
const extra = (
  await save('role', {
    name: '临时仓管',
    enabled: true,
    template: 'warehouse',
    menus: ['stock'],
    actions: ['move', 'count', 'receive'],
  })
).id;
const login = 'supervisor.demo';
const member = {
  unit,
  post,
  login,
  password: 'Change!' + randomUUID(),
  fullName: '王明',
  enabled: true,
  emergency: false,
  assignments: [{ role }, { role: extra }],
};
await save('member', member);
await staff.login(login, member.password);
const state = await staff.state();
assert.deepEqual(
  state.lines.map((l) => l.id),
  [1, 2],
);
assert(state.orders.length > 0 && state.orders.every((o) => o.line <= 2));
assert(state.lots.length > 0 && state.lots.every((l) => l.zone === '原料库'));
const boundary={kind:'',q:'',line:null,zone:'',status:'',sort:'day',desc:true};
const lookup=await staff.api('lookup',boundary);
assert.ok(lookup.items.length && lookup.items.every(r=>['stock','orders'].includes(r.kind)));
assert.ok(lookup.items.filter(r=>r.kind==='stock').every(r=>r.place==='原料库'));
await staff.api('lookup',{...boundary,kind:'orders',line:3},403);
await staff.api('lookup',{...boundary,kind:'stock',zone:'冷库'},403);
await staff.api('lookup',{...boundary,kind:'qc'},403);
const analysis={name:'仓储',query:{...boundary,kind:'stock'},rows:'place',columns:'status',chart:'bar',metric:'count',frequency:'',hour:8};
const cells=(await staff.api('analytics/preview',analysis)).cells;
assert.ok(cells.length&&cells.every(x=>x.label==='原料库'));
for(const opts of [{kind:'orders',line:3},{kind:'stock',zone:'冷库'},{kind:'qc'}])
 await staff.api('analytics/preview',{...analysis,query:{...boundary,...opts}},403);
const target='post:'+post;
const d={target,revision:0,layout:{widgets:['lines','links'],links:['orders','erp']},views:[]};
await admin.api('desk',d);
assert.deepEqual((await staff.api('desk')).layout.links,['orders']);
await admin.api('desk',{...d,revision:1,layout:null});
const scopedAlerts=await staff.api('messages');
assert.ok(scopedAlerts.items.every(x=>x.category==='stock' && x.detail.startsWith('原料库')));
assert(!state.access.actions.includes('undoFeed'));
assert.equal(state.access.roles.length, 2);
for (const endpoint of [
  'security',
  'accounts',
  'planning',
  'catalog?kind=orders',
  'lot-ledger?lot=L-RM01',
  'operations',
  'events',
  'transfers',
  'management',
  'trace/B-3',
  'photos/1',
  'access-log',
])
  await staff.api(endpoint, endpoint === 'accounts' ? {} : undefined, 403);
await staff.api('security', { kind: 'policy' }, 403);
await staff.act('order', { line: 3, product: 'P001', qty: 2 }, 403);
await staff.act('order', { line: 2, product: 'P001', qty: 2 });
const hidden = (await admin.act('order', { line: 3, product: 'P001', qty: 2 }))
  .wo;
await staff.act('start', { wo: hidden, line: 1 }, 403);
await staff.act('undoFeed', { batch: 'B-1', original: 'x' }, 403);
await staff.act('count', { lot: 'L-PK01', qty: 3, revision: 1 }, 403);
await staff.act(
  'move',
  { lot: 'L-RM01', zone: '冷库', revision: 1, note: '移库' },
  403,
);
await staff.act('release', { batch: 'B-1', qty: 1 }, 403);
await staff.act('receive', {
  material: 'RM01',
  made: state.today,
  qty: 2,
  supplier: '授权验证',
});
const session = (await read()).sessions.find((s) => s.login === login);
await save('disconnect', { session: session.id });
await staff.api('state', undefined, 401);
await staff.login(login, member.password);
await save('role', {
  ...cfg,
  id: role,
  revision: 1,
  actions: ['confirm', 'undoFeed'],
});
await save('role', { ...cfg, id: role, revision: 1 }, 409);
await staff.api('state', undefined, 401);
await staff.login(login, member.password);
await staff.act('order', { line: 1, product: 'P001', qty: 2 }, 403);
const update = {
  ...member,
  revision: 2,
  password: '',
  emergency: true,
  assignments: [
    { role },
    { role: extra, until: new Date(Date.now() + 3000).toISOString() },
  ],
};
await save('member', update);
await staff.login(login, member.password);
const before = await staff.state();
assert(
  before.access.actions.includes('undoFeed') &&
    before.access.actions.includes('count'),
);
await new Promise((resolve) => setTimeout(resolve, 3200));
const after = await staff.state();
assert.equal((await staff.api('messages')).total,0);
if(scopedAlerts.items.length) await staff.api('messages/read',{tokens:[scopedAlerts.items[0].token],seen:true},409);
assert(
  !after.access.menus.includes('stock') &&
    !after.access.actions.includes('count'),
);
await staff.act(
  'receive',
  { material: 'RM01', made: state.today, qty: 1, supplier: '到期' },
  403,
);
const policy = (await read()).policy;
await save('policy', { ...policy, mixed: true, minimum: 15, attempts: 3 });
await save(
  'member',
  { ...member, login: 'test.weak', password: 'abcdefghijklmnop' },
  422,
);
await save('policy', { ...policy, revision: 2 });
await save('member', { ...member, password: '', revision: 3, emergency: true });
// Run on an untouched demo fixture, before other suites consume B-2 or enroll devices.
if (process.env.SECURITY_DEVICE === '1') {
  const scanRole = (
    await save('role', {
      name: '临时投料',
      enabled: true,
      template: 'worker',
      menus: ['feed'],
      actions: ['feed', 'reserve', 'report'],
    })
  ).id;
  const until = new Date(Date.now() + 120000).toISOString();
  const named = {
    ...member,
    login: 'scan.temp',
    fullName: '临时投料员',
    assignments: [{ role: scanRole, until }],
  };
  await save('member', named);
  const batch = 'B-2',
    lot = 'L-RM01',
    body = { batch, lot, qty: 1 };

  await admin.act('inspect', { batch, kind: '清场', passed: true, photo });
  const { code } = await admin.api('terminal', {
    mode: 'enroll',
    line: 2,
    target: 'D01',
    note: '授权测试',
  });
  await station.login('admin');
  await station.api('terminal', { mode: 'activate', code });
  await station.api('logout', {});
  await station.login(named.login, named.password);
  await other.login(named.login, named.password);
  await other.act('reserve', body, 403);
  await station.act('feed', body);
  const { id: grant } = await station.act('reserve', body);
  const active = await station.state();
  assert(active.terminals.some((t) => t.local && t.line === 2));
  assert(
    active.grants.some(
      (g) =>
        g.local &&
        !g.blocked &&
        g.id === grant &&
        Date.parse(g.expires) <= Date.parse(until),
    ),
  );
  await station.act('sync', {
    batch,
    grant,
    qty: 1,
    occurred: new Date().toISOString(),
  });
  await station.act('settle', { batch, grant });
  const next = await station.act('reserve', body);
  await save('member', {
    ...named,
    password: '',
    revision: 1,
    assignments: [],
  });
  await station.api('state', undefined, 401);
  assert(
    (await admin.state()).grants.some((g) => g.id === next.id && g.blocked),
  );
  await station.login(named.login, named.password);
  const none = await station.state();
  assert(
    !none.orders?.length && !none.lots?.length && !none.access.actions.length,
  );
  await station.act('feed', body, 403);
  console.log(
    'Scoped scanner pairing, offline quota expiry, sync, settlement and revocation passed',
  );
}
const info = await read();
assert(!JSON.stringify(info).includes(member.password));
assert(info.changes.some((x) => x.action === 'accessChange'));
console.log(
  'Scoped role, department, multiple roles, expiry, emergency, session revocation, policy and audit passed',
  checks,
);
