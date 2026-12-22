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
async function staff(login, path, base = process.env.BASE) {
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
  const home = await staff('admin', 'group');
  const branch = await staff('admin', 'group', 'http://127.0.0.1:5286');
  const wait = async (p) =>
    p.getByText('正在核对工厂数据…').waitFor({ state: 'hidden' });
  const screen = async (p, name) => {
    await button(p.locator('.groupDesk'), name).click();
    await wait(p);
  };
  const submit = async (p, action) => {
    const refresh = p.waitForResponse((r) =>
      r.url().includes('/api/v1/group?'),
    );
    await p.locator('dialog:modal').getByLabel('操作说明').fill('集团页面测试');
    await save(p, action, '确认提交');
    await refresh;
    await wait(p);
  };
  await home.getByRole('heading', { name: '工厂经营对比' }).waitFor();
  await branch.getByText('当前入口 · 东区工厂 / EAST').waitFor();
  assert.equal(await button(branch, '新建组织或工厂').count(), 0);
  await home.screenshot({ path: '.local/v35-dashboard.png' });
  const download = home.waitForEvent('download');
  await screen(home, '导出对比');
  await (await download).saveAs('.local/v35-group.xlsx');
  await screen(home, '组织与授权');
  await screen(home, '新建组织或工厂');
  const dialog = home.locator('dialog:modal');
  await dialog.getByLabel('节点类型').selectOption({ label: '组织' });
  await dialog.getByLabel('节点编码').fill('UNIT35');
  await dialog.getByLabel('节点名称').fill('运营中心事业部');
  await submit(home, 'groupCreate');
  await home.getByText(/运营中心事业部 · UNIT35/).waitFor();
  await screen(home, '产能协调');
  await home.getByText('余量 20', { exact: true }).waitFor();
  await screen(home, '跨厂单据');
  await screen(home, '下发标准');
  await dialog.getByLabel('标准类型').selectOption({ label: '单项物料' });
  await dialog.getByLabel('总部编码').fill('RM03');
  await submit(home, 'groupCatalog');
  await screen(branch, '跨厂单据');
  await screen(branch, '刷新');
  await screen(branch, '接收集团标准');
  await submit(branch, 'groupImport');
  await screen(home, '申请调拨');
  await dialog.getByLabel('统一物料编码').fill('RM03');
  await dialog.getByLabel('调拨数量').fill('6');
  await submit(home, 'groupRoute');
  await screen(home, '调拨出库');
  await dialog.getByLabel('出库物料批号').fill('L-RM03');
  await submit(home, 'groupShip');
  await home.screenshot({ path: '.local/v35-transit.png' });
  await branch.setViewportSize({ width: 390, height: 844 });
  await screen(branch, '刷新');
  await button(branch, '调拨收货').waitFor();
  await branch.screenshot({ path: '.local/v35-mobile.png' });
  assert(
    await branch.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth,
    ),
  );
  await screen(branch, '调拨收货');
  await submit(branch, 'groupReceive');
  await branch
    .getByText(/收货批号 TR-/)
    .first()
    .waitFor();
  assert.deepEqual(errors, []);
  console.log('集团驾驶舱、组织、产能、标准接收、申请、出库与手机收货通过');
} finally {
  await browser.close();
}
