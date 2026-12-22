import { chromium } from './browser.mjs';
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import { setTimeout as pause } from 'node:timers/promises';

const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5395');
const log = process.argv[2];
assert(log.startsWith(process.cwd() + '/.local/sop-'));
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
    cookies,
    terminal,
    act,
    state: () => api('state'),
    login: (login, password, status) =>
      api('login', { login, password }, status),
  };
}
const admin = client(),
  leader = client(),
  worker = client(),
  viewer = client(),
  warehouse = client(),
  qc = client();
import { photo } from '../tests/inspection-photo.mjs';
for (const [c, k] of [
  [admin, 'admin'],
  [leader, 'leader'],
  [worker, 'worker'],
  [viewer, 'viewer'],
  [qc, 'qc'],
])
  await c.login(k);
const line = 12,
  device = 'D01',
  product = 'P001',
  station = '投料岗',
  note = '首批试行';
const write = (c, action, p = {}, status = 200) =>
  c.api('sop', { id: randomUUID(), action, line, note, ...p }, status);
const read = (c = admin, suffix = '', status = 200) =>
  c.api('sop' + suffix, undefined, status);
const draft = {
  station,
  product,
  process: '投料',
  title: '薯片投料与称量复核',
  steps: ['核对清场记录和物料批号', '核对称量结果并记录偏差'],
  firstPiece: true,
  mime: 'image/jpeg',
  media: photo,
};
await write(worker, 'save', draft, 403);
await write(leader, 'save', { ...draft, station: 'BAD' }, 422);
await write(leader, 'save', { ...draft, mime: 'video/mp4' }, 422);
const { doc } = await write(leader, 'save', draft);
await read(worker, '?doc=' + doc, 403);
const submit = { doc, revision: 1, id: randomUUID() };
assert.deepEqual(
  await write(leader, 'submit', submit),
  await write(leader, 'submit', submit),
);
await write(leader, 'approve', { doc, revision: 2 }, 403);
await write(qc, 'approve', { doc, revision: 1 }, 409);
await write(qc, 'approve', { doc, revision: 2 });
assert.equal(
  (await read(worker, '?doc=' + doc)).document.media.replace(/\s/g, ''),
  photo,
);
const order = async (l) =>
  (await admin.act('order', { product, line: l, qty: 50 })).wo;
const wo = await order(line);
const { batch } = await admin.act('start', { wo });
const current = () => read(worker, '?batch=' + batch + '&device=D01');
assert.equal((await current()).work[0].doc, doc);
const lot = 'L-RM01',
  feed = { batch, lot, qty: 1 };
