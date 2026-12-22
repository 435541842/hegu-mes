import { createServer } from 'node:http';
import { randomUUID } from 'node:crypto';
import assert from 'node:assert/strict';
import { setTimeout as wait } from 'node:timers/promises';
const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5281');
let checks = 0,
  cookie = '';
const received = [];
const mock = createServer(async (req, res) => {
  let body = '';
  for await (const part of req) body += part;
  const m = JSON.parse(body);
  assert.equal(req.url, '/erp');
  assert.equal(
    req.headers.authorization,
    'Bearer ' + JSON.parse(process.env.MES_ERP_TARGETS)[0].token,
  );
  assert.equal(req.headers['idempotency-key'], m.id);
  received.push(m);
  if (received.length === 1) {
    res.writeHead(503);
    res.end();
    return;
  }
  res.setHeader('Content-Type', 'application/json');
  res.end(
    JSON.stringify({
      id: m.id,
      lease: m.lease,
      accepted: true,
      document: 'K-0001',
      qty: Number(m.payload.qty),
    }),
  );
});
await new Promise((resolve) => mock.listen(5297, '127.0.0.1', resolve));
async function api(path, data, status = 200, secret = '') {
  const remote = path.startsWith('open/');
  const response = await fetch(base + '/api/v1/' + path, {
    method: data ? 'POST' : 'GET',
    headers: {
      'X-Mes': '1',
      'Content-Type': 'application/json',
      ...(remote ? { Authorization: 'Bearer ' + secret } : { cookie }),
    },
    body: data ? JSON.stringify(data) : undefined,
  });
  const text = await response.text();
  assert.equal(response.status, status, path + ' ' + text.slice(0, 160));
  if (response.headers.get('set-cookie'))
    cookie = response.headers.get('set-cookie').split(';')[0];
  checks++;
  return JSON.parse(text);
}
const manage = 'integration/clients',
  note = '联调验收';
const login = (login) => api('login', { login });
const act = (name, p, status) =>
  api(
    'actions/' + name,
    { id: randomUUID(), device: 'D01', note, ...p },
    status,
  );
const create = (code, scopes, adapter = '标准 JSON', push = false) =>
  api(manage, {
    action: 'create',
    code,
    adapter,
    push,
    scopes,
    name: '接口 ' + code,
    revision: 0,
    note,
  });
const open =
  (code, secret) =>
  (action, data = {}, s = 200) =>
    api('open/' + code + '/' + action, data, s, secret);
