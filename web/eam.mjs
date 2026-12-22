import { chromium } from './browser.mjs';
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import { setTimeout as pause } from 'node:timers/promises';

const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5398');
const log = process.argv[2];
assert(log.startsWith(process.cwd() + '/.local/eam-'));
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
for (const [c, k] of [
  [admin, 'admin'],
  [leader, 'leader'],
  [worker, 'worker'],
  [viewer, 'viewer'],
  [warehouse, 'warehouse'],
  [qc, 'qc'],
])
  await c.login(k);
const machine = 'PK-071',
  part = 'BR-007',
  note = '例行检修';
const asset = {
  machine,
  serialNo: 'FS-N071',
  commissioned: '2025-01-01',
  warranty: '2027-01-01',
  name: '自动封口机',
  line: 1,
  model: 'FS-750',
  unit: '箱',
  owner: '包装班',
  ideal: 3,
  inspectDays: 1,
  maintainDays: 14,
  instructions: '停机挂牌后复核传动与温控',
  checklist: '封口温度|传动张力',
  lossRate: 120,
  protocol: '手工',
  enabled: true,
  revision: 0,
  note,
};
const read = async (section, q = '', status = 200, c = admin) =>
  c.api('equipment?section=' + section + q, undefined, status);
const call = (c, action, p = {}, status = 200) =>
  c.api(
    'andon',
    {
      id: randomUUID(),
      line: 1,
      device: 'D01',
      kind: '设备',
      action,
      note,
      ...p,
    },
    status,
  );
