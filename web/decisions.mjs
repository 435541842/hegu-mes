import { chromium } from './browser.mjs';
import { readFile } from 'node:fs/promises';
import assert from 'node:assert/strict';
const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5281');
const browser = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
});
const errors = [];
async function page(login, width) {
  const p = await browser.newPage({ viewport: { width, height: 970 } });
  p.on('pageerror', (e) => errors.push(e.message));
  p.setDefaultTimeout(8000);
  const auth = await p.request.post(base + '/api/v1/login', {
    headers: { 'X-Mes': '1' },
    data: { login },
  });
  assert.equal(auth.status(), 200);
  await p.goto(base + '/#decisions');
  await p.locator('.decision .cards button').first().waitFor();
  return p;
}
try {
  const p = await page('admin', 1440);
  const root = p.locator('.decision'),
    btn = (name) => root.getByRole('button', { name, exact: true });
  const snap = async (name) =>
    p.screenshot({ path: '.local/v38-' + name + '.png' });
  assert.equal(await root.locator('.cards button').count(), 5);
  await snap('report');
  await root.getByLabel('趋势指标').selectOption('rate');
  await root.locator('.dx-chart button').nth(4).click();
  assert.match(await root.locator('.dx-tip').textContent(), /50\s*%/);
  const wait = p.waitForEvent('download');
  await btn('导出报告').click();
  const dl = await wait;
  const body = await readFile(await dl.path(), 'utf8');
  assert.match(body, /OV-COST/);
  assert.match(body, /预计净耗用 70 袋/);
  await btn('哪些物料可能短缺').click();
  const item = root.locator('.finding').filter({ hasText: 'DX38' });
  await item.locator('summary').click();
  await item.getByText(/留出周绝对误差 5/).waitFor();
  await snap('forecast');
  await btn('设备故障风险').click();
  await root
    .getByText(/预计 1 次/)
    .first()
    .waitFor();
  await snap('equipment');
  await root.getByLabel('分析问题').fill('近7天1号线产量如何');
  await btn('分析').click();
  await root.locator('.dx-chart').waitFor();
  assert.equal(await root.getByLabel('分析范围').inputValue(), '1');
  await root.getByLabel('分析问题').fill('删除库存');
  await btn('分析').click();
  await root.getByRole('alert').waitFor();
  assert(await btn('导出报告').isDisabled());
  await root.getByLabel('分析范围').selectOption('0');
  await root.locator('.cards button').first().waitFor();
  await btn('质量趋势如何').click();
  await root.locator('.cards').getByText('50%').waitFor();
  await snap('quality');
  await btn('查看业务记录').click();
  await p.waitForURL('**/#overview');
  const narrow = await page('leader', 390);
  const panel = narrow.locator('.decision');
  assert.equal(await panel.getByText(/成本/).count(), 0);
  await narrow.screenshot({ path: '.local/v38-mobile.png' });
  assert(
    await narrow.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth,
    ),
  );
  await narrow.context().setOffline(true);
  await panel.getByText(/网络已断开/).waitFor({ timeout: 16000 });
  assert.equal(await panel.locator('.cards').count(), 0);
  await narrow.context().setOffline(false);
  await panel.locator('.cards button').first().waitFor({ timeout: 16000 });
  assert.deepEqual(errors, []);
  console.log(
    'Decisions desktop, export, model, quality, navigation, mobile redaction, offline and reconnect passed',
  );
} finally {
  await browser.close();
}
