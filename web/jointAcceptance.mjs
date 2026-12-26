import { chromium } from './browser.mjs';
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import { setTimeout as pause } from 'node:timers/promises';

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
let cookie = '',
  checks = 0;
const terminal = randomUUID();
async function api(path, body, status = 200) {
  const res = await fetch(base + '/api/v1/' + path, {
    method: body ? 'POST' : 'GET',
    headers: {
      Cookie: cookie,
      'X-Mes': '1',
      'X-Terminal': terminal,
      'Content-Type': 'application/json',
    },
    body: JSON.stringify(body),
  });
  const data = await res.text();
  assert(
    [status].flat().includes(res.status),
    path + ' ' + res.status + ' ' + data.slice(0, 240),
  );
  if (res.headers.has('set-cookie'))
    cookie = res.headers.get('set-cookie').split(';')[0];
  checks++;
  return data ? JSON.parse(data) : {};
}
const login = (login) => api('login', { login });
import { unzipSync, strFromU8 } from 'fflate';
const second = { login: 'pilot.60', password: randomUUID() + 'Aa!' };
await login('admin');
await api('accounts', {
  ...second,
  fullName: '试点复核员',
  roleKey: 'admin',
  enabled: true,
  emergency: false,
  note: '隔离验收演练',
});
const read = () => api('launch');
const retired = randomUUID();
sql(`insert into transfers(id,actor,role_key,actor_version,full_name,kind,format,stage,status,artifact)
 values('${retired}','admin','admin','previous','管理员','业务导入','xlsx','预检','待确认','not-used.xlsx')`);
const old = (await api('transfers?focus=' + retired))[0];
assert(old.stale && !old.downloadable);
const control = (op) =>
  api(
    'transfers/' + retired + '/control',
    { stage: '预检', attempt: 0, op, note: '隔离测试' },
    op === '取消' ? 200 : 409,
  );
await control('确认');
await control('取消');
assert.equal(
  sql(`select actor_version||status from transfers where id='${retired}'`),
  'previous已取消',
);
const start = await read();
const action = (
  revision,
  item,
  decision,
  evidence,
  expected = 200,
  extra = {},
) =>
  api(
    'launch',
    { revision, item, decision, evidence, id: randomUUID(), ...extra },
    expected,
  );
let revision = (
  await action(start.revision, '试点产线', '通过', '试点一号线', 200, {
    line: 1,
  })
).revision;
assert.equal(start.facts.security.admin_required, false);
assert.equal(start.facts.security.remote_required, false);
assert.equal(start.facts.recovery.rpo, 15);
assert.equal(start.facts.recovery.rto, 60);
const notes = [
  '测试账号撤权与厂外只读复核',
  '断网重传与双人解冻演练',
  '主备打印机切换测试',
  '追溯演练 B-1 → L-RM01',
  '测试账套回传与对账核验',
  '隔离恢复演练记录 DR-06',
  '现场停复产与安灯演练',
  '设备履历缺少复核编号',
  '工位扫码与批档补版核验',
];
for (const [j, item] of start.items.entries()) {
  revision = (
    await action(
      revision,
      item,
      j === 7 ? '整改' : '通过',
      notes[j] || '专项演练凭据 E70-' + j,
      200,
      j === 7 ? { owner: 'admin', hours: 24 } : {},
    )
  ).revision;
}
sql(`
insert into stop_orders(lot,actor,reason,due) values('L-RM01','admin','试点冻结',now()+interval '20 minutes');
insert into line_cases(line,cause,reason,reporter,owner,due) values(1,'设备','试点停线','leader','admin',now()+interval '1 hour');
insert into machines values('E60','一号设备',1,'试点','admin','件',12,7,30,current_date,current_date,'点检','手动','试点',true,1);
insert into repair_jobs(ticket,machine,description,reporter,status) values('R60','E60','维护演练','admin','待派工');
insert into machine_stops(code,machine,reason,started,opened) values('M60','E60','停机演练',now()-interval '1 hour','start-B-1');
insert into andon_calls(line,station,device,kind,caller,summary,opened,due) values(1,'投料','D01','设备','admin','安灯联调',now(),now()+interval '1 hour');
insert into sop_docs(line,station,product,process,version,recipe,title,steps,qualification,first_piece,withdraw,author)
values(1,'投料','P001','投料',1,'{}','试点','[]',false,true,false,'admin');
insert into sop_bindings select 'B-1',id,'D01' from sop_docs where title='试点';
insert into sop_runs(batch,device,doc,subject,stamp,revision,step,state) select batch,device,doc,'admin','A',1,1,'待首件' from sop_bindings;
insert into ebr_versions(batch,version,digest) values ('B-2',1,'D1'),('B-2',2,'D2'),('B-3',1,'D3');
insert into ebr_reviews(operation,batch,version,step,state,actor,note,signature)
values(gen_random_uuid(),'B-2',1,1,'待质审','leader','试点','A'),
(gen_random_uuid(),'B-2',1,2,'退回','qc','试点','B'),
(gen_random_uuid(),'B-2',2,1,'待质审','leader','试点','C'),
(gen_random_uuid(),'B-3',1,1,'待质审','leader','试点','D'),
(gen_random_uuid(),'B-3',1,2,'待终审','qc','试点','E'),
(gen_random_uuid(),'B-3',1,3,'已归档','admin','试点','F');
insert into ops_alerts(rehearsal,code,title,severity,release,state,active,detail)
values(false,'trial60','运维隔离演练','严重','8.0.0','待认领',true,'正式环境隔离');
`);
const risky = await read();
for (const k of [
  'paused',
  'frozen',
  'downtime',
  'repairs',
  'firsts',
  'calls',
  'archives',
]) {
  assert.equal(risky.facts[k], 1, k);
  assert.equal(risky.facts.refs[k].length, 1);
}
assert.match(risky.facts.refs.archives[0], /V2/);
assert(risky.blockers.length >= 3);
assert(!risky.facts.refs.urgent.some((x) => x.includes('运维隔离演练')));
const save = (p, name) =>
  p.screenshot({ path: '.local/v60-' + name + '.png', fullPage: true });
