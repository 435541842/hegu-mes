import assert from 'node:assert/strict';
const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5281');
let cookie = '',
  checks = 0;
async function call(path, data, status = 200) {
  const r = await fetch(base + '/api/v1/' + path, {
    method: 'POST',
    headers: { 'X-Mes': '1', 'Content-Type': 'application/json', cookie },
    body: JSON.stringify(data),
  });
  const text = await r.text();
  assert.equal(r.status, status, path + ' ' + text.slice(0, 300));
  if (r.headers.has('set-cookie'))
    cookie = r.headers.get('set-cookie').split(';')[0];
  checks++;
  return JSON.parse(text);
}
const ask = (question, more = {}, status = 200) =>
  call('decisions', { question, ...more }, status);
const login = (login) => call('login', { login });
await login('admin');
const report = await ask('经营周报');
const find = (key) => report.sections.find((x) => x.key === key);
assert.equal(report.sections.length, 5);
assert.equal(report.series.length, 7);
assert.equal(report.series[4].boxes, 1320);
assert.equal(report.series[4].pending, 210);
assert.equal(report.series[4].rate, 50);
assert.equal(report.series[4].downtime, 45);
assert.equal(report.series[0].rate, null);
assert.equal(find('quality').value, '50%');
const item = find('stock').rows.find((x) => x.name.includes('DX38'));
assert.match(item.basis, /可用 10 袋/);
assert.deepEqual(item.weeks, [35, 40, 45, 50, 55, 60, 65, 70]);
assert.equal(item.forecast.lastError, 5);
assert.equal(item.forecast.estimate, 70);
assert.equal(
  find('equipment').rows.find((x) => x.name.includes('OV-30')).forecast
    .estimate,
  1,
);
assert.ok(
  find('cost').rows.some(
    (x) => x.name.includes('DX38-C') && x.value.includes('+500.00'),
  ),
);
const line = await ask('近7天1号线产量如何');
assert.equal(line.intent.line, 1);
assert.equal(line.sections.length, 1);
assert.equal(line.sections[0].rows.length, 1);
assert.equal((await ask('昨天质量如何')).series.length, 1);
assert.equal((await ask('今天生产情况')).hi, report.today);
assert.equal(
  (await ask('经营报告', { line: 2 })).sections.some((x) => x.key === 'stock'),
  false,
);
for (const q of [
  '库存帮我下单',
  'select * from users',
  '近31天产量',
  '999号线质量',
  '天气',
  '1号线库存',
  '上月成本',
  '近2天和3天产量',
  'a'.repeat(121),
])
  await ask(q, {}, 422);
await login('leader');
const limited = await ask('经营报告');
assert(!limited.allowed.includes('cost'));
assert(!JSON.stringify(limited).includes('OV-COST'));
await ask('成本', {}, 403);
await login('viewer');
await ask('设备故障风险');
await login('warehouse');
await ask('经营报告', {}, 403);
console.log(
  'Decision report, local validation, stock exclusions, trends, cost, and permissions passed',
  checks,
);
