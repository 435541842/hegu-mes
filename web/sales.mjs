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
  const page = await staff('admin', 'sales');
  const desk = page.locator('.salesdesk'),
    dlg = desk.locator('dialog');
  const tab = async (name) => button(desk.locator('.switcher'), name).click();
  const type = (key, value) => dlg.getByLabel(key).fill(value);
  const submit = async (k, title) => {
    await type('操作说明', '门店验收');
    return save(page, k, title);
  };
  const name = '禾谷示范门店';
  await tab('客户档案');
  await button(desk, '新增客户').click();
  await type('客户全称', name);
  await type('联系人', '周店长');
  await type('电话', '000-0000');
  await type('收货地址', '示范园区 1 号');
  await type('信用额度', '5000');
  await submit('customerSave', '保存客户');
  await desk.getByText(name, { exact: true }).waitFor();
  await tab('销售价格');
  await button(desk, '新增价格').click();
  await dlg.getByLabel('客户').selectOption(name);
  const opt = dlg
    .getByLabel('销售产品')
    .locator('option')
    .filter({ hasText: '原麦脆片' })
    .first();
  const product = await opt.getAttribute('value');
  await dlg.getByLabel('销售产品').selectOption(product);
  await type('每箱单价', '23.5');
  await submit('salesPrice', '发布价格');
  await tab('销售订单');
  await button(desk, '新建销售单').click();
  await dlg.getByLabel('客户').selectOption(name);
  await dlg.getByLabel('销售产品').selectOption(product);
  await type('订单数量', '10');
  const { sale } = await submit('sell', '确认销售单');
  await desk.getByText(new RegExp(sale)).first().waitFor();
  await page.screenshot({ path: '.local/v23-sales.png' });
  await page.goto(base + '/#delivery');
  await tab('出货明细');
  const row = desk.locator('article').filter({ hasText: '南岭商行' }).first();
  await button(row, '登记退换货').click();
  await dlg.getByLabel('退换类型').selectOption('换货');
  await type('凭证号', 'TEST-RT-' + sale);
  await submit('salesReturn', '登记退换货');
  await button(desk, '补发 1 箱').waitFor();
  await page.goto(base + '/#profit');
  await desk.getByText('毛利 ¥30.00', { exact: true }).first().waitFor();
  await page.screenshot({ path: '.local/v23-profit.png' });
  await tab('客户毛利');
  await button(desk, '查看订单').first().click();
  await desk.getByText('50%', { exact: true }).first().waitFor();
  await page.goto(base + '/#receivables');
  await button(desk, '登记收款').first().click();
  await page.setViewportSize({ width: 390, height: 844 });
  await type('金额', '10');
  await type('凭证号', 'TEST-AR-' + sale);
  assert(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth,
    ),
  );
  await page.screenshot({ path: '.local/v23-receive.png' });
  await submit('collection', '登记收退款');
  await desk.getByText(new RegExp('TEST-AR-' + sale)).waitFor();
  await tab('信用预警');
  await desk.getByText(name, { exact: true }).waitFor();
  assert.deepEqual(errors, []);
  console.log(
    'Sales UI passed: customer, pricing, sale, return, margin drilldown, credit and mobile collection',
  );
} finally {
  await browser.close();
}
