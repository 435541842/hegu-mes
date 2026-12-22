import assert from 'node:assert/strict';
export async function subscribe(api, scopes) {
  const base = process.env.BASE;
  assert.equal(base, 'http://127.0.0.1:5281');
  const code = scopes[0] === 'finance' ? 'COST' : 'PLANT';
  const { secret } = await api('integration/clients', {
    code,
    name: '业务回传验收',
    scopes,
    adapter: '标准 JSON',
    push: false,
    action: 'create',
    revision: 0,
    note: '回传核对',
  });
  async function post(action, data) {
    const r = await fetch(base + '/api/v1/open/' + code + '/' + action, {
      method: 'POST',
      headers: {
        'X-Mes': '1',
        'Content-Type': 'application/json',
        Authorization: 'Bearer ' + secret,
      },
      body: JSON.stringify(data),
    });
    assert.equal(r.status, 200);
    return r.json();
  }
  return async () => {
    const topics = new Set(),
      vouchers = new Map();
    for (let n = 0; n < 100; n++) {
      const msg = await post('claim', {});
      if (!msg.id) break;
      const { topic, id, lease, payload: p } = msg;
      topics.add(topic);
      const ack = { id, lease, accepted: true, document: 'ERP-' + n };
      if (topic === 'finance') {
        assert(p.lines.length > 0);
        assert.equal(p.currency, 'CNY');
        if (p.kind === '反结')
          assert.equal(vouchers.get(p.reversalOf), p.amount);
        else vouchers.set(p.voucher, p.amount);
        assert.deepEqual(await post('claim', {}), {});
        ack.amount = Number(p.amount);
        ack.currency = p.currency;
      } else {
        assert(p.batch && p.wo && p.product && Number(p.qty) > 0);
        if (topic === 'inventory') assert(p.material && p.lot);
        if (topic === 'delivery') assert(p.slip && p.customer);
        ack.qty = Number(p.qty);
      }
      assert.equal((await post('ack', ack)).status, '已对账');
    }
    assert.deepEqual([...topics].sort(), [...scopes].sort());
    const board = await api('integration?client=' + code);
    assert.equal(board.pending, 0);
    assert.equal(board.exceptions, 0);
    assert(board.matched >= scopes.length);
    console.log('ERP outbound verified', code, board.matched);
  };
}
