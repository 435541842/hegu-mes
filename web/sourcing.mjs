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
  const buyer = await staff('leader', 'sourcing');
  const area = buyer.locator('.supply'),
    dialog = area.locator('dialog');
  const name = '临江谷物示范场';
  const today = (
    await (
      await buyer.request.get(base + '/api/v1/state', {
        headers: { 'X-Mes': '1' },
      })
    ).json()
  ).today;
  const next = new Date(Date.parse(today) + 86400000 * 8)
    .toISOString()
    .slice(0, 10);
  const type = (key, v) => dialog.getByLabel(key).fill(v);
  async function submit(page, k, title) {
    await page
      .locator('.supply dialog')
      .getByLabel('操作说明')
      .fill('样品确认，送货到仓');
    return save(page, k, title);
  }
  await button(area, '新增供应商').click();
  await type('供应商全称', name);
  await type('联系人', '陈经理');
  await type('联系电话', '000-00000000');
  await type('资质证号', 'HG-DEMO-21');
  await type('资质有效至', next);
  await submit(buyer, 'vendorSave', '保存档案');
  await area.getByText(name, { exact: true }).waitFor();
  await buyer.screenshot({ path: '.local/v21-vendors.png' });
  await button(area, '询价比价').click();
  await area
    .getByText('询价中', { exact: true })
    .first()
    .waitFor()
    .catch(() => {});
  await button(area, '发起询价').click();
  await dialog.getByLabel('外购物料').selectOption('RM01');
  await type('询价数量', '15');
  const { inquiry } = await submit(buyer, 'inquire', '发起询价');
  const item = area.locator('article').filter({ hasText: inquiry });
  await button(item, '登记报价').click();
  await dialog.getByLabel('报价供应商').selectOption(name);
  await type('含税到仓单价', '12.35');
  await type('报价有效至', next);
  await submit(buyer, 'quote', '登记报价');
  await button(item, '选用并提单').waitFor();
  await buyer.screenshot({ path: '.local/v21-quotes.png' });
  await button(item, '选用并提单').click();
  const { po } = await submit(buyer, 'poCreate', '提交采购');
  const row = (page) =>
    page.locator('.purchases tbody tr').filter({ hasText: po }).first();
  const reviewer = await staff('admin', 'purchase');
  await button(row(reviewer), '批准采购').click();
  const purchase = reviewer.locator('.purchases dialog');
  await purchase.getByLabel('操作说明').fill('已复核');
  await save(reviewer, 'poApprove', '批准采购');
  await button(row(reviewer), '到货入库').click();
  await purchase.getByLabel('操作说明').fill('足量入库');
  const { lot } = await save(reviewer, 'poReceive', '到货入库');
  const qc = await staff('qc', 'incoming');
  await qc.setViewportSize({ width: 390, height: 844 });
  const line = qc.locator('.supply article').filter({ hasText: lot });
  await button(line, '检验判定').click();
  await qc.getByLabel('检验报告编号').fill('QC-SAMPLE-21');
  await qc.getByLabel('整批判定').selectOption('合格');
  assert(
    await qc.evaluate(() => document.documentElement.scrollWidth <= innerWidth),
  );
  assert((await qc.locator('.supply dialog h2').boundingBox()).height < 42);
  assert(
    (await area.locator('article .supply-row').first().boundingBox()).width >
      400,
  );
  await qc.screenshot({ path: '.local/v21-check.png' });
  await submit(qc, 'incomingCheck', '提交检验');
  await button(area, '采购对账').click();
  const check = area.locator('article').filter({ hasText: po });
  await button(check, '登记对账').click();
  await type('对账单号', 'BILL-TEST');
  await type('供应商对账金额', '185.25');
  await submit(buyer, 'matchBill', '登记对账');
  await check.getByText('已核对').waitFor();
  await check.locator('summary').click();
  await buyer.screenshot({ path: '.local/v21-bills.png' });
  await button(area, '供应商绩效').click();
  await area.getByText(name, { exact: true }).waitFor();
  await button(area, '采购价格历史').click();
  await area.getByText(new RegExp(po)).first().waitFor();
  assert.deepEqual(errors, []);
  console.log(
    'Sourcing UI passed: vendor, RFQ, price, approval, 390px inspection, supplier performance and bill',
  );
} finally {
  await browser.close();
}
