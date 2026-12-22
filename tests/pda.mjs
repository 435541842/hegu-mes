import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5281');
let checks = 0;
function client(url = base, version = 0) {
  const cookies = new Map(),
    terminal = randomUUID();
  async function call(route, body, status = 200, extra = {}) {
    const res = await fetch(url + '/api/v1/' + route, {
      method: body ? 'POST' : 'GET',
      headers: {
        'Content-Type': 'application/json',
        'X-Mes': '1',
        'X-Terminal': terminal,
        'User-Agent': version ? 'Android HeguPDA/' + version : 'Desktop',
        Cookie: [...cookies].map(([k, v]) => k + '=' + v).join('; '),
        ...extra,
      },
      body: body ? JSON.stringify(body) : undefined,
    });
    for (const h of res.headers.getSetCookie()) {
      const [k, v] = h.split(';')[0].split('=');
      if (v) cookies.set(k, v);
      else cookies.delete(k);
    }
    const data = await res.json();
    assert.equal(
      res.status,
      status,
      route + ' ' + JSON.stringify(data).slice(0, 160),
    );
    checks++;
    return data;
  }
  return { cookies, call, terminal };
}
const admin = client().call,
  warehouse = client().call,
  app = client(base, 30600),
  p = app.call;
const login = { login: 'admin' };
const change = {
  site: 'MAIN',
  code: 'PDA-01',
  name: '一号仓库',
  action: 'issue',
  minimum: 30600,
  reason: '仓库测试',
  revision: 0,
};
const manage = 'pda/manage',
  activate = 'pda/activate',
  fleet = 'pda/fleet';
await admin('login', login);
await warehouse('login', { login: 'warehouse' });
await warehouse(fleet, null, 403);
await warehouse(manage, change, 403);
await admin(manage, { ...change, site: 'OTHER' }, 403);
await p('session', null, 403);
await p('login', login, 403);
const { activation: code } = await admin(manage, change);
assert.equal(code.length, 20);
await admin(manage, change, 409);
const input = { code, model: 'PDA 36' };
await client(base, 30599).call(activate, input, 403);
await client('http://127.0.0.1:5286', 30600).call(activate, input, 403);
await p(activate, input);
await client(base, 30600).call(activate, input, 403);
await p('login', { login: 'warehouse' });
assert.equal((await p('session')).user, 'warehouse');
await p('state?compact=1');
assert.equal((await p('pda/inbox')).pending, 0);
const wrapped = await p('pda/inbox', null, 200, { 'X-Mes-Envelope': '1' });
assert.equal(wrapped.data.pending, 0);
const pairing = await admin('terminal', {
  line: 1,
  target: 'D01',
  mode: 'enroll',
  note: '工位停用验证',
});
await p('terminal', { mode: 'activate', code: pairing.code });
await p('session', null, 403, { 'X-Terminal': randomUUID() });
const list = async () => (await admin(fleet + '?q=PDA-01')).devices[0];
const current = await list();
assert.equal(current.last_login, 'warehouse');
assert.equal(current.status, '在线');
assert.equal(current.device, 'D01');
assert(!/enrollment|proof/.test(JSON.stringify(current)));
await admin(manage, { ...change, action: 'minimum', revision: 1 }, 409);
await admin(manage, {
  ...change,
  action: 'minimum',
  revision: 2,
  minimum: 30601,
});
await p('state', null, 403);
assert.equal((await list()).status, '需升级');
await admin(manage, { ...change, action: 'minimum', revision: 3 });
await p('session');
await admin(manage, { ...change, action: 'disable', revision: 4 });
await p('state', null, 403);
assert.equal((await list()).status, '已停用');
assert.equal((await list()).device, null);
const saved = app.cookies.get('hegu_pda_MAIN');
app.cookies.delete('hegu_pda_MAIN');
await p('state', null, 403, { 'user-agent': 'Desktop' });
app.cookies.set('hegu_pda_MAIN', saved);
const retry = await admin(manage, { ...change, action: 'renew', revision: 5 });
await p(activate, { code: retry.activation, model: '二次登记' });
assert(!(await p('session')).user);
await p('login', login);
await p('state?compact=1');
const east = client('http://127.0.0.1:5286').call;
await east('login', login);
await east(fleet + '?factory=MAIN', null, 403);
await east(manage, change, 403);
const eastCode = await admin(manage, { ...change, site: 'EAST' });
assert.equal((await east(fleet)).devices[0].status, '待激活');
assert.equal((await list()).history.length, 7);
assert.notEqual(eastCode.activation, code);
console.log(
  'PDA activation, session binding, revocation, version and factory boundaries passed',
  checks,
);