const browser =
  process.env.BROWSER_TEST === '1'
    ? await chromium.launch({
        executablePath:
          process.env.CHROME ||
          '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
      })
    : undefined;
const errors = [];
const btn = (p, name) => p.getByRole('button', { name, exact: true });
async function open(data) {
  const p = await browser.newPage({ viewport: { width: 1440, height: 1010 } });
  p.setDefaultTimeout(12000);
  p.on('pageerror', (e) => errors.push(e.message));
  const r = await p.request.post(base + '/api/v1/login', {
    headers: { 'X-Mes': '1' },
    data,
  });
  assert.equal(r.status(), 200);
  await p.goto(base + '/#config');
  const box = p.getByLabel('搜索功能');
  await box.fill('上线验收');
  await box.press('Enter');
  await p.locator('.launch .metrics').first().waitFor();
  return p;
}
try {
  let p, q;
  if (browser) {
    p = await open({ login: 'admin' });
    await p.locator('.launch .refs').waitFor();
    await save(p, 'risk');
    await btn(p, '整改跟踪').click();
    await save(p, 'task');
    await btn(p, '提交复验').click();
    await p.getByLabel('验收证据').fill('补交设备验收单 E60-01');
    // Lose the first receipt after commit. A manual retry must carry the same operation ID.
    const submissions = [];
    await p.route('**/api/v1/launch', async (route) => {
      if (route.request().method() !== 'POST') return route.continue();
      submissions.push(route.request().postDataJSON().id);
      if (submissions.length > 1) return route.continue();
      const response = await route.fetch();
      assert.equal(response.status(), 200);
      await route.fulfill({ status: 503, json: { error: '测试回执丢失' } });
    });
    await btn(p, '确认提交复验').click();
    await p
      .locator('.launch [role=status]')
      .filter({ hasText: '请刷新核对后再操作' })
      .waitFor();
    await btn(p, '确认提交复验').click();
    await p
      .locator('.launch article')
      .filter({ hasText: '补交设备验收单' })
      .waitFor();
    assert.equal(await btn(p, '通过').count(), 0);
    assert.equal(submissions.length, 2);
    assert.equal(submissions[0], submissions[1]);
    assert.equal(
      sql("select count(*) from launch_history where decision='提交复验'"),
      '1',
    );
    q = await open(second);
    await btn(q, '整改跟踪').click();
    await btn(q, '通过').click();
    await q.getByLabel('验收证据').fill('现场复验 E60-01 一致');
    await btn(q, '确认通过').click();
    await q.locator('.launch').getByText('当前没有匹配的待办。').waitFor();
  } else {
    revision = (
      await action(
        revision,
        start.items[7],
        '提交复验',
        '补交设备验收单 E60-01',
      )
    ).revision;
    await api('login', second);
    await action(revision, start.items[7], '通过', '现场复验 E60-01 一致');
  }
  // The final reviewer must be distinct from all registering accounts.
  await login('admin');
  const third = { login: 'final.60', password: randomUUID() + 'Aa!' };
  await api('accounts', {
    ...third,
    fullName: '独立签核员',
    roleKey: 'admin',
    enabled: true,
    emergency: false,
    note: '隔离验收演练',
  });
  await api('login', third);
  revision = (await read()).revision;
  await action(revision, '单线试点', '签核', '仍有阻断项', 409);
  sql(`
update line_cases set applicant='admin',reviewer='leader',resumed=now();
update stop_orders set applicant='admin',reviewer='leader',released=now();
update machine_stops set ended=now(),closed='report-B-1';
update ops_alerts set active=false,recovered=now() where active and rehearsal;
`);
  const handover = await read();
  assert.deepEqual(handover.blockers, []);
  assert.equal(handover.facts.calls, 1);
  if (browser) {
    const finalPage = await open(third);
    await btn(finalPage, '验收登记').click();
    await finalPage.getByText(/管理员自愿绑定/).waitFor();
    await save(finalPage, 'pilot');
    await btn(finalPage, '签核单线试点').click();
    await finalPage.getByLabel('验收证据').fill('仅在单线演练 E70');
    await btn(finalPage, '确认签核').click();
    await btn(finalPage, '登记试点复盘').waitFor();
    await finalPage
      .getByRole('region', { name: '单线试运行记录' })
      .getByText('演练 · 未完成实产核对')
      .waitFor();
    const shiftRegion = finalPage.getByRole('region', {
      name: '整班核账与扩线准入',
    });
    await shiftRegion.getByText(/尚无签核后完整结束的班次/).waitFor();
    assert(
      await shiftRegion
        .getByRole('button', { name: '提交整班核账' })
        .isDisabled(),
    );
    await save(finalPage, 'shifts');
    await finalPage.close();
  } else await action(revision, '单线试点', '签核', '仅在单线演练 E70');
  const trial = await read();
  assert(trial.pilotSigned && !trial.pilotReady && !trial.ready);
  await login('admin');
  revision = (
    await action(trial.revision, '试点运行复盘', '通过', '试点核账 E70')
  ).revision;
  await api('login', third);
  await action(revision, '整体验收', '签核', '演练交接清单 TR-06 已核对');
  const signed = await read();
  assert(
    signed.signed &&
      !signed.ready &&
      signed.report.snapshot.proofs.length === start.items.length + 1,
  );
  sql(
    "update andon_calls set closed=now(),state='已撤销' where closed is null",
  );
  const live = await read();
  assert.equal(live.facts.calls, 0);
  assert.equal(live.report.snapshot.calls, 1);
  assert.throws(() => sql("update launch_history set evidence='覆盖'"));
  if (browser) {
    await btn(q, '刷新验收').click();
    await btn(q, '验收报告').click();
    await q.locator('.paper').waitFor();
    assert.equal(await q.locator('.proof').count(), start.items.length + 20);
    await save(q, 'report');
    const file = q.waitForEvent('download');
    await btn(q, '导出签核报告').click();
    const path = '.local/v60-sample.xlsx';
    await (await file).saveAs(path);
    const sheet = strFromU8(
      unzipSync(readFileSync(path))['xl/worksheets/sheet1.xml'],
    );
    for (const t of [
      '现场复验 E60-01 一致',
      '设备履历缺少复核编号',
      '补交设备验收单 E60-01',
      'TR-06',
      '试点核账 E70',
      '试运行起点',
      '整班核账',
      '班次凭据',
      '节点试点限制',
      '试点产线',
      '整体验收',
      'B-2',
      'V2',
      'final.60',
      'pilot.60',
    ])
      assert(sheet.includes(t), t);
    await q.setViewportSize({ width: 390, height: 850 });
    await q.evaluate(() => scrollTo(0, 0));
    await pause(300);
    assert(
      await q.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth + 1,
      ),
    );
    await save(q, 'mobile');
    await btn(q, '验收登记').click();
    await btn(q, '提交整班核账').click();
    await q.getByLabel('验收证据').fill('独立扩线核账演练 E72');
    await btn(q, '确认通过').click();
    await btn(q, '批准扩线').waitFor();
    assert(await btn(q, '批准扩线').isDisabled());
    assert(
      await q.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth + 1,
      ),
    );
    await save(q, 'assessment-mobile');
    await btn(q, '撤回扩线核账').click();
    await q.getByLabel('验收证据').fill('撤回测试核账 E72');
    await btn(q, '确认撤回').click();
    await btn(q, '提交整班核账').waitFor();
    assert.deepEqual(errors, []);
  }
  await action((await read()).revision, '整体验收', '撤回', '演练结束撤回');
  for (let k = 0; k < 21; k++)
    await action(
      (await read()).revision,
      start.items[0],
      '通过',
      '复核单号 ' + k,
    );
  const archived = await read();
  assert(
    !archived.signed && !archived.history.some((h) => h.decision === '签核'),
  );
  assert.deepEqual(signed.report, archived.report);
  await action(archived.revision, '单线试点', '撤回', '试点退出核对');
  if (browser) {
    const picker = await open(third);
    await btn(picker, '验收登记').click();
    await picker.getByLabel('选择试点产线').selectOption('2');
    await btn(picker, '变更试点产线').click();
    await picker.getByLabel('验收证据').fill('换线重验核对');
    await btn(picker, '确认通过').click();
    await picker.locator('.phase').getByText('15 项待核对').waitFor();
    await picker.setViewportSize({ width: 390, height: 844 });
    await picker.locator('.phase').waitFor();
    assert(
      await picker.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth + 1,
      ),
    );
    await picker.close();
  } else
    await action(
      (await read()).revision,
      '试点产线',
      '通过',
      '换线重验核对',
      200,
      { line: 2 },
    );
  const empty = await read();
  assert(
    !empty.complete &&
      !empty.reviewed &&
      !empty.pilotSigned &&
      empty.line === 2 &&
      !empty.entries.length,
  );
  assert.deepEqual(empty.report, signed.report);
  await action(
    empty.revision,
    start.items.at(-1),
    '整改',
    '验证责任账号失效',
    200,
    { owner: second.login, hours: 8 },
  );
  sql("update users set enabled=false where login='pilot.60'");
  assert(!(await read()).entries[0].assigned);
  await api('operations/alerts/scan', {});
  assert.equal(
    sql(
      "select count(*) from ops_alerts where active and code='launch-overdue'",
    ),
    '1',
  );
  // Only insert in the isolated schema. The append-only trigger must remain enabled.
  sql(`insert into launch_history(operation,release,rehearsal,item,decision,actor,evidence,previous,snapshot,owner,due,hours,created)
      select gen_random_uuid(),release,rehearsal,item,decision,actor,'已逾期的现场整改',seq,snapshot,
             'admin',now()-interval '1 hour',1,now()-interval '2 hours' from launch_history order by seq desc limit 1`);
  const expired = await read();
  assert(
    expired.entries[0].late &&
      !expired.entries[0].assigned &&
      expired.missing.includes(start.items.at(-1)),
  );
  await api('operations/alerts/scan', {});
  assert.equal(
    sql(
      "select count(*) from ops_alerts where active and code='launch-overdue'",
    ),
    '1',
  );
  await action(
    expired.revision,
    start.items.at(-1),
    '整改',
    '另派管理员限期处理',
    200,
    { owner: 'admin', hours: 4 },
  );
  const reassigned = await read();
  assert(
    reassigned.entries[0].assigned &&
      !reassigned.missing.includes(start.items.at(-1)),
  );
  await api('operations/alerts/scan', {});
  assert.equal(
    sql(
      "select count(*) from ops_alerts where active and code='launch-overdue'",
    ),
    '0',
  );
  console.log(
    '联查、实时拦截、整改分工、签核撤回与跨页报告通过',
    checks,
    '浏览器与 Excel',
    !!browser,
  );
} finally {
  await browser?.close();
}