await admin.act('issue', { ...feed, target: device, qty: 4 });
await admin.act('inspect', { batch, kind: '清场', passed: true, photo });
await worker.act('feed', feed, 409);
await worker.act('reserve', feed, 409);
const run = { doc, batch, device };
await write(worker, 'sign', { ...run, device: 'D02' }, 409);
const repeated = { ...run, id: randomUUID() };
const [left, right] = await Promise.all([
  write(worker, 'sign', repeated),
  write(worker, 'sign', repeated),
]);
assert.deepEqual(left, right);
await write(worker, 'check', { ...repeated, step: 1, revision: 1 }, 409);
assert.equal(
  (await read(worker, '?doc=' + doc + '&omitMedia=true')).document.media,
  null,
);
await write(worker, 'check', { ...run, revision: 1, step: 2 }, 409);
await write(worker, 'check', { ...run, revision: 1, step: 1 });
await write(worker, 'check', { ...run, revision: 2, step: 2 });
await worker.act('feed', feed, 409);
await write(worker, 'pass', { ...run, revision: 3, subject: 'worker' }, 403);
assert.equal((await read(qc)).pending[0].subject, 'worker');
await write(qc, 'fail', { ...run, revision: 3, subject: 'worker' });
await write(worker, 'sign', { ...run, revision: 4 });
await write(worker, 'check', { ...run, revision: 5, step: 1 });
await write(worker, 'check', { ...run, revision: 6, step: 2 });
await write(qc, 'pass', { ...run, revision: 7, subject: 'worker' });
await worker.act('feed', feed);
await admin.act('feed', feed, 409);
const grant = await worker.act('reserve', feed);
const next = await write(leader, 'save', {
  ...draft,
  doc,
  title: '称量与批号双核对',
  mime: '',
  media: '',
  copyMedia: doc,
});
await write(leader, 'submit', next);
await write(qc, 'approve', { doc: next.doc, revision: 2 });
assert.equal((await current()).work[0].doc, doc);
await worker.act('sync', {
  ...feed,
  grant: grant.id,
  occurred: new Date().toISOString(),
});
await worker.act('settle', { batch, grant: grant.id });
assert.throws(() => sql('delete from sop_events'));
assert.throws(() => sql('truncate sop_bindings'));
const publish = async (p) => {
  const d = await write(leader, 'save', p);
  await write(leader, 'submit', { ...d, line: p.line });
  await write(qc, 'approve', { doc: d.doc, revision: 2, line: p.line });
  return d.doc;
};
const line13 = 13;
const hrDoc = await publish({
  ...draft,
  line: line13,
  process: '报工',
  qualification: true,
  firstPiece: false,
  mime: '',
  media: '',
});
const hrBatch = (await admin.act('start', { wo: await order(line13) })).batch;
await write(
  worker,
  'sign',
  { doc: hrDoc, line: line13, batch: hrBatch, device },
  403,
);
let uiAttachment = {};
if (process.env.BROWSER_TEST === '1') {
  const browser = await chromium.launch({
    executablePath:
      process.env.CHROME ||
      '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
    args: ['--disable-gpu'],
  });
  try {
    // Illustrative product label for the browser fixture, with no production data.
    const fixture = await browser.newPage();
    const label = await fixture.evaluate(() => {
      const c = document.createElement('canvas');
      c.width = 640;
      c.height = 340;
      const ctx = c.getContext('2d');
      ctx.fillStyle = '#ffffff';
      ctx.fillRect(0, 0, 640, 340);
      ctx.fillStyle = '#174454';
      ctx.fillRect(0, 0, 640, 74);
      ctx.font = 'bold 31px sans-serif';
      ctx.fillStyle = 'white';
      ctx.fillText('物料核验单  /  样例', 30, 47);
      ctx.fillStyle = '#294254';
      ctx.font = '26px sans-serif';
      ctx.fillText('原料编码', 32, 129);
      ctx.fillText('原料批号', 32, 188);
      ctx.fillStyle = '#036958';
      ctx.font = 'bold 36px monospace';
      ctx.fillText('RM01', 220, 129);
      ctx.fillText('L-RM01', 220, 188);
      ctx.strokeStyle = '#0d9479';
      ctx.lineWidth = 4;
      ctx.strokeRect(198, 148, 398, 56);
      ctx.fillStyle = '#e1f5f0';
      ctx.fillRect(32, 236, 566, 70);
      ctx.font = 'bold 26px sans-serif';
      ctx.fillStyle = '#006650';
      ctx.fillText('请与领料单和实物标签逐项核对', 60, 281);
      return c.toDataURL('image/png').split(',')[1];
    });
    await fixture.close();

    uiAttachment = { media: label, mime: 'image/png' };
  } finally {
    await browser.close();
  }
}
const uiDoc = await publish({ ...draft, ...uiAttachment, line: 14 });
const uiBatch = (await admin.act('start', { wo: await order(14) })).batch;
assert.equal((await read(worker, '?line=14')).work[0].doc, uiDoc);
console.log(
  'SOP 版本、配方、附件、工位、签收、步骤、首件退回、资格、投料与离线回传通过',
  checks,
);

const setup = async (kind, p) =>
  (await admin.api('security', { kind, note, ...p })).id;
const unit = await setup('unit', {
  name: '十三线',
  lines: [13],
  zones: ['原料库'],
});
const post = await setup('post', { name: '原料操作', supervisor: false });
const role = await setup('role', {
  name: '作业学习',
  template: 'worker',
  menus: ['sop', 'feed'],
  actions: ['sopSign', 'feed', 'report', 'reserve'],
  enabled: true,
});
const login = 'sop.study',
  password = 'Train!' + randomUUID(),
  employee = 'SOP58';
