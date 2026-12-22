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
const btn = (root, name) => root.getByRole('button', { name, exact: true });
async function open(login, width = 1440, path = 'workflow') {
  const p = await browser.newPage({ viewport: { width, height: 970 } });
  p.setDefaultTimeout(8500);
  p.on('pageerror', (e) => errors.push(e.message));
  assert.equal(
    (
      await p.request.post(base + '/api/v1/login', {
        headers: { 'X-Mes': '1' },
        data: { login },
      })
    ).status(),
    200,
  );
  await p.goto(base + '/#' + path);
  return p;
}
try {
  const p = await open('admin', 1440, 'home');
  const modal = p.getByRole('dialog', { name: '查询与布局' });
  const name = '在产工单';
  const shot = async (k) => p.screenshot({ path: '.local/v43-' + k + '.png' });
  const ready = () => modal.locator('tbody tr').first().waitFor();
  const close = () => btn(modal, '关闭查询面板').click();
  const rows = modal.locator('tbody tr');
  await btn(p, '快捷进入生产工单').waitFor();
  for (const action of ['快捷新建工单', '快捷采购收货']) {
    await btn(p, action).click();
    await p.locator('form.dialog').waitFor();
    await p.keyboard.press('Escape');
    await p.locator('form.dialog').waitFor({ state: 'hidden' });
  }
  await p.keyboard.press('Control+/');
  await ready();
  await shot('all');
  const firstPage = await rows.locator('.link').allTextContents();
  assert.equal(firstPage.length, 25);
  await btn(modal, '下一页').click();
  await ready();
  assert(
    !(await rows.locator('.link').allTextContents()).some((c) =>
      firstPage.includes(c),
    ),
  );
  await btn(modal, '上一页').click();
  await ready();
  assert.deepEqual(await rows.locator('.link').allTextContents(), firstPage);

  await modal.getByLabel('业务来源').selectOption('orders');
  await ready();
  await modal.getByLabel('业务状态').selectOption('生产中');
  await modal.getByLabel('最小数量').fill('1');
  await btn(modal, '查询').click();
  await ready();
  assert.ok((await rows.count()) > 1);
  assert.ok((await rows.allTextContents()).every((t) => t.includes('生产中')));
  await btn(modal, '数量').click();
  await ready();
  assert.equal(
    await modal.locator('th[aria-sort]').getAttribute('aria-sort'),
    'ascending',
  );
  await btn(modal, '表格列').click();
  await modal.getByLabel('关联信息', { exact: true }).uncheck();
  await btn(modal, '前移编号').click();
  await shot('columns');
  await btn(modal, '表格列').click();
  await btn(modal, '保存方案').click();
  await modal.getByLabel('方案名称').fill(name);
  await btn(modal, '保存当前方案').click();
  await btn(modal, '删除方案').waitFor();
  await close();
  await btn(p, '调整首页布局').click();
  await modal.getByLabel('生产指标', { exact: true }).uncheck();
  await btn(modal, '上移我的查询').click();
  await shot('layout');
  await btn(modal, '保存个人布局').click();
  await modal.waitFor({ state: 'hidden' });
  await p.reload();
  await btn(p, '打开方案' + name).waitFor();
  assert.equal(await p.locator('.homeboard .kpis').count(), 0);
  await shot('home');
  await btn(p, '打开方案' + name).click();
  await ready();
  assert.equal(await modal.locator('th').count(), 7);
  assert.equal(await modal.locator('th').first().innerText(), '编号');
  assert.equal(await modal.getByLabel('业务状态').inputValue(), '生产中');
  assert.equal(await modal.getByLabel('最小数量').inputValue(), '1');
  await shot('view');
  const code = await rows.first().locator('.link').innerText();
  await rows.first().locator('.link').click();
  await p.locator('tbody').getByText(code, { exact: true }).first().waitFor();
  assert.equal(new URL(p.url()).hash, '#orders');
  await btn(p, '全局高级查询').click();
  await ready();
  await btn(modal, '首页布局').click();
  const endpoint = base + '/api/v1/desk';
  const version = await (await p.request.get(endpoint)).json();
  const other = await p.request.post(endpoint, {
    headers: { 'X-Mes': '1' },
    data: {
      target: 'self',
      revision: version.revision,
      layout: version.layout,
      views: version.views,
    },
  });
  assert.equal(other.status(), 200);
  await btn(modal, '恢复跟随岗位').click();
  await btn(modal, '重新加载').click();
  await btn(modal, '恢复跟随岗位').click();
  await modal.waitFor({ state: 'hidden' });
  await p.goto(base + '/#home');
  await p.locator('.homeboard .kpis').waitFor();
  await p.setViewportSize({ width: 390, height: 844 });
  await btn(p, '打开方案' + name).click();
  await ready();
  for (const width of [390, 360]) {
    await p.setViewportSize({ width, height: 844 });
    if (width === 390) {
      await modal.getByLabel('结果排序').selectOption('code');
      await ready();
      await modal
        .locator('.studio-table')
        .evaluate((el) => el.scrollIntoView());
      await shot('mobile');
    }
    assert(
      await modal
        .locator('.studio-body')
        .evaluate((el) => el.scrollWidth <= el.clientWidth + 1),
    );
  }
  await btn(modal, '保存方案').click();
  p.once('dialog', (d) => d.accept());
  await btn(modal, '删除方案').click();
  await modal
    .locator('select[aria-label="已保存查询"] option')
    .first()
    .getAttribute('value');
  await p.waitForFunction(
    () => !document.querySelector('.studio-tools select option:nth-child(2)'),
  );
  await close();
  await p.context().setOffline(true);
  await p.locator('.signal.bad').waitFor();
  assert(await btn(p, '全局高级查询').isDisabled());
  await p.context().setOffline(false);
  await p.locator('.signal:not(.bad)').waitFor();
  await p.setViewportSize({ width: 1440, height: 960 });
  await btn(p, '调整首页布局').click();
  await modal.getByLabel('配置对象').selectOption('role:viewer');
  await modal.getByLabel('产线对比与工单状态',{exact:true}).uncheck();
  await shot('role');
  await btn(modal, '保存岗位默认').click();
  await modal.waitFor({ state: 'hidden' });
  const viewer = await open('viewer', 1280, 'home');
  await btn(viewer, '调整首页布局').waitFor();
  assert.equal(await viewer.locator('.line-chart').count(), 0);
  assert.equal(await btn(viewer, '快捷新建工单').count(), 0);
  await btn(viewer, '调整首页布局').click();
  await viewer.getByText('正在使用岗位默认布局').waitFor();
  assert.equal(
    await viewer.getByLabel('配置对象').locator('option').count(),
    1,
  );
  await viewer.close();
  await btn(p, '调整首页布局').click();
  await modal.getByLabel('配置对象').selectOption('role:viewer');
  p.once('dialog', (d) => d.accept());
  await btn(modal, '清除岗位默认').click();
  await modal.waitFor({ state: 'hidden' });
  assert.deepEqual(errors, []);
  console.log(
    'Advanced search, filter, sort, columns, layout, persisted view, navigation, mobile and offline passed',
  );
} finally {
  await browser.close();
}
