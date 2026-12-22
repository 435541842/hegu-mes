import { chromium } from './browser.mjs';
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5281');
const browser = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
});
const button = (page, name) => page.getByRole('button', { name, exact: true });
const errors = [];
const headers = { 'X-Mes': '1' };
const compact = { width: 390, height: 844 };
async function login(page, login) {
  assert.equal(
    (
      await page.request.post(base + '/api/v1/login', {
        headers,
        data: { login },
      })
    ).status(),
    200,
  );
}
async function call(page, cmd, data) {
  const res = await page.request.post(base + '/api/v1/' + cmd, {
    headers,
    data,
  });
  assert.equal(res.status(), 200, (await res.text()).slice(0, 140));
  return res.json();
}
try {
  const lead = await browser.newPage(),
    admin = await browser.newPage({ viewport: { width: 1440, height: 945 } });
  await login(lead, 'leader');
  const today = (await (await lead.request.get(base + '/api/v1/state')).json())
    .today;
  const { po } = await call(lead, 'actions/poCreate', {
    device: 'D01',
    id: randomUUID(),
    material: 'RM03',
    supplier: '测试合作农场',
    zone: '原料库',
    qty: 4,
    price: 2.3,
    note: '移动验收',
    due: today,
  });
  assert.equal(
    (await (await lead.request.get(base + '/api/v1/pda/inbox')).json()).pending,
    0,
  );
  await login(admin, 'admin');
  await admin.goto(base + '/#pda');
  await button(admin, '终端管理').click();
  await button(admin, '登记终端').click();
  const modal = admin.locator('dialog:modal');
  await modal.getByLabel('设备编号').fill('TEST36');
  await modal.getByLabel('设备名称').fill('质检终端');
  await modal.getByLabel('操作原因').fill('现场验收');
  await button(modal, '确认登记终端').click();
  const code = await modal.locator('output').innerText();
  await button(modal, '已保存激活码').click();
  const mobile = await browser.newPage({
    viewport: compact,
    userAgent: 'HeguPDA/30600 HeguModel/Test',
  });
  mobile.setDefaultTimeout(5500);
  mobile.on('pageerror', (e) => errors.push(e.message));
  mobile.on('dialog', (d) => d.accept());
  await mobile.goto(base + '/#pda');
  await mobile.getByLabel('整机激活码').fill(code);
  await button(mobile, '激活本机').click();
  await button(mobile, '进入本地演示').click();
  await button(mobile, '采购待审批 1 笔').waitFor();
  await mobile.screenshot({ path: '.local/v36-home.png' });
  assert(
    await mobile.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth,
    ),
  );
  await button(mobile, '采购待审批 1 笔').click();
  const row = mobile
    .locator('.purchases tbody tr')
    .filter({ hasText: po })
    .first();
  await button(row, '批准采购').click();
  const dlg = mobile.locator('.purchases dialog');
  await dlg.getByLabel('操作说明').fill('移动复核通过');
  await mobile.screenshot({ path: '.local/v36-approval.png' });
  await button(dlg, '批准采购').click();
  await dlg.waitFor({ state: 'hidden' });
  await button(mobile, '移动工作台').first().click();
  await button(mobile, '待收货 1 笔').click();
  await button(row, '到货入库').click();
  await dlg.getByLabel('实收数量').fill('4');
  await dlg.getByLabel('操作说明').fill('全部验收合格');
  await button(dlg, '到货入库').click();
  await dlg.waitFor({ state: 'hidden' });
  await button(mobile, '移动工作台').first().click();
  await mobile.getByLabel('扫描单号或批号').fill('RM03');
  const wms = mobile.waitForResponse(
    (r) => r.url().includes('/wms?') && r.url().includes('RM03'),
  );
  await button(mobile, '扫码上架').click();
  assert.equal((await wms).status(), 200);
  await mobile.context().setOffline(true);
  await mobile.reload({ waitUntil: 'domcontentloaded' });
  await mobile.getByText('离线模式', { exact: true }).first().waitFor();
  await mobile.goto(base + '/#pda');
  await button(mobile, '扫码投料').waitFor();
  assert(await button(mobile, '扫码上架').isDisabled());
  await mobile.context().setOffline(false);
  await mobile.reload();
  await button(mobile, '扫码上架').waitFor();
  await button(admin, '查询').first().click();
  const card = admin.locator('.pdaDesk article').filter({ hasText: 'TEST36' });
  await card.getByText('在线', { exact: true }).waitFor();
  await admin.screenshot({ path: '.local/v36-fleet.png' });
  await button(card, '停用终端').click();
  await modal.getByLabel('操作原因').fill('测试完成');
  await button(modal, '确认停用终端').click();
  await card.getByText('已停用', { exact: true }).waitFor();
  await mobile.getByTitle('刷新', { exact: true }).first().click();
  await mobile.getByLabel('整机激活码').waitFor();
  assert.deepEqual(errors, []);
  console.log(
    'Mobile registration, inbox, approval, receipt, barcode, cached workspace, revocation passed',
  );
} finally {
  await browser.close();
}