await setup('member', {
  login,
  password,
  unit,
  post,
  fullName: '试点员工',
  enabled: true,
  emergency: false,
  assignments: [{ role }],
});
const student = client();
await student.login(login, password);
await read(student, '?doc=' + doc, 403);
assert.deepEqual(
  (await read(student)).lines.map((x) => x.id),
  [13],
);
const hr = { doc: hrDoc, line: 13, batch: hrBatch, device };
await write(student, 'sign', hr, 403);
const { code } = await admin.api('terminal', {
  mode: 'enroll',
  line: 13,
  target: device,
  note,
});
await student.login('admin');
await student.api('terminal', { mode: 'activate', code });
await student.login(login, password);
const today = sql('select current_date');
await admin.act('hrEmployee', {
  employee,
  name: '试点员工',
  unit,
  joined: today,
  post: '投料工',
  login,
  revision: 0,
  enabled: true,
  note,
});
const skill = {
  employee,
  line: 13,
  station,
  grade: '独立',
  validFrom: today,
  validTo: today,
  evidence: '上岗证明',
  enabled: true,
  revision: 0,
  note,
};
await admin.act('hrSkill', { ...skill, grade: '学习' });
await write(student, 'sign', hr, 403);
await admin.act('hrSkill', { ...skill, revision: 1 });
await write(student, 'sign', hr);
await write(student, 'check', { ...hr, step: 1, revision: 1 });
await write(student, 'check', { ...hr, step: 2, revision: 2 });
await admin.act('issue', { batch: hrBatch, lot, target: device, qty: 3 });
await admin.act('inspect', {
  batch: hrBatch,
  kind: '清场',
  passed: true,
  photo,
});
const reservation = await student.act('reserve', { ...feed, batch: hrBatch });
assert.equal(
  sql(
    "select (expires<=(current_date+1)::timestamptz) from grants where id='" +
      reservation.id +
      "'",
  ),
  't',
);
await admin.act('hrSkill', { ...skill, revision: 2, enabled: false });
await student.act('report', { batch: hrBatch, qty: 1 }, 403);
const obsolete = await write(leader, 'save', { ...draft, line: 15 });
await write(leader, 'submit', { ...obsolete, line: 15 });
assert(
  (await qc.api('messages?category=sop')).items.some(
    (x) => x.code === 'doc/' + obsolete.doc,
  ),
);
sql(
  "update products set rules=rules||'{\"plmVersion\":42}'::jsonb where code='P001'",
);
await write(qc, 'approve', { line: 15, doc: obsolete.doc, revision: 2 }, 409);
await write(qc, 'reject', { line: 15, doc: obsolete.doc, revision: 2 });
sql("update products set rules=rules-'plmVersion' where code='P001'");
console.log(
  '限定产线、配对、培训资格、权限到期、配方变更与审批提醒通过，累计',
  checks,
);
const withdrawn = await publish({
  ...draft,
  doc: next.doc,
  line,
  withdraw: true,
  mime: '',
  media: '',
});
assert.equal((await current()).work[0].doc, doc);
assert.equal((await read(qc, '?doc=' + withdrawn)).document.live, false);
assert.equal(
  sql('select count(*) from sop_published where line=12 and not withdraw'),
  '0',
);
const newer = await publish({ ...draft, line: 15, doc: obsolete.doc });
const newest = await publish({ ...draft, line: 15, doc: newer });
const scheduled = await order(15);
sql(
  "update products set rules=rules||jsonb_build_object('rates',jsonb_build_object('RM01',2)) where code='P001'",
);
await admin.act('start', { wo: scheduled }, 409);
sql(
  "update products set rules=(rules-'rates')||jsonb_build_object('rates',(select recipe->'rates' from sop_docs where id=" +
    newest +
    ")) where code='P001'",
);
const latestBatch = (await admin.act('start', { wo: scheduled })).batch;
assert.equal(
  (await read(worker, '?line=15&batch=' + latestBatch)).work[0].doc,
  newest,
);
console.log(
  '并发重试、附件省流、停用、配方冲突回滚与新批取最新版通过，累计',
  checks,
);

