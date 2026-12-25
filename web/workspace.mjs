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
  p.setDefaultTimeout(11000);
  const shot = async (k) => {
    await p.evaluate(() => scrollTo(0, 0));
    await p.screenshot({ path: '.local/v41-' + k + '.png' });
  };
  const home = p.locator('.homeboard');
  const nav = p.locator('nav');
  await btn(home, '全部').click();
  await home.locator('tbody tr').first().waitFor();
  await shot('home');
  assert.equal(await nav.locator('button').count(), 49);
  assert.equal(await btn(nav, '工艺路线').count(), 1);
  assert.equal(await nav.getByText('主数据中心',{exact:true}).count(),1);
  const bars = home.locator('.line-bar');
  await btn(home, '达成率').click();
  await bars.first().click();
  assert(await home.locator('.filter-tag').isVisible());
  assert.equal(
    new Set(await home.locator('tbody tr td:first-child').allTextContents())
      .size,
    1,
  );
  await home.locator('.filter-tag').click();
  await home.locator('.states button').first().click();
  assert.equal(
    await home.getByLabel('工单状态', { exact: true }).inputValue(),
    '生产中',
  );
  await btn(home, '显示全部工单状态').click();
  await home.locator('th button').click();
  assert.equal(
    await home.locator('th[aria-sort]').getAttribute('aria-sort'),
    'descending',
  );
  await shot('chart');
  await btn(p, '个人工作台').click();
  const pref = p.locator('.workspace-settings');
  await btn(pref, '生产工单').click();
  await btn(pref, '扫码投料').click();
  await btn(pref, '前移扫码投料').click();
  await btn(pref, '紧凑').click();
  await shot('settings');
  await btn(pref, '保存设置').click();
  await pref.waitFor({ state: 'hidden' });
  await p.reload();
  await p.locator('.app.compact').waitFor();
  assert.equal(
    await nav.locator('button').first().getAttribute('aria-label'),
    '扫码投料',
  );
  await nav.locator('summary').first().click();
  assert(!(await btn(nav, '扫码投料').isVisible()));
  await p.keyboard.press('Control+k');
  await p.getByLabel('搜索功能').fill('扫码投料');
  assert.equal(await nav.locator('button').count(), 1);
  assert(await btn(nav, '扫码投料').isVisible());
  await p.getByLabel('搜索功能').fill('');
  await nav.locator('summary').first().click();
  await btn(p, '收起导航').click();
  await p.locator('.app.narrow').waitFor();
  await btn(p, '展开导航').click();
  await btn(home, '生产大屏').click();
  const wall = p.locator('.wall');
  await wall.locator('article').first().waitFor();
  await shot('wall');
  await btn(wall, '产量排名').click();
  await wall.locator('.rank button').first().waitFor();
  await shot('rank');
  const amounts = (await wall.locator('.rank strong').allInnerTexts()).map(
    (n) => Number(n.replaceAll(',', '')),
  );
  assert.deepEqual(
    amounts,
    [...amounts].sort((a, b) => b - a),
  );
  await wall.locator('.rank button').first().click();
  await btn(wall, '关闭详情').click();
  await btn(wall, '返回总览').click();
  await btn(home, '全部').click();
  for (const width of [1024, 768, 390, 360]) {
    await p.setViewportSize({ width, height: 860 });
    await shot('home' + width);
    assert(
      await p.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth + 1,
      ),
      'horizontal overflow ' + width,
    );
  }
  await btn(p, '打开导航').click();
  await btn(p, '配置常用功能').click();
  await btn(pref, '恢复默认').click();
  await btn(pref, '保存设置').click();
  await pref.waitFor({ state: 'hidden' });
  await p.reload();
  await home.waitFor();
  assert(!(await p.locator('.app.compact').count()));
  await p.setViewportSize({ width: 1366, height: 768 });
  await btn(nav, '生产工单').click();
  const create = btn(p, '新建工单');
  await create.click();
  const form = p.locator('form.dialog');
  await form.waitFor();
  assert(await form.evaluate((f) => document.activeElement === f));
  await p.keyboard.press('Tab');
  assert(await form.evaluate((f) => f.contains(document.activeElement)));
  await shot('form');
  await p.keyboard.press('Escape');
  await form.waitFor({ state: 'hidden' });
  assert(await create.evaluate((b) => b === document.activeElement));
  await btn(p, '个人工作台').click();
  await btn(pref, '保存设置').waitFor();
  await p.waitForFunction(
    () => !document.querySelector('.workspace-settings .primary')?.disabled,
  );
  const url = base + '/api/v1/preferences';
  const current = await (await p.request.get(url)).json();
  assert.equal(
    (
      await p.request.post(url, {
        headers: { 'X-Mes': '1' },
        data: { ...current, pins: ['erp'] },
      })
    ).status(),
    200,
  );
  await btn(pref, '保存设置').click();
  await btn(pref, '重新加载').click();
  await btn(pref, '移除ERP 集成').waitFor();
  await btn(pref, '恢复默认').click();
  await btn(pref, '保存设置').click();
  await pref.waitFor({ state: 'hidden' });
  await p.context().setOffline(true);
  await p.locator('.signal.bad').waitFor();
  await btn(p, '个人工作台').click();
  assert(await btn(pref, '保存设置').isDisabled());
  await btn(pref, '关闭个人设置').click();
  await p.context().setOffline(false);
  await p.locator('.signal:not(.bad)').waitFor();
  const v = await open('viewer', 390, 'home');
  await btn(v, '个人工作台').click();
  const panel = v.locator('.workspace-settings');
  await btn(panel, '移除ERP 集成').waitFor();
  assert.equal(await btn(panel, '流程审批').count(), 0);
  assert.deepEqual(errors, []);
  console.log(
    'Dashboard charts, filtering, keyboard, density, favorites, wall and responsive layouts passed',
  );
} finally {
  await browser.close();
}
