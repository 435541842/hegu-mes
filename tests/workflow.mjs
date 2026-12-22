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
const note = '审批验收';
const change = (action, data = {}, status = 200) =>
  api('workflow', { id: randomUUID(), note, action, ...data }, status);
const node = (name, people, mode = '会签') => ({
  name,
  people,
  minutes: 60,
  mode,
});
const publish = (kind, branches, revision = 0, status) =>
  change('publish', { kind, branches, revision, enabled: true }, status);
const single = (people, mode) => [
  { minimum: 0, steps: [node('主管审核', people, mode)] },
];
const read = async (tab = '待我审批', q = '') =>
  (await api('workflow?' + new URLSearchParams({ tab, q }))).board;
const find = async (tab, q) => (await read(tab, q)).items[0];
const vote = (action, row, extra = {}, status) =>
  change(
    action,
    { ticket: row.ticket, revision: row.revision, ...extra },
    status,
  );
await login('admin');
const password = 'Aa!' + randomUUID();
const staff = {
  fullName: '采购复核员',
  roleKey: 'leader',
  login: 'review.39',
  enabled: true,
  password,
  note,
  emergency: false,
};
await api('accounts', staff);
const today = (await api('state')).today;
const high = [
  { minimum: 0, steps: [node('普通复核', ['leader', 'admin'], '或签')] },
  {
    minimum: 100,
    steps: [
      node('双人复核', ['leader', 'review.39']),
      node('财务终审', ['admin']),
    ],
  },
];
await publish('采购', high);
await publish('采购', high, 0, 409);
await publish('内部申请', single(['admin', 'admin']), 0, 422);
await publish('付款', single(['leader']), 0, 422);
await publish('费用申请', single(['leader', 'admin'], '或签'));
await publish('内部申请', single(['leader']));
await login('warehouse');
await publish('采购', high, 1, 403);
const purchase = {
  supplier: '流程供应商',
  material: 'RM01',
  qty: 10,
  price: 10,
  zone: '原料库',
  due: today,
  note,
};
await act('poCreate', { ...purchase, price: undefined }, 422);
const { po } = await act('poCreate', purchase);
const order = async () => (await api('purchases?q=' + po)).orders[0];
const ticket = (await order()).workflow;
assert.ok(ticket);
const original = await find('我发起的', ticket);
assert.equal(original.amount, 100);
assert.equal(original.route.steps.length, 2);
await vote('approve', original, {}, 403);
await vote('remind', original);
await login('leader');
await act('poApprove', { po, revision: 1, note }, 409);
await act('poReject', { po, revision: 1, note }, 409);
assert.equal((await api('pda/inbox')).workflows, 1);
const assigned = await find('待我审批', ticket);
const myMsg=(await api('messages?category=workflow')).items.find(x=>x.code===ticket);
assert.ok(myMsg && !myMsg.seen);
assert.equal((await api('messages?category=purchase&q='+po)).matched,0);
const seen={tokens:[myMsg.token],seen:true};
await api('messages/read',seen);
assert.equal((await api('messages?category=workflow')).items.find(x=>x.code===ticket).seen,true);
assert.equal((await find('待我审批', ticket)).revision,assigned.revision);
assert.equal(assigned.history[1].decision, '人工催办');
await vote('delegate', assigned, { target: 'admin' }, 409);
const id = randomUUID(),
  first = await vote('approve', assigned, { id });
assert.deepEqual(await vote('approve', assigned, { id }), first);
await api('messages/read',seen,409);
await vote('reject', assigned, { id }, 409);
await vote('approve', assigned, {}, 409);
assert.equal((await order()).status, '待审批');
await login('admin');
await publish(
  '采购',
  [
    ...single(['leader', 'admin'], '或签'),
    { minimum: 0, zone: '原料库', steps: [node('原料复核', ['admin'])] },
  ],
  1,
);
assert.equal((await find('全部流程', ticket)).version, 1);
await act('poReceive', { po, revision: 1, qty: 1, made: today, note }, 409);
await api('login', { login: staff.login, password });
await vote('approve', await find('待我审批', ticket));
await login('admin');
const last = await find('待我审批', ticket);
assert.equal(last.step, 1);
assert.deepEqual(
  (
    await Promise.all(
      ['approve', 'approve'].map((a) => vote(a, last, {}, 'race')),
    )
  ).sort(),
  [200, 409],
);
assert.equal((await order()).status, '已批准');
assert.equal((await order()).revision, 2);
const { lot } = await act('poReceive', {
  po,
  revision: 2,
  qty: 10,
  made: today,
  note,
});
await act('incomingCheck', { lot, verdict: '合格', report: 'QC39', note });
const b = (await api('sourcing?section=bills&q=' + po)).rows[0];
await act('matchBill', {
  po,
  snapshot: b.snapshot,
  previous: b.previous,
  claimed: 100,
  reference: 'B39',
  note,
});
const bill = async () =>
  (await api('finance?section=payables&q=' + po)).rows[0];
