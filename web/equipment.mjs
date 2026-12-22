import { chromium } from './browser.mjs';
import assert from 'node:assert/strict';
const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5281');
const browser = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
});
const errors = [];
async function staff(login, path) {
  const page = await browser.newPage({
    viewport: { width: 1440, height: 940 },
  });
  page.setDefaultTimeout(7000);
  page.on('pageerror', (e) => errors.push(e.message));
  const res = await page.request.post(base + '/api/v1/login', {
    headers: { 'X-Mes': '1' },
    data: { login },
  });
  assert.equal(res.status(), 200);
  await page.goto(base + '/#' + path);
  return page;
}
const button = (page, name) => page.getByRole('button', { name, exact: true });
async function save(page, action, name) {
  const dlg = page.locator('dialog:modal');
  const response = page.waitForResponse((r) =>
    r.url().endsWith('/actions/' + action),
  );
  await button(dlg, name).click();
  const r = await response;
  assert.equal(r.status(), 200, (await r.text()).slice(0, 150));
  await dlg.waitFor({ state: 'hidden' });
  return (await r.json()).data;
}
try {
  const page = await staff('admin', 'equipment');
  const desk = page.locator('.equipment'),
    dlg = desk.locator('dialog');
  const tab = async (name) => button(desk.locator('.switcher'), name).click();
  const type = (key, value) => dlg.getByLabel(key).fill(value);
  const submit = async (k, note = '设备联调') => {
    await type('操作说明', note);
    return save(page, k, '确认提交');
  };
  await button(desk, '新增设备').click();
  await type('设备编码', 'EQ-052');
  await type('设备名称', '卧式封口机');
  await type('型号', 'FH-220');
  await type('负责人', '二班');
  await type('理想节拍', '15');
  await type('点检及保养要求', '检查温控及传动带');
  await submit('machineSave');
  const asset = desk.locator('article').filter({ hasText: 'EQ-052' });
  await button(asset, '登记点检').click();
  await submit('serviceLog', '温控正常');
  await button(asset, '故障报修').click();
  await dlg
    .getByLabel('是否同时停机')
    .selectOption({ label: '从现在起记录故障停机' });
  const { ticket } = await submit('repairOpen', '传动带打滑');
  await button(desk, '维修派工').click();
  await type('维修人员登录账号', 'admin');
  await submit('repairAssign');
  await button(desk, '维修完工').click();
  await submit('repairFinish', '已更换传动带并试机');
  await desk.getByText('待验收', { exact: true }).waitFor();
  const leader = await staff('leader', 'equipment');
  await button(leader.locator('.switcher'), '维修工单').click();
  await button(
    leader.locator('article').filter({ hasText: ticket }),
    '维修验收',
  ).click();
  await leader
    .locator('dialog:modal')
    .getByLabel('操作说明')
    .fill('空载复机合格');
  await save(leader, 'repairAccept', '确认提交');
  await leader
    .locator('article')
    .filter({ hasText: ticket })
    .getByText('已验收')
    .waitFor();
  await tab('设备档案');
  await button(asset, '登记停机').waitFor();
  await page.screenshot({ path: '.local/v25-assets.png' });
  await tab('设备履历');
  await desk.getByText('EQ-052 · 维修验收', { exact: false }).first().waitFor();
  await page.goto(base + '/#spares');
  await button(desk, '入库').click();
  await type('凭证号', 'UI-25');
  await submit('sparePost');
  await desk.getByText(/UI-25/).first().waitFor();
  await page.goto(base + '/#oee');
  await desk.getByText('63.33%', { exact: true }).waitFor();
  await page.screenshot({ path: '.local/v25-oee.png' });
  await tab('停机分析');
  await desk.getByText('20 分钟', { exact: true }).waitFor();
  await tab('产量登记');
  await button(asset, '登记班次产量').click();
  await dlg
    .locator('input[type=datetime-local]')
    .first()
    .evaluate((el) => el.value);
  await dlg.getByText(/本班已确认报工/).waitFor();
  await type('总产量', '1200');
  await type('不良数量', '24');
  await submit('oeeSave');
  await desk.getByText('40.83%', { exact: true }).waitFor();
  await page.setViewportSize({ width: 390, height: 844 });
  assert(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth,
    ),
  );
  await page.screenshot({ path: '.local/v25-mobile.png' });
  await button(desk, '查看版本').click();
  await desk
    .getByText(/设备联调/)
    .first()
    .waitFor();
  assert.deepEqual(errors, []);
  console.log(
    'Equipment UI passed: machine, service, repair assignment, separate acceptance, recovery, spares, OEE and mobile',
  );
} finally {
  await browser.close();
}