if (process.env.BROWSER_TEST === '1') {
  const browser = await chromium.launch({
    executablePath:
      process.env.CHROME ||
      '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
    args: ['--disable-gpu'],
  });
  let p, s;
  const errors = [];
  async function open(user) {
    p = await browser.newPage({ viewport: { width: 1440, height: 960 } });
    p.on('pageerror', (e) => errors.push(e.message));
    p.setDefaultTimeout(12000);
    assert.equal(
      (
        await p.request.post(base + '/api/v1/login', {
          headers: { 'X-Mes': '1' },
          data: { login: user },
        })
      ).status(),
      200,
    );
    await p.goto(base + '/#sop');
    s = p.locator('.sop');
    await s.getByText('在产批次', { exact: false }).first().waitFor();
  }
  const click = async (name) =>
    s.getByRole('button', { name, exact: true }).click();
  async function shot(name) {
    await pause(200);
    assert(
      await p.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth,
      ),
    );
    assert(
      await s
        .locator('.sop-bar')
        .first()
        .evaluate((el) => el.clientWidth >= el.parentElement.clientWidth * 0.9),
    );
    await p.screenshot({ path: '.local/v58-' + name + '.png' });
  }
  try {
    await open('worker');
    const input = s.getByPlaceholder(/扫码学习/);
    await input.fill('SOP-' + uiDoc);
    await input.press('Enter');
    await s.locator('.attachment img').waitFor();
    await click('缓存本批指导书');
    await p.getByText('本批次指导书已缓存 8 小时').first().waitFor();
    await click('我已学习，电子签收');
    await s.getByText('确认步骤 1').waitFor();
    await shot('desk');
    await click('确认步骤 1');
    await s.getByText('确认步骤 2').waitFor();
    await p.setViewportSize({ width: 390, height: 844 });
    await s
      .getByText('确认步骤 2')
      .evaluate((el) => el.scrollIntoView({ block: 'center' }));
    await shot('mobile');
    await click('确认步骤 2');
    await s.getByText(/请另一位授权/).waitFor();
    await p.waitForFunction(() => !!navigator.serviceWorker.controller);
    await p.context().setOffline(true);
    await p.reload();
    await s.locator('.entry').filter({ hasText: uiBatch }).click();
    await s.getByText('缓存副本').first().waitFor();
    assert.equal(await s.getByText('我已学习，电子签收').count(), 0);
    assert(
      await s.locator('.attachment img').evaluate((el) => el.naturalWidth > 0),
    );
    await shot('offline');
    await p.context().setOffline(false);
    await p.close();
    console.log('扫码签收、步骤、移动端、断网重载和只读副本通过');
    await open('admin');
    await s.getByRole('button', { name: /首件复核/ }).click();
    await s.locator('.entry').filter({ hasText: uiBatch }).click();
    await s
      .getByLabel('首件实测与复核意见')
      .fill('重量偏差在标准内，标识和实物一致');
    await shot('first');
    await click('首件通过');
    await s.getByText('暂无待复核首件').waitFor();
    assert.equal((await read(worker, '?line=14')).work[0].state, '完成');
    await click('指导书库');
    await click('新建指导书');
    const form = s.locator('form');
    const name = '上料前物料与标签检查';
    await form.getByPlaceholder('填写作业名称').fill(name);
    await form.getByLabel('产线').selectOption('1');
    await form.getByLabel('步骤1').fill('按生产单核对物料编码、批号与效期');
    await click('添加步骤');
    await form
      .getByLabel('步骤2')
      .fill('检查包装完整性，异常物料隔离并发起安灯呼叫');
    await form.getByLabel(/首件独立/).check();
    await form
      .locator('input[type=file]')
      .setInputFiles('tests/fixtures/inspection.jpg');
    await form.getByLabel('变更说明').fill('新增投料前标签核验环节');
    await shot('editor');
    await click('保存草稿');
    await click('提交审批');
    await s.getByText('待审', { exact: true }).first().waitFor();
    await p.close();
    await open('qc');
    await click('指导书库');
    await s.locator('.entry').filter({ hasText: name }).click();
    await s.getByLabel('审核意见').fill('确认现场工位、配方与核验要求一致');
    await click('批准发布');
    await s.getByText('现行', { exact: true }).waitFor();
    await click('返回列表');
    await s.locator('.entry').first().waitFor();
    await shot('library');
    assert.deepEqual(errors, []);
    console.log('跨账号首件复核、在线图文编制、提交和独立审批通过');
  } catch (e) {
    console.error((await p.locator('body').innerText()).slice(-450));
    await p.screenshot({ path: '.local/v58-error.png' });
    throw e;
  } finally {
    await browser.close();
  }
}