const ap = async () => {
  const { statement, revision } = await bill();
  return { statement, revision, po, note };
};
await act('postPayable', { ...(await ap()), due: today });
await publish('付款', single(['admin']));
const save = (kind, data) => api('security', { kind, note, ...data });
const unit = (
  await save('unit', {
    name: '财务部',
    lines: (await api('state')).lines.map((l) => l.id),
    zones: ['冷库', '原料库', '包材库'],
  })
).id;
const post = (await save('post', { name: '出纳', supervisor: false })).id;
const role = (
  await save('role', {
    template: 'finance',
    menus: ['finance', 'workflow'],
    actions: ['payment'],
    name: '出纳岗',
    enabled: true,
  })
).id;
const payer = { login: 'pay.39', password };
await save('member', {
  ...payer,
  unit,
  post,
  fullName: '付款员',
  assignments: [{ role }],
  enabled: true,
  emergency: false,
});
await api('login', payer);
const pay = {
  ...(await ap()),
  amount: 55,
  booked: today,
  kind: '付款',
  reference: 'AP39',
};
const pending = await act('payment', pay);
assert.equal(pending.status, '待审批');
assert.equal((await bill()).paid, 0);
await act('payment', { ...pay, reference: 'AP39A' }, 409);
await login('admin');
await vote('approve', await find('待我审批', pending.workflow));
assert.equal((await bill()).paid, 55);
await publish('退款', single(['admin']));
await api('login', payer);
const refund = async (reference) =>
  act('payment', {
    ...pay,
    ...(await ap()),
    kind: '退款',
    amount: 10,
    reference,
  });
const stale = await refund('REF-39');
await login('admin');
await act('invoice', {
  ...(await ap()),
  booked: today,
  kind: '发票',
  reference: 'INV-39',
  amount: 15,
});
const staleCase = await find('待我审批', stale.workflow);
await vote('approve', staleCase, {}, 409);
assert.equal((await bill()).paid, 55);
assert.equal(
  (await find('待我审批', stale.workflow)).revision,
  staleCase.revision,
);
await vote('reject', staleCase);
await api('login', payer);
const fresh = await refund('REF-39-B');
await login('admin');
await change('publish', { kind: '退款', revision: 1, enabled: false });
await vote('approve', await find('待我审批', fresh.workflow));
assert.equal((await bill()).paid, 45);
const chain=await api('launch/purchase?po='+po);
assert.equal(chain.paid,45);
assert(chain.receipts.some(r=>r.verdict==='合格') && chain.ledger.some(r=>r.kind==='退款'));
assert(chain.approvals.some(r=>r.kind==='采购' && r.status==='已批准'));
assert(chain.approvals.some(r=>r.kind==='退款' && r.status==='已驳回'));
await login('warehouse');
const low = await act('poCreate', { ...purchase, qty: 2 });
assert.equal((await find('我发起的', low.po)).route.zone, '原料库');
await act('poCancel', { po: low.po, revision: 1, note });
assert.equal((await find('我发起的', low.po)).status, '已撤销');
const internal = await change('submit', {
  kind: '内部申请',
  title: '车间照明检修',
  amount: 0,
});
await login('leader');
await vote('delegate', await find('待我审批', internal.ticket), {
  target: staff.login,
});
assert.equal((await read('待我审批', internal.ticket)).items.length, 0);
await login('admin');
await api('accounts', { ...staff, revision: 1, password: '', enabled: false });
const lost = await find('全部流程', internal.ticket);
await vote('assign', lost, { owner: 'leader', target: 'leader' });
await login('leader');
await vote('reject', await find('待我审批', internal.ticket));
await login('warehouse');
assert.equal((await find('我发起的', internal.ticket)).status, '已驳回');
const resultsForMe='messages?category=result&q='+internal.ticket;
assert.ok((await api(resultsForMe)).items[0].title.includes('已驳回'));
await change('submit', { kind: '费用申请', amount: 88, title: '移动审批验收' });
await login('viewer');
await api('workflow', undefined, 403);
assert.equal((await api(resultsForMe)).matched,0);
console.log(
  'Workflow version, amount, all/any, authority, race, ledger, transfer and revocation passed',
  checks,
);
