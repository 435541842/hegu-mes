import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
assert.equal(process.env.BASE, 'http://127.0.0.1:5281');
let checks = 0;
async function client(port, login = 'admin') {
  let cookie = '';
  const api = async (path, body, status = 200) => {
    const res = await fetch('http://127.0.0.1:' + port + '/api/v1/' + path, {
      method: body ? 'POST' : 'GET',
      headers: {
        'X-Mes': '1',
        'Content-Type': 'application/json',
        Cookie: cookie,
      },
      body: JSON.stringify(body),
    });
    const text = await res.text();
    if (status === 'race') return res.status;
    assert.equal(res.status, status, path + ' ' + text.slice(0, 230));
    if (res.headers.get('set-cookie'))
      cookie = res.headers.get('set-cookie').split(';')[0];
    checks++;
    return text ? JSON.parse(text) : {};
  };
  await api('login', { login });
  const act = (name, body, status) =>
    api(
      'actions/' + name,
      {
        id: randomUUID(),
        terminal: 'test-a',
        device: 'D01',
        note: '集团验收',
        ...body,
      },
      status,
    );
  return { api, act, cookie };
}
const main = await client(5281),
  destination = 'EAST';
const unit = {
  code: 'SOUTH',
  name: '华南事业部',
  parent: 'ROOT',
  factory: false,
};
const plant = {
  code: destination,
  name: '东区工厂',
  parent: unit.code,
  factory: true,
};
if (process.argv[2] === 'create') {
  await main.act('groupCreate', unit);
  await main.act('groupCreate', unit, 409);
  await main.act('groupCreate', { ...plant, code: 'bad-name' }, 422);
  await main.act('groupCreate', plant);
  await main.act(
    'groupCreate',
    { ...plant, code: 'WEST', parent: 'EAST' },
    409,
  );
  console.log('集团建厂通过', checks);
  process.exit(0);
}
const east = await client(5286),
  viewer = await client(5281, 'viewer');
const read = (c) => c.api('group');
// A denied request is visible to the originating plant's administrator only.
const deniedProbe = await fetch(process.env.BASE + '/api/v1/operations?key=hidden-probe', {
  headers: { Cookie: viewer.cookie },
});
assert.equal(deniedProbe.status, 403);
const deniedTrace = deniedProbe.headers.get('x-trace-id');
assert.ok(deniedTrace);
const localHealth = (await main.api('operations')).performance;
assert(localHealth.incidents.some(x => x.trace === deniedTrace && x.status === 403));
assert(!JSON.stringify(localHealth).includes('hidden-probe'));
assert(!JSON.stringify((await east.api('operations')).performance).includes(deniedTrace));
console.log('Factory isolation of administration traces verified');
await (await import('./industry.mjs')).verifyIndustry(main, east, viewer);
assert.equal((await east.api('session')).factoryCode, destination);
assert.equal((await east.api('session')).factoryName, plant.name);
const eastLayout={widgets:['metrics'],links:['orders']};
await east.api('desk',{revision:0,target:'self',views:[],layout:eastLayout});
assert.deepEqual((await east.api('desk')).layout,eastLayout);
assert.equal((await main.api('desk')).personal,false);
await east.api('analytics',{revision:0,design:{name:'工厂隔离',query:{kind:'orders',q:'',zone:'',status:'',sort:'day'},rows:'place',columns:'',metric:'sum',chart:'line',frequency:'',hour:0}});
assert.equal((await east.api('analytics')).designs.length,1);
assert.equal((await main.api('analytics')).designs.length,0);
const isolated=await east.api('preferences');
assert.deepEqual(isolated.pins,[]);
await east.api('preferences',{...isolated,pins:['orders'],density:'compact'});
assert.deepEqual((await main.api('preferences')).pins,[]);
assert.equal((await main.api('preferences')).density,'standard');
assert.deepEqual((await east.api('preferences')).pins,['orders']);
assert.equal((await east.api('decisions',{question:'经营报告'})).site,'EAST');
assert.notEqual((await main.api('decisions',{question:'经营报告'})).site,'EAST');
assert.equal((await read(east)).sites.length, 1);
assert.equal((await read(main)).sites.length, 2);
assert.equal((await read(viewer)).sites.length, 1);
const foreign = await fetch('http://127.0.0.1:5286/api/v1/group', {
  headers: {
    cookie: main.cookie.replace('hegu_demo_v4=', 'hegu_demo_v4-EAST='),
  },
});
assert.equal(foreign.status, 401);
await east.act('groupCreate', unit, 403);
await viewer.act(
  'groupGrant',
  { login: 'viewer', revision: 0, enabled: true, destination },
  403,
);
const grant = { login: 'viewer', revision: 0, enabled: true, destination };
await main.act('groupGrant', grant);
assert.equal((await read(viewer)).sites.length, 2);
await main.act('groupGrant', grant, 409);
await main.act('groupGrant', { ...grant, revision: 1, enabled: false });
assert.equal((await read(viewer)).sites.length, 1);
const group = await read(main);
assert(!JSON.stringify(group).includes('plant_'));
const ledger = (c, lot, status) =>
  c.api('lot-ledger?lot=' + lot, undefined, status);
