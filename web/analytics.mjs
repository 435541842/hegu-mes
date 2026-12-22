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

  const panel = p.locator('.report');
  const field = (name) => panel.getByLabel(name);
  const shot = (name) => p.screenshot({ path: '.local/v44-' + name + '.png' });
  const ready = () => panel.locator('tbody tr').first().waitFor();
  await btn(p, '自定义报表').click();
  await ready();
  await field('报表名称').fill('生产计划 · 产线与进度');
  await field('站内订阅').selectOption('week');
  await shot('design');
  for (const kind of ['Excel', 'PDF']) {
    const wait = p.waitForEvent('download');
    await btn(panel, kind).click();
    const file = await wait;
    const ext = kind === 'Excel' ? 'xlsx' : 'pdf';
    assert(file.suggestedFilename().endsWith('.' + ext));
    await file.saveAs('.local/v44-sample.' + ext);
  }
  await panel
    .locator('.chips span')
    .filter({ hasText: '月份' })
    .dragTo(field('行维度'));
  await ready();
  assert.equal(await field('行维度').inputValue(), 'month');
  await btn(panel, '交换行列').click();
  await btn(panel, '折线图').click();
  await ready();
  await panel.locator('polyline').first().waitFor();
  await btn(panel, '保存报表').click();
  await panel.getByText(/已保存，下次投递/).waitFor();
  await p.keyboard.press('Escape');
  await btn(p, '自定义报表').click();
  await ready();
  assert.equal(await field('站内订阅').inputValue(), 'week');
  assert.equal(await field('列维度').inputValue(), 'month');
  await btn(panel, '交叉表').click();
  await shot('pivot');
  p.once('dialog', (d) => d.accept());
  await btn(panel, '删除').click();
  await panel.getByText('报表已删除').waitFor();
  await field('业务数据源').selectOption('stock');
  await ready();
  await panel.locator('.units button').last().click();
  await shot('units');
  await p.setViewportSize({ width: 390, height: 850 });
  await panel.locator('.paper').scrollIntoViewIfNeeded();
  await shot('mobile');
  assert(await panel.evaluate((el) => el.scrollWidth <= el.clientWidth + 1));
  assert.deepEqual(errors, []);
  console.log(
    'Analytics browser: drag, swap, chart, subscription, Excel, PDF and mobile passed',
  );
} finally {
  await browser.close();
}
