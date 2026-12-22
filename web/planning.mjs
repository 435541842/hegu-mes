import { chromium } from './browser.mjs';
import assert from 'node:assert/strict';
import { unzipSync, strFromU8 } from 'fflate';
import { readFileSync } from 'node:fs';
const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5281');
const browser = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
  args: [
    '--disable-background-timer-throttling',
    '--disable-renderer-backgrounding',
  ],
});
const page = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
const errors = [];
page.on('pageerror', (e) => errors.push(e.message));
page.setDefaultTimeout(14000);
try {
  const click = (parent, name) =>
    parent.getByRole('button', { name, exact: true }).click();
  await page.goto(base + '/#orders');
  await click(page, '生产计划');
  const plan = page.locator('.planning'),
    tabs = plan.locator('.tabs'),
    dialog = plan.locator('dialog');
  const initial = await (
    await page.request.get(base + '/api/v1/planning?days=7')
  ).json();
  const expected =
    5 +
    initial.jobs
      .filter((x) => x.job.line === 13 && x.job.day <= initial.today)
      .reduce((sum, x) => sum + x.job.boxes, 0);
  const capacity = expected + 3;
  await click(tabs, '销售订单');
  await plan.getByText('禾谷便利店', { exact: false }).first().waitFor();
  await plan
    .getByText(/超过交期/)
    .first()
    .waitFor();
  await click(plan.locator('.spread').first(), '销售订单');
  await dialog.getByLabel('客户名称').fill('华南连锁超市');
  await dialog.getByLabel('生产配方').selectOption('P18');
  await dialog.getByLabel('数量（箱）').fill('12');
  await click(dialog, '确认新增销售订单');
  const row = plan.locator('tbody tr').filter({ hasText: '华南连锁超市' });
  await click(row, '排产');
  await dialog.getByLabel('生产线').selectOption('13');
  await dialog.getByLabel('数量（箱）').fill('5');
  await click(dialog, '确认排产下单');
  await dialog.waitFor({ state: 'hidden' });
  await click(tabs, '销售订单');
  await row.getByText(/13 号线/).waitFor();
  assert.equal((await row.locator('td').nth(4).innerText()).trim(), '7');
  await click(tabs, '排产与齐套');
  const q = plan.getByLabel('计划搜索');
  await q.fill('P18');
  await plan.getByRole('button', { name: '用料', exact: true }).first().click();
  await plan
    .locator('.detail')
    .getByText(/脆燕麦/)
    .first()
    .waitFor();
  await page.locator('.toast').waitFor({ state: 'hidden' });
  await page.screenshot({ path: '.local/v18-plan.png' });
  await click(tabs, '物料需求');
  await plan.getByText(/采购 22 袋/).waitFor();
  await q.fill('18');
  await plan.getByText(/采购 22 袋/).waitFor();
  await page.screenshot({ path: '.local/v18-materials.png',fullPage:true });
  const pending = page.waitForEvent('download');
  await click(plan, '导出需求');
  const file = await pending;
  await file.saveAs('.local/v18-plan.xlsx');
  const xml = strFromU8(
    unzipSync(readFileSync(await file.path()))['xl/worksheets/sheet1.xml'],
  );
  assert(
    xml.includes('建议采购') && xml.includes('S18') && xml.includes('净缺口'),
  );
  await click(tabs, '产线负荷');
  await plan.getByText('超 1 箱', { exact: true }).waitFor();
  await click(plan, '设置产能');
  await dialog.getByLabel('生产线').selectOption('13');
  await dialog.getByLabel(/当日产能/).fill(String(capacity));
  await click(dialog, '确认维护日产能');
  const line = plan.locator('.load tbody tr').filter({ hasText: '13 号线' });
  await line
    .getByText(Math.round((expected * 100) / capacity) + '%', { exact: true })
    .waitFor();
  assert(
    (await line.locator('td').first().innerText()).includes(
      expected + ' / ' + capacity,
    ),
  );
  await page.locator('.toast').waitFor({ state: 'hidden' });
  await page.screenshot({ path: '.local/v18-lines.png',fullPage:true });
  await page.setViewportSize({ width: 390, height: 844 });
  await click(tabs, '物料需求');
  assert(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth,
    ),
  );
  await q.fill('18')
  await plan.getByText(/采购 22 袋/).waitFor()
  await page.screenshot({ path: '.local/v18-phone.png',fullPage:true });
  await click(tabs, '配方标准');
  const product = plan.locator('tr').filter({ hasText: 'P18' }).first();
  await click(product, '维护标准');
  assert(
    (await dialog.locator('input[type=number]').first().isEditable()) === false,
  );
  await page.keyboard.press('Escape');
  assert.deepEqual(errors, []);
  console.log(
    'Planning browser passed: sales, split schedule, BOM drilldown, shortage XLSX, load warning and mobile',
  );
} catch (e) {
  console.error((await page.locator('body').innerText()).slice(-500));
  await page.screenshot({ path: '.local/v18-failed.png' });
  throw e;
} finally {
  await browser.close();
}