const local = 'L-RM01';
await ledger(east, local, 404);
const catalog = { code: 'P001', recipe: true, destination };
const plan = {
  destination,
  product: 'P001',
  day: group.today,
  line: 1,
  boxes: 80,
};
await main.act('groupPlan', plan, 409);
const ticket = (await main.act('groupCatalog', catalog)).ticket;
const handle = { ticket, revision: 0, reject: false };
await main.act('groupImport', handle, 403);
await east.act('groupImport', handle);
await east.act('groupImport', handle, 409);
await main.act('groupPlan', plan, 409);
await east.act('capacity', { day: plan.day, line: 1, boxes: 100 });
const pending = await main.act('groupPlan', plan);
const other = await main.act('groupPlan', plan);
const accepted = await east.act('groupAccept', {
  ...handle,
  ticket: pending.ticket,
});
assert(accepted.wo.startsWith('MO-G-'));
await east.act('groupAccept', { ...handle, ticket: other.ticket }, 409);
await east.act('groupAccept', {
  ...handle,
  ticket: other.ticket,
  reject: true,
});
assert.equal((await read(east)).sites[0].stats.lines[0].remaining, 20);
assert.equal(
  (await read(main)).sites.find((s) => s.code === 'EAST').stats.lines[0]
    .remaining,
  20,
);
const route = { origin: 'MAIN', destination, material: 'RM01', amount: 12.5 };
const ship = async () => {
  const { ticket } = await main.act('groupRoute', route);
  const request = { ...handle, ticket, sourceLot: local, id: randomUUID() };
  await east.act('groupShip', request, 403);
  const a = await main.act('groupShip', request);
  assert.deepEqual(a, await main.act('groupShip', request));
  return { ticket, revision: 1, reject: false };
};
await east.act('receive', {
  lot: local,
  material: 'RM01',
  supplier: '分厂供应商',
  made: group.today,
  qty: 5,
  zone: '原料库',
});
assert.equal((await ledger(east, local)).balance.warehouse, 5);
await east.act('qSpec', {
  stage: 'IQC',
  item: 'RM01',
  version: 0,
  enabled: true,
  samples: 1,
  accept: 0,
  retention: 0,
  tests: [{ name: '重量', unit: 'g', low: 1, high: 5 }],
});
const before = await ledger(main, local);
const rec = await ship();
assert.equal((await read(viewer)).docs.length,0)
const depot = await client(5281,'warehouse')
assert.equal((await read(depot)).sites[0].stats.finance,undefined)
await depot.act('groupBack', {...rec,revision:2},403)
await depot.act('groupRoute',route,403)
await main.act('groupGrant',{...grant,login:'warehouse',enabled:true})
assert((await read(depot)).docs.some(x=>x.ticket===rec.ticket))
await main.act('groupGrant',{...grant,login:'warehouse',revision:1,enabled:false})
assert.equal((await read(depot)).docs.length,0)
await main.act('groupReceive', rec, 403);
// This stock is allocated to active batches. Both transfer paths must remain
// blocked until every affected station signs and another person approves.
const reviewer = await client(5281, 'qc');
async function verifyFrozenTransfer(blocked) {
  const { ticket } = await main.act('freeze', { lot: local, value: true });
  assert(ticket);
  const readStop = async () => (await main.api('freezes?ticket=' + ticket)).rows[0];
  let stop = await readStop();
  assert(stop.pending > 0);
  await blocked();
  await main.act('freeze', { lot: local, value: false }, 409);
  const post = (action, task) => main.api('freezes', {
    id: randomUUID(), ticket, revision: stop.revision, note: '集团调拨现场核实', action, task,
  });
  for (const t of stop.tasks) {
    await post('sign', t.id);
    stop = await readStop();
  }
  assert.equal(stop.pending, 0);
  await post('request');
  stop = await readStop();
  const release = { lot: local, value: false, ticket, revision: stop.revision };
  await main.act('freeze', release, 403);
  await blocked();
  await reviewer.act('freeze', release);
}
await verifyFrozenTransfer(() => east.act('groupReceive', rec, 409));
const results = await Promise.all(
  [1, 2].map(() => east.act('groupReceive', rec, 'race')),
);
assert.deepEqual(results.sort(), [200, 409]);
const incoming = await ledger(east, 'TR-' + rec.ticket);
assert.equal(incoming.balance.frozen, true);
const firstAlert=(await east.api('messages?category=stock&q=TR-'+rec.ticket)).items[0];
assert.equal(firstAlert.code,'TR-'+rec.ticket);
const readAlert={tokens:[firstAlert.token],seen:true};
await east.api('messages/read',readAlert);
assert.ok((await east.api('messages?category=stock&q=TR-'+rec.ticket)).items[0].seen);
await main.api('messages/read',readAlert,409);
assert.equal(incoming.balance.warehouse, 12.5);
assert.equal(incoming.balance.difference, 0);
const lot = 'TR-' + rec.ticket;
await east.act('freeze', { lot, value: false }, 409);
await east.act('qInspect', {
  stage: 'IQC',
  target: lot,
  revision: 1,
  readings: [[3]],
});
await verifyFrozenTransfer(() => east.act('freeze', { lot, value: false }, 409));
await east.act('freeze', { lot, value: false });
assert.equal((await ledger(east, local)).balance.warehouse, 5);
const returned = await ship();
await east.act('groupReceive', { ...returned, reject: true });
await main.act('groupBack', { ...returned, revision: 2 });
await main.act('groupBack', { ...returned, revision: 2 }, 409);
const after = await ledger(main, local);
assert.equal(after.balance.warehouse, before.balance.warehouse - route.amount);
assert.equal(after.balance.difference, 0);
assert.deepEqual(after.balance.issues, []);
await main.act('costRun', {});
await east.act('costRun', {});
console.log('集团双入口、授权撤销、物料配方、产能、在途与退回通过', checks);
