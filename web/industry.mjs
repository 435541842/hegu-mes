import { chromium } from './browser.mjs';
import assert from 'node:assert/strict';
const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5281');
const browser = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
});
try {
  const p = await browser.newPage({ viewport: { width: 1440, height: 990 } });
  p.setDefaultTimeout(12000);
  const errors = [];
  p.on('pageerror', (e) => errors.push(e.message));
  assert.equal(
    (
      await p.request.post(base + '/api/v1/login', {
        headers: { 'X-Mes': '1' },
        data: { login: 'admin' },
      })
    ).status(),
    200,
  );
  await p.goto(base + '/#home');
  const search = p.getByLabel('搜索功能');
  await search.fill('行业配置中心');
  await search.press('Enter');
  const panel = p.getByRole('region', { name: '行业配置中心' });
  const button = (name) => panel.getByRole('button', { name, exact: true });
  await panel.getByText('化妆品制造 · V8').waitFor();
  await panel.getByText('食品制造 · 箱').waitFor();
  await panel.getByRole('button', { name: /日化制造/ }).click();
  await panel.getByLabel('计划报工单位').selectOption('桶');
  await panel.getByLabel('包材相容性').check();
  await panel.getByLabel('变更或复核说明').fill('日化模板切换验证');
  await button('提交方案').click();
  await panel.getByText('待复核方案 · V9').waitFor();
  assert.equal(await button('复核并发布方案').count(), 0);
  await p.screenshot({ path: '.local/v76-center.png' });
  await p.setViewportSize({ width: 390, height: 844 });
  assert(
    await p.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth + 1,
    ),
  );
  await p.screenshot({ path: '.local/v76-mobile.png', fullPage: true });
  await panel.getByLabel('变更或复核说明').fill('撤销本轮预览');
  await button('撤销提交').click();
  await panel.getByText('已记录「撤销」 · 版本 10').waitFor();
  await panel.getByText(/V10 · 撤销/).waitFor();
  assert.equal(await panel.locator('article').count(),10);
  const file = p.waitForEvent('download');
  await button('导出已加载记录').click();
  await (await file).saveAs('.local/v76-config.xlsx');
  await button('恢复 V6').click();
  await button('取消恢复').click();
  assert.deepEqual(errors, []);
  console.log('行业配置中心搜索、预览、提交、撤销、导出与移动端通过');
} finally {
  await browser.close();
}
