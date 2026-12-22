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
  await page.addInitScript(() =>
    Object.defineProperty(navigator, 'onLine', { get: () => false }),
  );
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
  const body = await r.json();
  return body.data ?? body;
}

try {
  const page = await staff('admin', 'wms'),
    desk = page.locator('.storage'),
    dlg = desk.locator('dialog:modal');
  const tab = (name) => button(desk.locator('.switcher'), name).click();
  const item = (code) =>
    desk.locator('article').filter({ hasText: code }).first();
  const fill = (name, value) => dlg.getByLabel(name).fill(value);
  const submit = async (action, title) => {
    await fill('操作说明', '仓储扫码复核');
    return save(page, action, title);
  };
  await tab('库位地图');
  await desk
    .locator('.tiles button')
    .filter({ hasText: 'A-04' })
    .filter({ hasText: '受限' })
    .waitFor();
  await page.screenshot({ path: '.local/v32-map.png' });
  await desk.locator('.tiles button').filter({ hasText: 'A-02' }).click();
  await item('PT-01').waitFor();
  await tab('库位管理');
  await button(item('A-07'), '补货规则').click();
  await fill('物料编码', 'S32');
  await fill('补货下限', '2');
  await fill('目标库存', '9');
  await submit('wmsRule', '保存补货规则');
  await item('A-07')
    .getByText(/低库存/)
    .waitFor();
  await tab('智能补货');
  await item('A-05').getByText(/整托/).waitFor();
  await page.screenshot({ path: '.local/v32-replenish.png' });
  await button(item('A-05'), 'AGV 补货').click();
  await fill('托盘码', 'PT-01');
  await fill('原库位', 'A-02');
  await fill('目标库位', 'A-06');
  await fill('操作说明', '错误目标拦截');
  await button(dlg, '派发任务').click();
  await dlg.getByText(/请复扫建议/).waitFor();
  await fill('目标库位', 'A-05');
  const job = await submit('wmsTask', '派发任务');
  await item('待领取').waitFor();
  const claim = crypto.randomUUID();
  async function gateway(extra) {
    const r = await page.request.post(base + '/api/v1/wms/gateway', {
      headers: {
        'X-Mes': '1',
        Authorization: 'Bearer ' + process.env.WH_TEST_KEY,
      },
      data: { claim, warehouse: '中央仓', channel: 'AGV', ...extra },
    });
    assert.equal(r.status(), 200);
    const body = await r.json();
    return body.data ?? body;
  }
  assert.equal((await gateway({})).job.task, job.task);
  await gateway({ task: job.task, success: true, observed: 'PT-01' });
  await tab('仓储任务');
  await item('待扫码确认').waitFor();
  await page.screenshot({ path: '.local/v32-jobs.png' });
  await page.setViewportSize({ width: 390, height: 844 });
  await button(item('待扫码确认'), '扫码确认').click();
  await fill('托盘码', 'PT-01');
  await fill('原库位', 'A-02');
  await fill('目标库位', 'A-05');
  await submit('wmsMove', '整托移库');
  await item('已确认').waitFor();
  await tab('库位地图');
  await desk
    .locator('.tiles button')
    .filter({ hasText: 'A-05' })
    .filter({ hasText: '满位' })
    .waitFor();
  assert(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth,
    ),
  );
  await page.locator('.toast').waitFor({ state: 'hidden' });
  await page.screenshot({ path: '.local/v32-mobile.png', fullPage: true });
  await tab('智能补货');
  await item('A-05').getByText(/正常/).waitFor();
  const viewer = await staff('viewer', 'wms');
  await button(viewer.locator('.storage .switcher'), '智能补货').click();
  await viewer.locator('.storage article').first().waitFor();
  assert.equal(await button(viewer, '修改规则').count(), 0);
  assert.deepEqual(errors, []);
  console.log(
    'Smart WMS browser passed: rack map, policy, replenishment, wrong destination block, live gateway, mobile confirmation, read-only viewer',
  );
} finally {
  await browser.close();
}