await admin.act('machineSave', asset);
await admin.act('machineSave', {
  ...asset,
  line: 2,
  serialNo: 'FS-N072',
  machine: 'PK-072',
  name: '自动装箱机',
});
await admin.act('machineSave', { ...asset, machine: 'X', lossRate: -3 }, 422);
await read('reliability', '&days=4', 422);
await read('reliability', '', 403, worker);
assert.equal((await read('plans', '&line=1')).rows.length, 1);
assert.equal((await read('reliability')).rows[0].mtbf, null);
const service = { machine, revision: 1, kind: '点检', result: '正常', note };
await leader.act('serviceLog', service, 422);
await leader.act('serviceLog', { ...service, findings: ['正常', '异常'] }, 422);
await leader.act('serviceLog', { ...service, findings: ['正常', '正常'] });
const abnormal = {
  ...service,
  revision: 2,
  kind: '保养',
  result: '异常',
  findings: ['异常', '正常'],
  note: '温控探头偏移',
};
const abnormalJob = await leader.act('serviceLog', abnormal);
await leader.act('serviceLog', { ...abnormal, revision: 3 }, 409);
assert(
  (await leader.api('messages?category=eam')).items.some(
    (x) => x.code === 'job/' + abnormalJob.ticket,
  ),
);
assert(
  (await leader.api('messages?category=eam')).items.some(
    (x) => x.code === 'plan/' + machine,
  ),
);
await admin.act(
  'machineSave',
  { ...asset, enabled: false, revision: 3, retired: true },
  409,
);
await admin.act(
  'machineSave',
  { ...asset, machine: 'PK-BAD', warranty: '2023-01-01' },
  422,
);
assert.equal((await read('assets', '&q=FS-N071')).rows[0].code, machine);
assert.equal((await read('plans', '&due=late')).rows.length, 0);
assert.equal((await read('plans', '&due=today')).rows.length, 2);
assert.equal((await read('plans', '&due=week')).rows.length, 2);
const retired = {
  ...asset,
  machine: 'PK-073',
  serialNo: 'FS-N073',
  line: 3,
  name: '热缩包装机',
};
await admin.act('machineSave', retired);
await admin.act('machineSave', {
  ...retired,
  revision: 1,
  retired: true,
  enabled: false,
});
assert((await read('assets', '&line=3')).rows[0].retired);
assert.equal((await read('plans', '&line=3')).rows.length, 0);
await admin.act('machineSave', { ...retired, revision: 2 }, 409);
const open = await call(worker, 'call');
const reference = { ticket: open.ticket, revision: 1 };
await call(leader, 'accept', reference);
const request = {
  machine,
  andon: open.ticket,
  andonRevision: 2,
  priority: '紧急',
  stopped: true,
  note: '传动轴异响',
};
await admin.act('repairOpen', request, 403);
await leader.act('repairOpen', { ...request, machine: 'PK-072' }, 403);
await leader.act('repairOpen', { ...request, andonRevision: 1 }, 409);
const ids = [randomUUID(), randomUUID()];
const race = await Promise.allSettled(
  ids.map((id) => leader.act('repairOpen', { ...request, id })),
);
assert.equal(race.filter((x) => x.status === 'fulfilled').length, 1);
assert.equal(race.find((x) => x.status === 'rejected').reason.actual, 409);
const job = race.find((x) => x.status === 'fulfilled').value;
assert.deepEqual(
  await leader.act('repairOpen', { ...request, id: job.id }),
  job,
);
const ticket = job.ticket;
assert.equal((await read('repairs')).rows[0].ticket, ticket);
assert.equal(
  (await leader.api('andon?ticket=' + open.ticket)).items[0].repair.ticket,
  ticket,
);
await call(leader, 'resolve', { ...reference, revision: 2 }, 409);
const task = { machine, ticket, note };
await admin.act('repairAssign', { ...task, assignee: 'leader', revision: 1 });
const spare = {
  part,
  name: '精密轴承',
  unit: '件',
  minimum: 1,
  unitCost: 25.5,
  revision: 0,
  note,
};
await warehouse.act('spareSave', spare);
const stock = { part, kind: '入库', qty: 6, voucher: 'IN57', note };
await warehouse.act('sparePost', stock);
await warehouse.act('sparePost', {
  ...stock,
  kind: '领用',
  qty: 3,
  ticket,
  voucher: 'OUT57',
});
await warehouse.act('spareSave', { ...spare, revision: 1, unitCost: 39 });
await warehouse.act('sparePost', {
  ...stock,
  kind: '退回',
  qty: 1,
  ticket,
  voucher: 'RETURN57',
});
const finish = { ...task, revision: 2, minutes: 90, hourly: 50, external: 12 };
await leader.act('repairFinish', { ...finish, external: -1 }, 422);
await leader.act('repairFinish', finish);
await leader.act(
  'repairAccept',
  { ...task, revision: 3, decision: '通过' },
  403,
);
await admin.act('repairAccept', { ...task, revision: 3, decision: '返工' });
await leader.act('repairFinish', {
  ...finish,
  revision: 4,
  minutes: 30,
  external: 0,
});
await admin.act('repairAccept', { ...task, revision: 5, decision: '通过' });
await call(leader, 'resolve', { ...reference, revision: 2 });
await call(worker, 'rate', { ...reference, revision: 3, rating: 5 });
const cost = (await read('costs', '&q=' + ticket)).rows[0];
assert.deepEqual(
  [
    cost.spares,
    cost.labor,
    cost.external_fee,
    cost.direct,
    cost.minutes,
    cost.loss_rate,
  ],
  [51, 100, 12, 163, 120, 120],
);
assert.equal((await admin.api('cost-period')).maintenance.confirmed, 163);
assert.throws(() => sql('delete from eam_jobs'));
assert.throws(() => sql('truncate eam_effort'));
const day = sql('select current_date-2');
const shift = {
  machine,
  day,
  shift: '白班',
  starts: day + 'T18:00',
  ends: day + 'T20:00',
  ideal: 3,
  total: 500,
  rejects: 0,
  source: '设备计数',
  revision: 0,
  note,
};
await leader.act('oeeSave', shift);
await leader.act('oeeSave', { ...shift, revision: 1, total: 490 });
await leader.act('oeeSave', {
  ...shift,
  shift: '夜班',
  starts: day + 'T20:00',
  ends: day + 'T22:00',
});
await leader.act('stopLog', {
  machine,
  started: day + 'T19:30',
  ended: day + 'T20:30',
  reason: '设备故障',
  note,
});
await leader.act('stopLog', {
  machine,
  started: day + 'T21:00',
  ended: day + 'T21:30',
  reason: '保养',
  note,
});
const metric = (await read('reliability', '&days=7&line=1')).rows[0];
assert.deepEqual(
  [
    metric.failures,
    metric.running,
    metric.planned,
    metric.mtbf,
    metric.restored,
  ],
  [1, 2.5, 4, 2.5, 2],
);
assert(Math.abs(metric.mttr - 0.5) < 0.01);
assert.equal(
  (await read('history', '&q=' + machine)).rows.find((x) => x.details.findings)
    ?.details.tasks,
  asset.checklist,
);
const save = async (kind, p) =>
  (await admin.api('security', { kind, note, ...p })).id;
const unit = await save('unit', {
  name: '二线检修班',
  lines: [2],
  zones: ['原料库'],
});
const post = await save('post', { name: '设备检修', supervisor: false });
const role = await save('role', {
  name: '线内维修',
  template: 'mechanic',
  menus: ['equipment'],
  actions: ['repairOpen', 'repairFinish', 'serviceLog'],
  enabled: true,
});
const login = 'eam.tech',
  password = 'Eam!' + randomUUID();
