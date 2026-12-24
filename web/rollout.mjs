import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { readFileSync } from 'node:fs';
import { randomUUID } from 'node:crypto';
const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5402');
const log = process.argv[2];
assert(log.startsWith(process.cwd() + '/.local/pilot-'));
const schema = readFileSync(log, 'utf8').match(
  /^MES_TEST_SCHEMA=(test_[0-9a-f]{32})$/m,
)?.[1];
assert.match(schema, /^test_[0-9a-f]{32}$/);
const sql = (statement) =>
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
      'set search_path=' + schema + '; ' + statement,
    ],
    { stdio: ['ignore', 'pipe', 'pipe'] },
  )
    .toString()
    .trim();
let checks = 0;
function client(terminal = randomUUID()) {
  const cookies = new Map();
  async function api(
    path,
    body,
    expected = 200,
    headers = {},
    reason = /未放线或已回退/,
  ) {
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
    if (
      ['actions/start', 'actions/feed', 'actions/sync'].includes(path) &&
      expected === 409
    )
      assert.match(JSON.parse(text).error, reason);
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
import { photo } from '../tests/inspection-photo.mjs';
import { produceTrial } from '../tests/trial.mjs';
import { exerciseRisks } from './rolloutRisk.mjs';
import { chromium } from './browser.mjs';
import { writeFileSync } from 'node:fs';
const admin = client(),
  peer = client(),
  qa = client(),
  station = client();
await admin.login('admin');
const account = { login: 'review.73', password: randomUUID() + '!Aa1' };
await admin.api('accounts', {
  ...account,
  fullName: '灰度复核员',
  roleKey: 'admin',
  enabled: true,
  emergency: false,
  note: '隔离演练',
});
await peer.login(account.login, account.password);
await qa.login('qc');
await station.login('admin');
const read = () => admin.api('launch');
const initial = await read();
assert(initial.demo && initial.facts.limit === 1 && initial.rollout.enforced);
const evidence = '灰度放线演练单 LAB-73';
const write = async (who, item, decision, extra = {}, status = 200) =>
  who.api(
    'launch',
    {
      id: randomUUID(),
      revision: (await read()).revision,
      item,
      decision,
      evidence,
      ...extra,
    },
    status,
  );
const step = (who, action, wave, lines, status = 200, batch = '', more = {}) =>
  write(
    who,
    '灰度投产',
    ['建批', '放线'].includes(action)
      ? '通过'
      : ['审批', '验收', '恢复'].includes(action)
        ? '签核'
        : '撤回',
    { rollout: { action, wave, lines, batch }, ...more },
    status,
  );
await write(admin, '试点产线', '通过', { line: 1 });
for (const item of initial.items) await write(admin, item, '通过');
await write(peer, '单线试点', '签核');
await write(admin, '试点运行复盘', '通过');
await write(peer, '整体验收', '签核');
await step(admin, '建批', 0, [9], 409);
const assessment = (await read()).facts.assessment.token;
await write(admin, '扩线准入', '通过', { assessment });
await write(peer, '扩线准入', '签核', { assessment });
await step(admin, '建批', 0, [1], 422);
await step(admin, '建批', 0, [9, 9], 422);
await step(admin, '建批', 0, [99], 422);
const prior = (await read()).revision;
const op = { id: randomUUID(), revision: prior };
const proposed = await step(admin, '建批', 0, [9, 10], 200, '', op);
assert.deepEqual(await step(admin, '建批', 0, [9, 10], 200, '', op), proposed);
await step(admin, '建批', 0, [9], 409, '', op);
await step(admin, '审批', 1, [9, 10], 403);
await step(peer, '审批', 1, [9, 10]);
await admin.act('material', {
  code: 'RM71',
  name: '灰度试运行物料',
  kind: '主料',
  unit: '袋',
  days: 90,
});
await admin.act('product', {
  code: 'P73',
  name: '灰度试运行成品',
  bom: 'RM71',
  mode: '手动',
});
const order = async (line) => ({
  wo: (await admin.act('order', { line, product: 'P73', qty: 10 })).wo,
});
const a = await order(9),
  b = await order(10),
  c = await order(11);
await admin.act('start', a, 409);
await step(admin, '放线', 1, [9]);
await admin.act('start', b, 409);
await admin.act('start', c, 409);
await step(peer, '验收', 1, [9], 409);
await step(admin, '建批', 0, [11], 409);
const { code } = await admin.api('terminal', {
  mode: 'enroll',
  target: 'D01',
  line: 9,
  note: evidence,
});
await station.api('terminal', { mode: 'activate', code });
const batch = await produceTrial(admin, station, qa, a.wo, async (code) =>
  step(peer, '验收', 1, [9], 409, code),
);
await step(admin, '验收', 1, [9], 403, batch);
await step(peer, '验收', 1, [9], 409, '错误批号');
await step(peer, '验收', 1, [9], 200, batch);
await step(admin, '放线', 1, [10]);
// Advance to a new shift in this disposable test schema. No changes to the system clock.
sql(`insert into shift_schedules(effective,morning,evening,edited_by)
select t::date,case when t::time<time '12:00' then t::time else time '08:00' end,
case when t::time>=time '12:00' then t::time else time '20:00' end,'test'
from (select clock_timestamp() at time zone 'Asia/Shanghai' t) s
on conflict(effective) do update set morning=excluded.morning, evening=excluded.evening`);
const paused = await read();
await admin.api('operations/alerts/scan', {});
const pauseAlerts = (await admin.api('operations/alerts?rollout=true')).rows;
assert(
  pauseAlerts.some(
    (r) => r.risk.line === 10 && r.risk.kind === 'paused' && r.active,
  ),
);
assert(!pauseAlerts.some((r) => r.risk.line === 9 && r.risk.kind === 'paused'));
assert.equal(paused.rollout.admission, 0);
assert.deepEqual(paused.rollout.allowed, [9]);
assert.equal(paused.rollout.plan.rows[1].status, '观察暂停');
await admin.api(
  'actions/start',
  { ...b, id: randomUUID(), device: 'D01', terminal: admin.terminal },
  409,
  {},
  /观察暂停/,
);
await admin.act('start', await order(9));
await step(peer, '验收', 1, [10], 409);
await step(peer, '恢复', 1, [10], 409);
await write(admin, '扩线准入', '撤回');
const renewed = { assessment: (await read()).facts.assessment.token };
await write(admin, '扩线准入', '通过', renewed);
await write(peer, '扩线准入', '签核', renewed);
assert.deepEqual((await read()).rollout.allowed, [9]);
await step(admin, '恢复', 1, [10], 403);
await step(peer, '恢复', 1, [10]);
const live = await read();
assert.deepEqual(live.rollout.allowed, [9, 10]);
assert.equal(live.rollout.plan.rows[0].batch, batch);
const riskTest = await exerciseRisks({
  admin,
  peer,
  qa,
  client,
  sql,
  read,
  schema,
});
if (process.env.BROWSER_TEST === '1') await browserTest();
else {
  await riskTest.close();
  await step(admin, '回退', 1, [10]);
}
await admin.act('start', b, 409);
assert.deepEqual((await read()).rollout.allowed, [9]);
await step(admin, '放线', 1, [10], 409);
await step(admin, '建批', 0, [10, 11]);
await step(peer, '审批', 2, [10, 11]);
await step(admin, '放线', 2, [10]);
await step(admin, '放线', 2, [11]);
const { batch: inProgress } = await admin.act('start', b);
const offline = client();
await offline.login('admin');
const issued = await admin.api('terminal', {
  mode: 'enroll',
  target: 'D01',
  line: 10,
  note: evidence,
});
await offline.api('terminal', { mode: 'activate', code: issued.code });
const lot = 'LAB-73-M';
await admin.act('receive', {
  material: 'RM71',
  qty: 4,
  lot,
  supplier: '隔离测试',
  made: (await admin.state()).today,
});
await qa.act('inspect', {
  batch: inProgress,
  kind: '清场',
  passed: true,
  photo,
});
await admin.act('issue', { batch: inProgress, lot, qty: 4, target: 'D01' });
const feeding = { batch: inProgress, lot, qty: 1 };
const { id: grant } = await offline.act('reserve', feeding);
const receipt = { ...feeding, id: randomUUID() };
await offline.act('feed', receipt);
await write(admin, '扩线准入', '撤回');
await step(admin, '建批', 0, [12], 409);
await step(admin, '整批回退', 2, [10], 409);
await step(admin, '整批回退', 2, [10, 11]);
await admin.api('operations/alerts/scan', {});
const held = (await admin.api('operations/alerts?rollout=true')).rows;
assert(
  held.some(
    (r) =>
      r.risk.kind === 'settle' &&
      r.risk.wave === 2 &&
      r.risk.line === 10 &&
      r.severity === '严重' &&
      r.active,
  ),
);
await admin.act('start', c, 409);
await offline.act('feed', receipt);
await offline.act('feed', feeding, 409);
await offline.act(
  'sync',
  { ...feeding, grant, occurred: new Date().toISOString() },
  409,
);
await admin.act('reconcile', {
  batch: inProgress,
  grant,
  qty: 0,
  note: '回退后核账未耗用',
});
const end = await read();
assert.deepEqual(end.rollout.allowed, [9]);
assert(
  end.history[0].snapshot.affected.some(
    (r) => r.running === 1 && r.offline === 1,
  ),
);
assert.equal(end.facts.lines.find((l) => l.id === 10).offline, 0);
assert(end.history[0].snapshot.command.action === '整批回退');
await step(admin, '整批回退', 1, [9]);
assert.deepEqual((await read()).rollout.allowed, []);
writeFileSync(
  '.local/rollout.json',
  JSON.stringify(
    {
      release: end.release,
      demo: true,
      pilot: 1,
      waves: 2,
      independent: true,
      reconciled: true,
      shiftPause: true,
      renewed: true,
      accepted: 9,
      partialRollback: 10,
      waveRollback: [10, 11],
      remaining: [9],
      final: [],
      checks,
    },
    null,
    2,
  ),
);
console.log(
  '灰度两批、独立审批、逐线生产验收、自审拒绝、回退与重批验证通过',
  checks,
);

async function browserTest() {
  const browser = await chromium.launch({
    executablePath:
      process.env.CHROME ||
      '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
  });
  const errors = [];
  try {
    const p = await browser.newPage({ viewport: { width: 1440, height: 980 } });
    p.setDefaultTimeout(12000);
    p.on('pageerror', (e) => errors.push(e.message));
    const button = (root, name) =>
      root.getByRole('button', { name, exact: true });
    assert.equal(
      (
        await p.request.post(base + '/api/v1/login', {
          headers: { 'X-Mes': '1' },
          data: { login: 'admin' },
        })
      ).status(),
      200,
    );
    await p.goto(base + '/#config');
    const search = p.getByLabel('搜索功能');
    await search.fill('上线验收');
    await search.press('Enter');
    await button(p.locator('.launch'), '灰度复盘').click();
    const review = p.getByRole('region', { name: '灰度风险复盘' });
    await review.getByLabel('风险类型').selectOption('andon');
    await button(review, '查询复盘').click();
    await review.getByText(/同单复发.*二级升级/).waitFor();
    await p.screenshot({ path: '.local/v75-review.png', fullPage: true });
    const file = p.waitForEvent('download');
    await button(review, '导出复盘表').click();
    await (await file).saveAs('.local/v75-review.xlsx');
    await p.setViewportSize({ width: 390, height: 844 });
    assert(
      await p.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth + 1,
      ),
    );
    const caption = await review.locator('small').first().boundingBox();
    const filters = await review.locator('form').boundingBox();
    assert(caption.y + caption.height <= filters.y, '复盘标题遮挡筛选区');
    await p.screenshot({ path: '.local/v75-mobile.png', fullPage: true });
    await p.setViewportSize({ width: 1440, height: 980 });
    await review
      .getByRole('button', { name: '查看工单 #' + riskTest.id + ' ↗' })
      .first()
      .click();
    const desk = p.locator('.ops51');

    const trace = desk.getByRole('region', { name: '灰度通知记录' });
    await trace.getByText('二级升级', { exact: true }).waitFor();
    await p.screenshot({ path: '.local/v74-risk.png', fullPage: true });
    await p.setViewportSize({ width: 390, height: 844 });
    assert(
      await p.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth + 1,
      ),
    );
    await p.screenshot({ path: '.local/v74-mobile.png', fullPage: true });
    await p.setViewportSize({ width: 1440, height: 980 });
    await button(p.locator('.launch'), '灰度投产').click();
    const panel = p.getByRole('region', { name: '多产线灰度投产' });
    await panel.getByText('已核对批号 ' + batch).waitFor();
    await p.screenshot({ path: '.local/v73-lines.png', fullPage: true });
    const waitFile = p.waitForEvent('download');
    await button(panel, '导出推广清单').click();
    await (await waitFile).saveAs('.local/v73-lines.xlsx');
    await p.setViewportSize({ width: 390, height: 844 });
    assert(
      await p.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth + 1,
      ),
    );
    const exportBox = await button(panel, '导出推广清单').boundingBox();
    const summaryBox = await panel.locator('.summary').boundingBox();
    assert(
      exportBox.y + exportBox.height <= summaryBox.y,
      '导出按钮遮挡产线统计',
    );
    await p.screenshot({ path: '.local/v73-mobile.png', fullPage: true });
    await riskTest.close();
    const observing = panel.locator('.lane').filter({ hasText: '观察中' });
    await button(observing, '回退此线').click();
    await panel.getByLabel('推广依据').fill('设备停机现场处置 LAB73');
    await button(panel, '确认回退').click();
    await panel.getByText('已回退', { exact: true }).waitFor();
    assert.deepEqual(errors, []);
  } finally {
    await browser.close();
  }
}