try {
  await login('warehouse');
  await api('integration', null, 403);
  await api(manage, { code: 'NO', action: 'create', revision: 0, note }, 403);
  await login('admin');
  const { today } = await api('state');
  const due = new Date(Date.parse(today) + 86400000 * 10)
    .toISOString()
    .slice(0, 10);
  const { secret } = await create(
    'KING',
    [
      'material',
      'vendor',
      'customer',
      'purchase',
      'sale',
      'work',
      'inventory',
      'purchaseStatus',
    ],
    '金蝶网关',
  );
  const limited = await create('YON', ['material'], '用友网关');
  await create('PUSH', ['purchaseStatus'], '标准 JSON', true);
  const kd = open('KING', secret),
    yy = open('YON', limited.secret);
  const submit = (topic, reference, data, status) =>
    kd('submit', { topic, reference, data }, status);
  const material = {
    FNumber: 'RM37',
    FName: '新米',
    days: 180,
    unit: '袋',
    kind: '主料',
    kg: 10,
  };
  await open('KING', 'BAD')('claim', {}, 403);
  await yy('claim', {}, 403);
  await yy('submit', { topic: 'work', reference: 'W01', data: {} }, 403);
  await yy('submit', {
    topic: 'material',
    reference: 'Y-01',
    data: {
      cInvCode: 'PK37',
      cInvName: '试制包材',
      days: 360,
      unit: '卷',
      kind: '包材',
    },
  });
  await submit('material', 'M01', { ...material, actor: 'admin' }, 422);
  const mat = await submit('material', 'M01', material);
  assert.equal(mat.key, 'RM37');
  assert.deepEqual(
    await submit(
      'material',
      'M01',
      Object.fromEntries(Object.entries(material).reverse()),
    ),
    mat,
  );
  await submit('material', 'M01', { ...material, days: 200 }, 409);
  const supplier = '东南农场',
    customer = '新城区商行';
  await submit('vendor', 'V01', {
    FSupplierId: supplier,
    contact: '张经理',
    phone: '000-0000',
    certificate: 'CERT-37',
    valid: due,
    enabled: true,
    revision: 0,
  });
  await submit('customer', 'C01', {
    FCustId: customer,
    contact: '李经理',
    phone: '000-0000',
    address: '测试路',
    days: 10,
    credit: 200,
    enabled: true,
    revision: 0,
  });
  await act('product', {
    code: 'F37',
    name: '新米脆',
    mode: '手动',
    bom: 'RM37',
    caseKg: 1,
    rates: '0.25',
  });
  const saleBody = {
    FCustId: customer,
    FMaterialId: 'F37',
    FQty: 4,
    FDeliveryDate: due,
    version: 1,
  };
  await submit('sale', 'S01', saleBody, 409);
  await act('salesPrice', {
    customer,
    product: 'F37',
    price: 15,
    valid: due,
    version: 0,
  });
  const { sale } = await submit('sale', 'S01', saleBody);
  const { wo } = await submit('work', 'W01', {
    FMaterialId: 'F37',
    line: 1,
    FDate: today,
    FQty: 4,
    sale,
  });
  assert(wo.startsWith('MO-'));
  const poData = {
    FMaterialId: 'RM37',
    FSupplierId: supplier,
    FQty: 10,
    zone: '原料库',
    FDeliveryDate: due,
    price: 2.4,
  };
  const replies = await Promise.all(
    Array.from({ length: 6 }, () => submit('purchase', 'P01', poData)),
  );
  const { po, status } = replies[0];
  assert.equal(status, '待审批');
  assert(replies.every((r) => r.po === po));
  await act('poApprove', { po, revision: 1 });
  const two = await Promise.all([kd('claim'), kd('claim')]);
  const m = two.find((v) => v.id);
  assert.equal(two.filter((v) => v.id).length, 1);
  assert.equal(m.payload.po, po);
  const ack = {
    id: m.id,
    lease: m.lease,
    accepted: true,
    document: 'ERP-A1',
    qty: 9,
  };
  assert.equal((await kd('ack', ack)).status, '有差异');
  assert.equal((await kd('ack', ack)).status, '有差异');
  await kd('ack', { ...ack, qty: 10 }, 409);
  const board = await api('integration?client=KING');
  assert.equal(board.exceptions, 1);
  assert.equal(board.received, 6);
  assert(!JSON.stringify(board).includes(secret));
  assert(!JSON.stringify(board).includes(m.lease));
  const retry = { id: m.id, revision: board.messages[0].revision, note };
  await api('integration/retry', retry);
  await api('integration/retry', retry, 409);
  const next = await kd('claim');
  assert.equal(next.id, m.id);
  assert.notEqual(next.lease, m.lease);
  await kd('ack', ack, 409);
  assert.equal(
    (await kd('ack', { ...ack, lease: next.lease, qty: 10 })).status,
    '已对账',
  );
  await act('poReceive', { po, revision: 2, qty: 3, made: today });
  const incoming = await kd('claim');
  assert.equal(incoming.payload.material, 'RM37');
  assert.equal(+incoming.payload.qty, 3);
  assert.equal(
    (
      await kd('ack', {
        id: incoming.id,
        lease: incoming.lease,
        accepted: false,
        error: '等待网关',
      })
    ).status,
    '待重试',
  );
  assert.deepEqual(await kd('claim'), {});
  const change = { code: 'KING', action: 'rotate', revision: 1, note };
  const rotated = await api(manage, change);
  await kd('claim', {}, 403);
  const renewed = open('KING', rotated.secret);
  await renewed('submit', {
    topic: 'purchase',
    reference: 'P01',
    data: poData,
  });
  await api(manage, { ...change, action: 'disable', revision: 2 });
  await renewed('claim', {}, 403);
  await api(manage, { ...change, action: 'enable', revision: 3 });
  for (let i = 0; i < 48 && received.length < 2; i++) await wait(400);
  assert.equal(received.length, 2);
  assert.equal(received[0].id, received[1].id);
  assert.notEqual(received[0].lease, received[1].lease);
  await wait(250);
  const push = await api('integration?client=PUSH');
  assert.equal(push.matched, 1);
  assert.equal(push.messages[0].attempts_total, 2);
  // Two independent approvals must never reconcile to one ERP document.
  const race = await create('RACE', ['purchaseStatus']);
  const raceApi = open('RACE', race.secret);
  for (const reference of ['PO-A', 'PO-B']) {
    const item = await renewed('submit', {
      topic: 'purchase',
      reference,
      data: poData,
    });
    await act('poApprove', { po: item.po, revision: 1 });
  }
  const assigned = await Promise.all([raceApi('claim'), raceApi('claim')]);
  assert.notEqual(assigned[0].id, assigned[1].id);
  const confirmations = await Promise.all(
    assigned.map(({ id, lease }) =>
      raceApi('ack', {
        id,
        lease,
        accepted: true,
        document: 'COMMON-01',
        qty: 10,
      }),
    ),
  );
  assert.deepEqual(
    confirmations.map((x) => x.status).sort(),
    ['已对账', '有差异'].sort(),
  );
  await login('viewer');
  const limitedView = await api('integration');
  assert.equal(limitedView.logs.length, 0);
  assert.equal(limitedView.messages[0].payload, null);
  await api('integration/retry', retry, 403);
  console.log(
    'ERP exchange, adapters, scoped tokens, retry, duplicate races, mismatch and reconciliation passed',
    checks,
  );
} finally {
  mock.closeAllConnections();
  mock.close();
}
