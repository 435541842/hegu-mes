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
  const page = await staff('admin', 'energy');
  const selectMonth = async (m) => {
    const pending = page.waitForResponse((r) =>
      r.url().includes('/energy?month=' + m),
    );
    await page.getByLabel('用能月份').fill(m);
    assert.equal((await pending).status(), 200);
    await page.getByText('正在核对计量区间…').waitFor({ state: 'hidden' });
  };
  await button(page, '新增表计').waitFor();
  await selectMonth('2024-03');
  await page.locator('.chart').waitFor();
  assert.equal(await page.locator('.chart button').count(), 31);
  await page.getByText('869.33', { exact: false }).first().waitFor();
  await page.getByText('256', { exact: true }).waitFor();
  await page.locator('.ems h1').click();
  await page.screenshot({ path: '.local/v34-energy.png' });
  await button(page, '费率与入账').click();
  await page.locator('.ems strong').filter({ hasText: '已结转' }).waitFor();
  assert.equal(await button(page, '确认关联成本').isDisabled(), true);
  await page.screenshot({ path: '.local/v34-post.png' });
  await button(page, '表计与预警').click();
  await page
    .getByText(/疑似泄漏/)
    .first()
    .waitFor();
  const download = page.waitForEvent('download');
  await button(page, '导出月报').click();
  await (await download).saveAs('.local/v34-energy.xlsx');
  await page.setViewportSize({ width: 390, height: 844 });
  await button(page, '用能分析').click();
  await page.screenshot({ path: '.local/v34-mobile.png' });
  for (const label of ['用能分析', '表计与预警', '费率与入账', '抄表记录']) {
    await button(page, label).click();
    assert(
      await page.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth,
      ),
      label,
    );
  }
  await page.setViewportSize({ width: 1440, height: 940 });
  await selectMonth('2024-04');
  await button(page, '新增表计').click();
  const dlg = page.locator('dialog:modal');
  const submit = async (action) => {
    await dlg.getByLabel('操作说明').fill('页面验收');
    const updated = page.waitForResponse((r) =>
      r.url().includes('/energy?month='),
    );
    await save(page, action, '确认保存');
    await updated;
    await page.getByText('正在核对计量区间…').waitFor({ state: 'hidden' });
  };
  await dlg.getByLabel('表号').fill('UI-34');
  await dlg.getByLabel('车间').fill('新车间');
  await button(dlg, '生成采集密钥').click();
  await dlg.locator('input[type=checkbox]').check();
  await submit('energyMeter');
  await page.getByRole('heading', { name: /UI-34/ }).waitFor();
  await button(page, '费率与入账').click();
  await button(page, '设置电费率').click();
  await dlg.getByLabel('平段单价').fill('0.72');
  await dlg.locator('.hours button').first().click();
  await submit('energyRate');
  await button(page, '抄表记录').click();
  await page.getByLabel('选择表计').selectOption('UI-34');
  await page.getByText('本月暂无抄表记录').waitFor();
  await button(page, '登记读数').click();
  await dlg.getByLabel('抄表时间', { exact: false }).fill('2024-04-01T06:00');
  await dlg.getByLabel('累计读数').fill('340.12');
  await submit('energyRead');
  await page.getByText('340.12 kWh').waitFor();
  const reader = await staff('viewer', 'energy');
  await button(reader, '表计与预警').waitFor();
  assert.equal(await button(reader, '新增表计').count(), 0);
  assert.deepEqual(errors, []);
  console.log('能源页面、费率、表计、抄表、移动端及月报通过');
} finally {
  await browser.close();
}