await save('member', {
  login,
  password,
  unit,
  post,
  fullName: '二线维修',
  enabled: true,
  emergency: false,
  assignments: [{ role }],
});
const scoped = client();
await scoped.login(login, password);
await read('costs', '&line=1', 403, scoped);
assert.deepEqual(
  (await read('reliability', '', 200, scoped)).rows.map((x) => x.line),
  [2],
);
assert.equal((await read('costs', '', 200, scoped)).rows.length, 0);
await scoped.act('repairOpen', { machine, note }, 403);
assert(
  (await scoped.api('messages?category=eam')).items.every(
    (x) => x.code === 'plan/PK-072',
  ),
);
const noRate = await scoped.act('repairOpen', {
  machine: 'PK-072',
  note: '封箱温度波动',
});
const scopedTask = { machine: 'PK-072', ticket: noRate.ticket, note };
await admin.act('repairAssign', {
  ...scopedTask,
  revision: 1,
  assignee: login,
});
await scoped.act('repairFinish', { ...scopedTask, revision: 2 });
await leader.act('repairAccept', {
  ...scopedTask,
  revision: 3,
  decision: '通过',
});
assert.equal((await read('costs', '&line=2')).rows[0].direct, null);
assert.equal((await admin.api('cost-period')).maintenance.incomplete, 1);
console.log(
  '设备清单、重复异常、安灯关联、抢修并发、返工、备件计价、月报、跨班可靠性通过',
  checks,
);

if (process.env.BROWSER_TEST === '1') {
  const other = await call(worker, 'call', {
    note: '输送段运行时振动增大，请现场排查',
  });
  await call(admin, 'accept', { ticket: other.ticket, revision: 1 });
  const b = await chromium.launch({
    executablePath:
      process.env.CHROME ||
      '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
    args: ['--disable-gpu'],
  });
  const p = await b.newPage({ viewport: { width: 1440, height: 960 } });
  p.setDefaultTimeout(12000);
  const errors = [];
  p.on('pageerror', (e) => errors.push(e.message));
  const click = (root, name) =>
    root.getByRole('button', { name, exact: true }).click();
  const shot = async (k) => {
    await pause(260);
    assert(
      await p.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth,
      ),
    );
    await p.screenshot({ path: '.local/v57-' + k + '.png' });
  };
  try {
    assert.equal(
      (
        await p.request.post(base + '/api/v1/login', {
          headers: { 'X-Mes': '1' },
          data: { login: 'admin' },
        })
      ).status(),
      200,
    );
    await p.goto(base + '/#andon');
    await p.locator('.ad-card').filter({ hasText: '输送段' }).click();
    await click(p.locator('.ad-case'), '转维修工单');
    const desk = p.locator('.equipment'),
      dlg = desk.locator('dialog:modal');
    await desk.getByText(/请选择故障设备/).waitFor();
    await desk.locator('article').filter({ hasText: machine }).waitFor();
    assert.equal(await desk.locator('article').count(), 1);
    await shot('convert');
    await click(desk, '为此设备报修');
    assert.equal(await dlg.getByLabel('报修优先级').inputValue(), '紧急');
    await click(dlg, '确认提交');
    await desk.getByText('待派工', { exact: true }).first().waitFor();
    await click(desk, '安灯 #' + other.ticket);
    await p
      .locator('.ad-case')
      .getByText(/维修单 WX/)
      .waitFor();
    assert(
      await p
        .locator('.ad-case')
        .getByRole('button', { name: '提交处理' })
        .isDisabled(),
    );
    await click(p.locator('.ad-case'), '查看维修单');
    const tab = (name) => click(desk.locator('.switcher'), name);
    await tab('维修工单');
    await desk.getByText('已验收', { exact: true }).first().waitFor();
    await p.getByText(/故障报修成功/).waitFor({ state: 'hidden' });
    await shot('repairs');
    await tab('维修费用');
    await desk.getByText('¥163.00', { exact: true }).waitFor();
    await shot('cost');
    await tab('可靠性分析');
    await desk.getByText('2.5 h', { exact: true }).waitFor();
    await shot('reliability');
    await p.setViewportSize({ width: 390, height: 844 });
    await tab('点检保养');
    await click(
      desk.locator('article').filter({ hasText: machine }),
      '登记点检',
    );
    await dlg.getByLabel(/封口温度/).selectOption('正常');
    await dlg.getByLabel(/传动张力/).selectOption('正常');
    await dlg.getByLabel('操作说明').fill('张力达标，温控正常');
    await shot('mobile');
    await click(dlg, '确认提交');
    await dlg.waitFor({ state: 'hidden' });
    await tab('设备履历');
    await desk
      .getByText(/张力达标/)
      .first()
      .waitFor();
    assert.deepEqual(errors, []);
    console.log(
      '安灯转维修、阻止提前关闭、工单跳转、费用、可靠性与移动点检通过',
    );
  } catch (e) {
    console.log((await p.locator('body').innerText()).slice(-590), errors);
    await p.screenshot({ path: '.local/v57-fail.png' });
    throw e;
  } finally {
    await b.close();
  }
}
