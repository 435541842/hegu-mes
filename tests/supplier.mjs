import assert from 'node:assert/strict'
import { randomUUID } from 'node:crypto'
const base = process.env.BASE
assert.equal(base, 'http://127.0.0.1:5281')
let cookie = '',
  checks = 0
async function api(path, body, expected = 200) {
  const res = await fetch(base + '/api/v1/' + path, {
    method: body ? 'POST' : 'GET',
    headers: {
      Cookie: cookie,
      'Content-Type': 'application/json',
      'X-Mes': '1',
    },
    body: JSON.stringify(body),
  })
  const text = await res.text()
  if (expected === 'race') return res.status
  assert.equal(res.status, expected, path + ' ' + text.slice(0, 300))
  if (res.headers.has('set-cookie'))
    cookie = res.headers.get('set-cookie').split(';')[0]
  checks++
  return text ? JSON.parse(text) : {}
}
const login = (login) => api('login', { login })
const act = (name, p, status) =>
  api(
    'actions/' + name,
    { device: 'D01', terminal: 'test-a', id: randomUUID(), ...p },
    status,
  )
await login('admin')
const made = (await api('state')).today
const lot = 'V16-RETURN'
const supplier = '丰谷原料'
await act('receive', {
  lot,
  material: 'RM01',
  made,
  zone: '冷库',
  supplier,
  qty: 10,
})
const read = async (kind, q, tab = '') =>
  (await api('catalog?' + new URLSearchParams({ kind, q, tab, page: '0' })))
    .items
const current = async () =>
  (await read('lots', lot)).find((x) => x.code === lot)
const ship = {
  lot,
  mode: '换货',
  qty: 4.125,
  revision: 1,
  slip: 'TH-0616',
  note: '外袋规格不符',
}
const back = (args, status) =>
  act('supplierReturn', { ...ship, ...args }, status)
const ledger = async (code) => (await api('lot-ledger?lot=' + code)).balance
await back({ qty: 0 }, 422)
await back({ qty: 10.001 }, 422)
await back({ qty: 0.0001 }, 422)
await back({ note: ' ' }, 422)
await back({ mode: '退库' }, 422)
await back({ revision: 2 }, 409)
await act('freeze', { lot, value: true, note: '待查' })
await back({ revision: 2 }, 422)
await act('freeze', { lot, value: false, note: '复核' })
const count = await act('count', { lot, qty: 9, revision: 3, note: '复点' })
await back({ revision: 3 }, 422)
await act('review', {
  lot,
  count: count.id,
  decision: '驳回',
  note: '现场复点相符',
})
await login('qc')
await back({ revision: 3 }, 403)
await login('warehouse')
const request = { id: randomUUID(), revision: 3 }
const receipt = await back(request)
assert.deepEqual(await back(request), receipt)
assert.equal(receipt.onHand, 5.875)
await back({ ...request, qty: 2 }, 409)
await back({ revision: 4 }, 409)
const info = await ledger(lot)
assert.equal(info.supplierReturned, 4.125)
assert.equal(info.difference, 0)
assert.deepEqual(info.issues, [])
const entry = async () => (await read('supplierReturns', ship.slip))[0]
assert.equal((await entry()).remaining, 4.125)
const arrive = (args, status) =>
  act(
    'replacement',
    { returnId: receipt.id, slip: 'DH-01', qty: 1.125, made, ...args },
    status,
  )
await arrive({ made: '1999-01-01' }, 422)
await arrive({ made: '2999-01-01' }, 422)
await arrive({ material: 'RM02' }, 422)
await arrive({ qty: 5 }, 422)
const key = { id: randomUUID() }
const first = await arrive(key)
assert.deepEqual(await arrive(key), first)
assert.equal(first.remaining, 3)
await arrive({}, 409)
assert.equal((await entry()).arrived, 1.125)
const result = await read('lots', first.lot)
assert.equal(result.length, 1)
assert.equal(result[0].frozen, true)
assert.equal(result[0].supplier, supplier)
assert.equal(result[0].zone, '冷库')
assert.equal(result[0].material, 'RM01')
assert.equal(result[0].qty, 1.125)
assert.deepEqual((await ledger(first.lot)).issues, [])
assert.equal((await read('supplierReturns', first.lot))[0].id, receipt.id)
assert.equal(
  (await api('trace/' + first.lot)).events[0].original_id,
  receipt.id,
)
const forward = await api('trace/' + lot)
assert.equal(
  forward.supplierLinks.find((x) => x.delivery === 'DH-01').replacement,
  first.lot,
)
assert.equal(forward.lots.length, 1)
assert.equal((await api('trace/' + first.lot)).supplierLinks[0].lot, lot)
await act('freeze', { lot: first.lot, value: false, note: '越权' }, 403)
assert.deepEqual(
  (
    await Promise.all(
      ['DH-02', 'DH-03'].map((slip) => arrive({ slip, qty: 3 }, 'race')),
    )
  ).sort(),
  [200, 409],
)
assert.equal((await entry()).remaining, 0)
assert.equal((await read('supplierReturns', ship.slip, '待到货')).length, 0)
assert.equal((await read('replacements', receipt.id)).length, 2)
assert.deepEqual(
  (
    await Promise.all(
      ['TH-02', 'TH-03'].map((slip) =>
        back({ slip, revision: 4, qty: 5.875, mode: '退货' }, 'race'),
      ),
    )
  ).sort(),
  [200, 409],
)
assert.equal((await current()).qty, 0)
const pure = (await read('supplierReturns', lot)).find((x) => x.mode === '退货')
await arrive({ returnId: pure.id }, 422)
assert.equal((await ledger(lot)).supplierReturned, 10)
assert.deepEqual((await ledger(lot)).issues, [])
await login('qc')
await arrive({}, 403)
await act('freeze', { lot: first.lot, value: false, note: '验收通过' })
assert.equal((await ledger(first.lot)).frozen, false)
console.log(
  'Supplier returns and replacements passed',
  checks,
  'HTTP checks + four concurrent writes',
)
