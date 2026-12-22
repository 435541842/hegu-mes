import { chromium } from './browser.mjs';
import { randomUUID } from 'node:crypto';
import assert from 'node:assert/strict';
const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5281');
const browser = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
});
const admin = await browser.newPage(),
  staff = await browser.newPage({ viewport: { width: 1440, height: 980 } });
const errors = [];
staff.on('pageerror', (e) => errors.push(e.message));
let checks = 0;
const client = (page) => {
  const terminal = randomUUID();
  return async (path, data, status = 200) => {
    const r = await page.request.fetch(base + '/api/v1/' + path, {
      method: data ? 'POST' : 'GET',
      headers: { 'X-Mes': '1', 'X-Terminal': terminal },
      data,
    });
    const body = await r.text();
    assert.equal(r.status(), status, path + ' ' + body.slice(0, 170));
    checks++;
    return body ? JSON.parse(body) : null;
  };
};
const a = client(admin),
  u = client(staff);
const save = (kind, p) => a('security', { ...p, kind, note: '模块权限测试' });
try {
  await a('login', { login: 'admin' });
  const model = await a('security'),
    { today, lines } = await a('state');
  const menus = Object.keys(model.menus);
  const roles = [];
  for (const template of [
    'leader',
    'warehouse',
    'worker',
    'operator',
    'viewer',
    'qc',
    'data',
    'buyer',
    'finance',
    'sales',
    'mechanic',
    'rd',
    'hr',
  ]) {
    const actions = model.rules
      .filter((r) => r.roles.includes(template))
      .map((r) => r.code);
    const role = await save('role', {
      name: '测试' + template,
      menus,
      template,
      actions,
      enabled: true,
    });
    roles.push({ role: role.id });
  }
  const unit = (
    await save('unit', {
      name: '全厂测试',
      lines: lines.map((l) => l.id),
      zones: ['原料库', '冷库', '包材库'],
    })
  ).id;
  const post = (await save('post', { name: '授权验收', supervisor: true })).id;
  const identity = { login: 'role.full', password: randomUUID() + '!A1' };
  const member = {
    ...identity,
    unit,
    post,
    fullName: '全厂验收',
    emergency: true,
    enabled: true,
    assignments: roles,
  };
  await save('member', member);
  await u('login', identity);
  const state = await u('state');
  const mdm = await u('mdm'); assert(mdm.canSubmit && mdm.canReview && !mdm.admin);
  assert.equal(state.access.menus.length, menus.length);
  assert.equal(state.access.actions.length, model.rules.length);
  const code='ROLE46',note='动态授权验证';
  const design={title:'动态权限',menu:'记录',section:'现场',sort:1,columns:1,prefix:'RL',
    digits:4,cycle:'连续',link:'无',roles:['worker'],share:false,rules:[],
    fields:[{key:'station',label:'工位',kind:'文本',required:true}]};
  await a('extensions/design',{op:'save',code,revision:0,note,design});
  await a('extensions/design',{op:'publish',code,revision:1,note});
  assert((await u('extensions?code=ROLE46')).writable);
  const record={id:randomUUID(),code,version:1,values:{station:'01'}};
  await u('extensions/submit',record);
  await u('extensions/design',{op:'pause',code,revision:2,note},403);
  await u('preferences',{pins:['pda','overview'],revision:0,density:'standard'});
  assert.deepEqual((await u('preferences')).pins,['pda','overview']);
  const limited = await save('role', {
    name:'智能分析仅设备',template:'viewer',menus:['decisions','equipment'],actions:[],enabled:true,
  });
  const reader = {login:'role.decision',password:randomUUID()+'!A1'};
  await save('member', {...member,...reader,fullName:'设备分析验收',emergency:false,assignments:[{role:limited.id}]});
  await u('login',reader);
  await u('extensions?code=ROLE46',undefined,403);
  const equipmentOnly = await u('decisions',{question:'经营报告'});
  assert.deepEqual(equipmentOnly.sections.map(s=>s.key),['equipment']);
  assert.deepEqual(equipmentOnly.series,[]);
  await u('decisions',{question:'哪些批次超出成本'},403);
  await u('preferences',{pins:['finance'],revision:0,density:'standard'},403);
  await u('decisions',{question:'质量趋势'},403);
  await u('decisions',{question:'库存短缺'},403);
  await u('login',identity);
  const report=await u('decisions',{question:'经营报告'});
  assert.ok(report.sections.some(s=>s.key==='cost'));
  for (const path of [
    'workflow','integration','group','energy','telemetry','overview','hr?section=people','performance?section=teams','payroll?section=rates',
    'aps?days=3','plm?section=designs','plm?section=materials',
    'qms?section=tasks','qstandards?section=current','qanalysis?section=loss',
    'equipment?section=assets','spares?section=parts','oee?section=metrics',
    'wms?section=bins',
    'sales?section=orders',
    'delivery?section=orders',
    'receivables?section=balances',
    'profit?section=orders',
    'finance?section=payables',
    'costing?section=batches',
    'sourcing?section=vendors',
    'incoming',
    'planning',
    'transfers',
    'management?from=' + today + '&to=' + today,
    'trace/B-1',
    'production-day',
    'lot-ledger?lot=L-RM01',
    'recalls',
    'events',
    'incidents',
    'catalog?kind=supplierReturns&page=0',
    'catalog?kind=lots&page=0',
  ])
    await u(path);
  for (const path of ['security', 'operations', 'access-log'])
    await u(path, undefined, 403);
  await u('business-preview', {
    device: 'D01',
    items: [{ kind: '客户', name: '范围验收客户' }],
  });
  await u('actions/partner', {
    id: randomUUID(),
    device: 'D01',
    partnerKind: '客户',
    name: '模块验收客户',
  });
  const job = await u('transfers/export', {
    id: randomUUID(),
    kind: '库存明细',
    format: 'xlsx',
  });
  for (let n = 0; n < 60; n++) {
    const t = (await u('transfers')).find((x) => x.id === job.id);
    if (t?.status === '已完成') break;
    assert(n < 59 && t?.status !== '失败', JSON.stringify(t));
    await new Promise((resolve) => setTimeout(resolve, 250));
  }
  staff.setDefaultTimeout(5500);
  staff.on('response', (r) => {
    if (r.url().includes('/api/v1/') && r.status() >= 400)
      errors.push(r.status() + ' ' + r.url());
  });
  await staff.goto(base + '/#planning');
  await staff.locator('nav button').first().waitFor({ state: 'attached' });
  assert.equal(await staff.locator('nav button').count(), menus.length);
  for (const k of menus) {
    await staff.evaluate((key) => {
      location.hash = key;
    }, k);
    await staff.waitForTimeout(125);
    assert((await staff.locator('.content').innerText()).trim().length > 0, k);
    assert.deepEqual(errors, [], k + ' ' + JSON.stringify(errors));
  }
  await u('actions/groupCreate',{id:randomUUID(),device:'D01',name:'拒绝',code:'BAD',parent:'ROOT',factory:false,note:'越权'},403);
  await u('actions/energyRate',{id:randomUUID(),device:'D01',month:'2024-02',kind:'电',normal:1,peak:1,valley:1,hours:'平'.repeat(24),revision:0,note:'动态费率权限'});
  assert.equal((await u('energy?month=2024-02')).state.rates[0].normal,1);
  const order = {
    device: 'D01',
    material: 'RM01',
    due: today,
    supplier: '授权收货',
    zone: '冷库',
    qty: 2,
    note: '仓区验证',
  };
  await u('actions/qSpec',{stage:'IQC',item:'RM01',version:0,enabled:true,samples:1,accept:0,retention:0,tests:[{name:'重量',unit:'g',low:1,high:5}],id:randomUUID(),device:'D01',note:'仓区测试'});
  const cold = await u('actions/poCreate', { ...order, id: randomUUID() });
  const decision = { device: 'D01', po: cold.po, note: '限定仓区检验' };
  await a('actions/poApprove', { ...decision, revision: 1, id: randomUUID() });
  const arrival = await a('actions/poReceive', {
    ...decision,
    revision: 2,
    id: randomUUID(),
    qty: 2,
    made: today,
  });
  assert.equal((await u('incoming?q=' + arrival.lot)).rows.length, 1);
  assert.equal((await u('qms?section=tasks&q='+arrival.lot)).rows.length,1);
  const machine={machine:'MA-SCOPE',line:2,name:'权限设备',model:'TEST',owner:'班组',unit:'箱',ideal:3,inspectDays:1,maintainDays:30,instructions:'联调',protocol:'手工',enabled:true,revision:0,device:'D01',note:'范围验收'};
  await u('actions/machineSave',{...machine,id:randomUUID()});
  const request=await u('actions/repairOpen',{machine:machine.machine,note:'检修',device:'D01',id:randomUUID()});
  await a('actions/repairAssign',{machine:machine.machine,ticket:request.ticket,assignee:identity.login,revision:1,note:'派工',device:'D01',id:randomUUID()});
  const partial = await save('unit', {
    name: '产线权限测试',
    lines: [1],
    zones: ['原料库'],
  });
  await save('member', {
    ...member,
    unit: partial.id,
    password: '',
    revision: 1,
  });
  await u('state', undefined, 401);
  await u('login', identity);
  const subset = await u('state');
  assert.equal((await u('equipment?section=assets&q=MA-SCOPE')).rows.length,0);
  assert.equal((await u('oee?section=entry&q=MA-SCOPE')).rows.length,0);
  await u('actions/repairFinish',{machine:machine.machine,ticket:request.ticket,revision:2,note:'权限验证',device:'D01',id:randomUUID()},403);
  await u('actions/machineSave',{...machine,line:1,revision:1,id:randomUUID()},403);
  assert.equal((await u('qms?section=tasks&q='+arrival.lot)).rows.length,0);
  await u('actions/qInspect',{target:arrival.lot,stage:'IQC',revision:1,readings:[[2]],id:randomUUID(),device:'D01',note:'跨区'},403);
  assert.equal((await u('telemetry?q=MA-SCOPE')).rows.length,0);
  await u('actions/ioBind',{machine:'MA-SCOPE',id:randomUUID(),device:'D01'},403);
  await u('preferences',{pins:['finance'],revision:0,density:'standard'},403);
  await u('decisions',{question:'质量趋势'},403);
  await u('overview',undefined,403);
  await u('actions/overviewAct',{id:randomUUID(),device:'D01'},403);
  await u('hr?section=people',undefined,403);
  await u('payroll?section=rates',undefined,403);
  await u('aps',undefined,403);
  await u('plm?section=current',undefined,403);
  await u('actions/plmCreate',{product:'TEST',name:'测试',id:randomUUID(),device:'D01',note:'越权尝试'},403);
  await u('qanalysis?section=loss',undefined,403);
  await u('qstandards?section=current',undefined,403);
  await u('sourcing?section=vendors', undefined, 403);
  for (const key of ['spares', 'wms', 'sales', 'delivery', 'receivables', 'profit'])
    await u(key + '?section=orders', undefined, 403);
  await u('workflow',undefined,403);
  await u('integration',undefined,403);
  await u('group', undefined, 403);
  await u('energy', undefined, 403);
  await u('costing?section=batches', undefined, 403);
  await u('finance?section=aging', undefined, 403);
  assert.equal((await u('incoming?q=' + arrival.lot)).rows.length, 0);
  await u(
    'actions/incomingCheck',
    {
      device: 'D01',
      id: randomUUID(),
      lot: arrival.lot,
      report: 'QC-XX',
      verdict: '合格',
      note: '跨仓检验',
    },
    403,
  );
  await u('extensions/submit',{...record,id:randomUUID()},403);
  await u('mdm',undefined,403);
  assert(!subset.access.menus.some((k) => model.globalMenus.includes(k)));
  assert(subset.lines.every((l) => l.id === 1));
  assert(!(await u('purchases?q=' + cold.po)).orders?.length);
  await u('actions/poCreate', { ...order, id: randomUUID() }, 403);
  await u(
    'actions/poApprove',
    { device: 'D01', po: cold.po, revision: 1, note: '测试', id: randomUUID() },
    403,
  );
  await u(
    'actions/poReceive',
    {
      device: 'D01',
      po: cold.po,
      revision: 1,
      qty: 1,
      made: today,
      note: '测试',
      id: randomUUID(),
    },
    403,
  );
  await u('actions/poCreate', { ...order, zone: '原料库', id: randomUUID() });
  await u(
    'actions/scannerStart',
    { line: 3, id: randomUUID(), device: 'D01' },
    403,
  );
  await u('planning', undefined, 403);
  await u('trace/B-1', undefined, 403);
  await u('transfers', undefined, 403);
  await u(
    'actions/partner',
    { id: randomUUID(), device: 'D01', partnerKind: '客户', name: '不得入库' },
    403,
  );
  console.log(
    'All business menus verified',
    menus.length,
    'actions mapped',
    model.rules.length,
    'HTTP checks',
    checks,
  );
} finally {
  await browser.close();
}
