import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5281');
let cookie = '',
  checks = 0;
async function api(path, body, expected = 200, token = '') {
  const res = await fetch(base + '/api/v1/' + path, {
    method: body ? 'POST' : 'GET',
    headers: {
      'Content-Type': 'application/json',
      'X-Mes': '1',
      ...(token ? { Authorization: 'Bearer ' + token } : { cookie }),
    },
    body: JSON.stringify(body),
  });
  const text = await res.text();
  checks++;
  if (expected === 'race') return res.status;
  assert.equal(res.status, expected, path + ' ' + text.slice(0, 230));
  if (res.headers.has('set-cookie'))
    cookie = res.headers.get('set-cookie').split(';')[0];
  return text ? JSON.parse(text) : {};
}
const login = (login) => api('login', { login });
const note = '专项模拟验收',
  factory = 'MAIN',
  code = 'LAB-79';
const key = { industry: 'cosmetics', stage: '半成品', item: 'SIM-79' };
const standard = (action, revision, extra = {}, status) =>
  api(
    'lab/standards',
    { ...key, id: randomUUID(), factory, action, revision, note, ...extra },
    status,
  );
const point = {
  category: '理化',
  name: '模拟指标',
  method: '企业测试方法',
  unit: '分',
  low: '0',
  high: '10',
  expected: '',
  day: 0,
  blocking: true,
};
const visual = {
  category: '微生物',
  name: '外部报告结论',
  method: '报告核对',
  unit: '',
  low: '',
  high: '',
  expected: '符合',
  day: 0,
  blocking: true,
};
const later = {
  ...visual,
  category: '稳定性',
  name: '外观',
  day: 7,
  blocking: false,
};
const draft = {
  basis: '演练标准 79',
  keepDays: 10,
  points: [point, visual, later],
};
const sample = (action, revision, extra = {}, status) =>
  api(
    'lab/samples',
    { id: randomUUID(), code, factory, action, revision, note, ...extra },
    status,
  );
const detail = async () =>
  (await api('lab/standards?' + new URLSearchParams(key))).detail;
const read = async () => (await api('lab/samples?code=' + code)).current;
await login('admin');
const start = await api('state');
await standard('提交', 0, { ...draft, factory: 'EAST' }, 403);
await standard('提交', 0, { ...draft, industry: 'unknown' }, 422);
await standard('提交', 0, { ...draft, points: [point, point] }, 422);
await standard('提交', 0, { ...draft, keepDays: 2 }, 422);
await standard(
  '提交',
  0,
  { ...draft, points: [{ ...point, blocking: false }] },
  422,
);
await standard('提交', 0, { ...draft, points: [{ ...point, low: '11' }] }, 422);
const proposal = { ...draft, id: randomUUID() };
await standard('提交', 0, proposal);
await standard('提交', 0, proposal);
await standard('发布', 1, {}, 403);
assert.equal((await detail()).live, null);
await login('viewer');
await standard('发布', 1, {}, 403);
await login('qc');
await standard('发布', 1);
assert.equal((await detail()).live.version, 1);
await login('admin');
for (const industry of ['food', 'household']) {
  await standard('提交', 0, { ...draft, industry });
  await standard('撤销', 1, { industry });
}
const published = (await api('lab/samples')).standards[0];
const entry = {
  line: 12,
  publication: published.operation,
  lot: 'SIM-LOT-79',
  location: 'A-01',
  quantity: '2.5',
  unit: '份',
};
await sample('登记', 0, { ...entry, factory: 'EAST' }, 403);
await sample('登记', 0, { ...entry, quantity: '0' }, 422);
await sample('登记', 0, entry);
await sample('登记', 0, entry, 409);
await standard('提交', 2, { ...draft, keepDays: 30 });
await login('qc');
await standard('发布', 3);
await sample('登记', 0, { ...entry, code: 'OLD-79' }, 409);
assert.equal((await read()).version, 1);
const measure = { point: 1, value: '10.000001', evidence: 'TEST-01' };
await sample('检验', 1, { ...measure, value: '1e-3' }, 422);
await sample('检验', 1, { point: 3, value: '符合', evidence: 'TEST-03' }, 409);
await sample('模拟放行', 1, {}, 409);
assert.deepEqual(
  (
    await Promise.all([1, 2].map(() => sample('检验', 1, measure, 'race')))
  ).sort(),
  [200, 409],
);
assert.equal((await read()).phase, '隔离');
await sample('复测', 2, { ...measure, value: '10' }, 422);
const retest = {
  ...measure,
  id: randomUUID(),
  value: '10',
  evidence: 'TEST-02',
};
await sample('复测', 2, retest);
await sample('复测', 2, retest);
await sample('复测', 2, { ...retest, value: '9' }, 409);
await sample('检验', 3, { point: 2, value: '符合', evidence: 'TEST-03' });
await sample('复核', 4, {}, 403);
await login('leader');
await sample('复核', 4);
await sample('模拟放行', 5, {}, 403);
await login('admin');
await sample('模拟放行', 5);
await sample('处置', 6, {}, 409);
const current = await read();
assert.equal(current.phase, '模拟放行');
assert.equal(current.events.length, 6);
assert.equal(current.events[4].reading.passed, false);
assert.equal(current.protocol.keepDays, 10);
assert.equal(
  Date.parse(current.due) - Date.parse(current.created),
  7 * 86400000,
);
assert.equal(
  (await api('lab/samples?code=' + code + '&before=3')).current.events.length,
  2,
);
assert.equal((await api('lab/samples?filter=到期检验')).rows.length, 0);
const second = (await api('lab/samples')).standards[0];
const other = { ...entry, code: 'LAB-UI', publication: second.operation };
await sample('登记', 0, other);
await sample('登记', 0, { ...other, code: 'LAB-REJECT' });
await sample('检验', 1, { code: 'LAB-REJECT', ...measure });
await login('qc');
await sample('拒绝', 2, { code: 'LAB-REJECT' });
await sample(
  '检验',
  3,
  { code: 'LAB-REJECT', point: 2, value: '符合', evidence: '报告3' },
  409,
);
await login('admin');
await standard('提交', 4, { retire: true });
await login('qc');
await standard('发布', 5);
await sample('登记', 0, { ...other, code: 'STOPPED' }, 409);
await login('viewer');
await sample('检验', 1, { code: 'LAB-UI', ...measure }, 403);
await login('worker');
await api('lab/samples', undefined, 403);
await login('admin');
const end = await api('state');
assert.deepEqual(end.batches, start.batches);
assert.equal((await api('industry')).production.code, 'food');
console.log(
  '行业质检通过',
  checks,
  '次请求，覆盖标准审批、版本、超限复测、独立判定、时间点、停用、幂等及正式批次隔离',
);
