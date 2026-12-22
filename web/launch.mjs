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
  const p = await open('admin');
  p.setDefaultTimeout(16000);
  const search = p.getByLabel('搜索功能');
  await search.fill('上线验收');
  await search.press('Enter');
  const panel = p.locator('.launch');
  await panel.getByText('仅供演练', { exact: true }).waitFor();
  await p.screenshot({ path: '.local/v40-launch.png', fullPage: true });
  await btn(panel, '采购联查').click();
  const r = await p.request.get(
    base + '/api/v1/workflow?tab=' + encodeURIComponent('全部流程'),
  );
  const data = await r.text();
  const po = data.match(/PO-\d+-[A-Z0-9]+/)[0];
  await panel.getByLabel('采购单号').fill(po);
  await btn(panel, '联查单据').click();
  await panel.locator('article h3').waitFor();
  await p.screenshot({ path: '.local/v40-trace.png', fullPage: true });
  await btn(panel, '验收登记').click();
  await panel
    .getByRole('button', { name: '通过', exact: true })
    .first()
    .click();
  await panel.getByLabel('验收证据').fill('实测证据 A40-09');
  await btn(panel, '确认通过').click();
  await panel
    .getByText(/实测证据/)
    .first()
    .waitFor();
  const download = p.waitForEvent('download');
  await btn(panel, '导出当前验收表').click();
  assert.match((await download).suggestedFilename(), /验收.*xlsx$/);
  await btn(panel, '签核历史').click();
  await btn(panel, '加载更早记录').click();
  await panel.locator('article').nth(20).waitFor();
  await p.setViewportSize({ width: 390, height: 865 });
  await btn(panel, '风险总览').click();
  assert(
    await p.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth + 1,
    ),
  );
  await p.evaluate(() => window.scrollTo(0, 0));
  await p.waitForFunction(() => scrollY === 0);
  await p.screenshot({ path: '.local/v40-mobile.png', fullPage: true });
  await panel.getByRole('button', { name: /审批超时/ }).click();
  await p.waitForURL(/#workflow$/);
  const v = await open('viewer', 1280, 'config');
  await v.getByLabel('搜索功能').fill('上线验收');
  assert.equal(await v.locator('nav button').count(), 0);
  assert.equal(await v.locator('.launch').count(), 0);
  assert.deepEqual(errors, []);
  console.log(
    'Launch desktop, filtered navigation, purchase trace, evidence, export, pagination, mobile and privileges passed',
  );
} finally {
  await browser.close();
}
