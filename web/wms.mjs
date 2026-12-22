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
  // Emulate a LAN-only terminal. Network requests must still reach the server.
  await page.addInitScript(() => Object.defineProperty(navigator, 'onLine', {get: () => false}));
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
  const page = await staff('admin', 'wms');
  const desk = page.locator('.storage'),
    dlg = desk.locator('dialog');
  const tab = async (name) => button(desk.locator('.switcher'), name).click();
  const type = (key, value) => dlg.getByLabel(key).fill(value);
  const submit = async (k, title) => {
    await type('操作说明', '扫码联调');
    await save(page, k, title);
  };
  await button(desk, '新增库位').click();
  await type('库位码', 'D-09');
  await type('仓库名称', '三号仓');
  await type('区域', '常温区');
  await type('货架', 'D排');
  await submit('wmsBin', '保存库位');
  await desk.getByText('D-09 · 原料库').waitFor();
  await tab('暂存与上架');
  const target = desk.locator('article').filter({ hasText: 'WMS-L02' });
  await button(target, '扫码上架').click();
  await type('托盘码', 'PL-009');
  await type('目标库位', 'D-09');
  await type('作业数量', '1');
  await submit('wmsPut', '扫码上架');
  await desk.getByText('PL-009 · 高筋粉').waitFor();
  await tab('托盘库存');
  const pallet = desk.locator('article').filter({ hasText: 'PL-009' });
  await pallet.waitFor();
  await page.screenshot({ path: '.local/v24-pallets.png' });
  await button(pallet, '整托移库').click();
  await type('托盘码', 'PL-009');
  await type('原库位', 'wrong');
  await type('目标库位', 'A-01');
  await type('操作说明', '调拨');
  await button(dlg, '整托移库').click();
  await dlg.getByText(/原库位与选中记录不符/).waitFor();
  await type('原库位', 'D-09');
  await submit('wmsMove', '整托移库');
  await pallet.getByText('A-01', { exact: true }).waitFor();
  await tab('循环盘点');
  await button(pallet, '托盘盘点').click();
  await type('托盘码', 'PL-009');
  await type('原库位', 'A-01');
  await type('实盘数量', '1');
  await submit('wmsCount', '托盘盘点');
  await desk.getByText('相符', { exact: true }).waitFor();
  await tab('容量分析');
  await desk.getByText(/三号仓/).waitFor();
  await page.screenshot({ path: '.local/v24-capacity.png' });
  await tab('物料周转');
  await desk.getByText('M24 · 高筋粉').waitFor();
  await page.setViewportSize({ width: 390, height: 844 });
  await tab('拣货路径');
  await button(pallet, '拣货下架').click();
  await type('托盘码', 'PL-009');
  await type('原库位', 'A-01');
  await type('作业数量', '0.5');
  assert(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth,
    ),
  );
  await page.screenshot({ path: '.local/v24-pick.png' });
  await submit('wmsPick', '拣货下架');
  await desk.getByText('PL-009 · 拣货下架').waitFor();
  await page.context().setOffline(true);
  await page.evaluate(() => window.dispatchEvent(new Event('offline')));
  await desk.getByText(/仓储作业须联网/).waitFor();
  assert.equal(await button(desk,'新增库位').isEnabled(),false);
  await page.context().setOffline(false);
  await page.evaluate(() => window.dispatchEvent(new Event('online')));
  await desk.getByText(/仓储作业须联网/).waitFor({state:'hidden'});
  const viewer = await staff('viewer', 'wms');
  await viewer.locator('.storage article').first().waitFor();
  assert.equal(await viewer.locator('.storage .primary:visible').count(), 0);
  assert.deepEqual(errors, []);
  console.log(
    'WMS UI passed: bins, put, incorrect scan, transfer, count, turnover, mobile picking and viewer',
  );
} finally {
  await browser.close();
}
