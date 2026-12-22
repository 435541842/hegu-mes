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

async function period(page) {
  await button(page, '月度分摊与结转').click();
  const input = page.getByLabel('核算月份');
  await page.locator('.period .panel').waitFor();
  await input.fill('2024-03');
  await input.dispatchEvent('change');
  await page
    .locator('.panel')
    .getByText(/2024-03/)
    .waitFor();
  return page.locator('.period');
}
try {
  const page = await staff('admin', 'costing');
  const desk = await period(page);
  const dlg = page.locator('dialog:modal');
  const submit = async (action, name) => {
    await dlg.getByLabel('操作说明').fill('核对工单与成本明细');
    return save(page, action, name);
  };
  await button(desk, '登记分摊费用').click();
  await dlg.getByLabel('分摊依据').selectOption('产量');
  await dlg.getByLabel('设备折旧').fill('9.99');
  await submit('costPool', '保存月度分摊');
  await desk.getByText(/费用或批次已变化/).waitFor();
  assert(await button(desk, '月末结转').isDisabled());
  await button(desk, '执行核算').click();
  await submit('costRun', '执行核算');
  await desk
    .locator('.totals')
    .getByText(/160\.01/)
    .waitFor();
  await button(desk, '月末结转').click();
  await submit('costClose', '确认结转');
  await desk.getByText(/2024-03 · 已结转/).waitFor();
  await page.locator('.toast').waitFor({ state: 'hidden' });
  await page.screenshot({ path: '.local/v33-month.png' });
  const voucher = desk.locator('.voucher').first();
  await voucher.locator('summary').click();
  await voucher.getByText('生产成本-折旧').waitFor();
  await voucher.scrollIntoViewIfNeeded();
  await page.screenshot({ path: '.local/v33-voucher.png' });
  await page.setViewportSize({ width: 390, height: 844 });
  await desk.locator('.panel').scrollIntoViewIfNeeded();
  assert(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth,
    ),
  );
  await page.screenshot({ path: '.local/v33-mobile.png' });
  await button(desk, '反结本月').click();
  await submit('costReopen', '反结并冲销');
  await desk.getByText(/2024-03 · 已反结/).waitFor();
  await desk
    .locator('.voucher')
    .first()
    .getByText(/冲销原凭证/)
    .waitFor();
  await button(desk, '查看耗用和差异').first().click();
  await page
    .locator('article')
    .filter({ hasText: 'CP-33-1' })
    .getByText('物料耗用及损耗')
    .click();
  await page
    .getByText(/包材超耗率 9.09/)
    .first()
    .waitFor();
  const viewer = await staff('viewer', 'costing');
  const read = await period(viewer);
  assert.equal(await button(read, '登记分摊费用').count(), 0);
  assert.equal(await button(read, '月末结转').count(), 0);
  assert.deepEqual(errors, []);
  console.log(
    'Period UI passed: allocation, calculation, close, voucher, reversal, loss, viewer and 390px',
  );
} finally {
  await browser.close();
}
