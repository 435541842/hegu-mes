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
  const dlg = page.locator('.purchases dialog');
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
  const planner = await staff('leader', 'planning');
  await button(planner, '物料需求')
    .first()
    .waitFor({ timeout: 1600 })
    .catch(() => {});
  await planner
    .locator('.planning button')
    .filter({ hasText: '物料需求' })
    .first()
    .click();
  await planner
    .locator('.planning tr')
    .filter({ hasText: 'RM20' })
    .getByText('转采购单')
    .click();
  const dialog = planner.locator('.purchases dialog');
  await dialog.getByLabel('供应商').fill('谷物供应中心');
  assert.equal(await dialog.getByLabel('订购数量').inputValue(), '10');
  await dialog.getByLabel('单价').fill('3.25');
  await planner.screenshot({ path: '.local/v20-request.png' });
  const { po } = await save(planner, 'poCreate', '提交采购');
  const row = (page) =>
    page.locator('.purchases tbody tr').filter({ hasText: po }).first();
  await row(planner).waitFor();
  assert.equal(await button(row(planner), '批准采购').count(), 0);
  const admin = await staff('admin', 'purchase');
  await button(row(admin), '批准采购').click();
  await admin
    .locator('.purchases dialog')
    .getByLabel('操作说明')
    .fill('已核实交期与数量');
  await save(admin, 'poApprove', '批准采购');
  const warehouse = await staff('warehouse', 'purchase');
  await button(row(warehouse), '到货入库').click();
  const receive = warehouse.locator('.purchases dialog');
  await receive.getByLabel('实收数量').fill('3');
  await receive.getByLabel('操作说明').fill('第一车验收合格');
  await warehouse.setViewportSize({ width: 390, height: 844 });
  await warehouse.screenshot({ path: '.local/v20-mobile.png' });
  assert(
    await warehouse.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth,
    ),
  );
  const { lot } = await save(warehouse, 'poReceive', '到货入库');
  await warehouse.setViewportSize({ width: 1440, height: 940 });
  await row(warehouse).getByText('部分到货').waitFor();
  await button(warehouse, '打印物料标签').click();
  await warehouse.locator('.sticker').getByText(lot).waitFor();
  await warehouse.keyboard.press('Escape');
  await warehouse.reload();
  await button(row(warehouse), po).click();
  await warehouse
    .locator('.history')
    .getByText(lot, { exact: false })
    .first()
    .waitFor();
  await warehouse.screenshot({ path: '.local/v20-purchase.png' });
  assert.deepEqual(errors, []);
  console.log(
    'Purchasing UI passed: MRP proposal, cross-user approval, 390px receiving, labels and history',
  );
} catch (e) {
  for (const c of browser.contexts())
    for (const page of c.pages())
      console.log(
        page.url(),
        (await page.locator('body').innerText()).slice(-210),
      );
  console.log(errors);
  throw e;
} finally {
  await browser.close();
}
