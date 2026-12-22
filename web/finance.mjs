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
  const page = await staff('admin', 'finance');
  const area = page.locator('.fin'),
    dlg = area.locator('dialog');
  const row = area.locator('article').filter({ hasText: '金禾原料' }).first();
  await row.waitFor();
  const po = (await row.locator('b').first().innerText()).split(' · ')[1];
  await page.screenshot({ path: '.local/v22-ap.png' });
  await button(row, '登记发票').click();
  await dlg.getByLabel('凭证号').fill('TEST-' + po);
  await dlg.getByLabel('金额').fill('10');
  await dlg.getByLabel('操作说明').fill('核对差额后补票');
  await save(page, 'invoice', '登记发票');
  await button(row, '查看凭证').click();
  await area.getByText('发票 · TEST-' + po).waitFor();
  await button(area, '供应商账龄').click();
  await area.getByText('超过 90 天', { exact: false }).first().waitFor();
  await page.goto(base + '/#costing');
  const batch = area
    .locator('article')
    .filter({ hasText: '实际成本 ¥35.00' })
    .first();
  await batch.locator('summary').click();
  await batch.getByText(/试制原料/).waitFor();
  await page.screenshot({ path: '.local/v22-batch.png' });
  await button(area, '工单汇总').click();
  await area
    .getByText(/实际成本 ¥35.00/)
    .first()
    .waitFor();
  await button(area, '移动均价').click();
  await area
    .getByText(/移动均价 ¥15.000000/)
    .first()
    .waitFor();
  await button(area, '加工费用').click();
  const fee = area.locator('article').filter({ hasText: '人工 ¥4.00' }).first();
  await button(fee, '修改加工费').click();
  await page.setViewportSize({ width: 390, height: 844 });
  await dlg.getByLabel('本批人工总额').fill('6');
  await dlg.getByLabel('操作说明').fill('复核实际工时');
  assert(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth,
    ),
  );
  await page.screenshot({ path: '.local/v22-mobile.png' });
  await save(page, 'costInput', '保存成本资料');
  await button(area, '执行核算').click();
  await save(page, 'costRun', '执行核算');
  await area
    .getByText(/实际成本 ¥37.00/)
    .first()
    .waitFor();
  await area.getByLabel('核算版本').selectOption({ index: 2 });
  await area
    .getByText(/实际成本 ¥35.00/)
    .first()
    .waitFor();
  assert.deepEqual(errors, []);
  console.log(
    'Finance UI passed: invoice, AP journal, aging, moving price, 390px cost update and immutable snapshots',
  );
} finally {
  await browser.close();
}
