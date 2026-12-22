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
  const page = await staff('admin', 'qstandards');
  const desk = page.locator('.quality'),
    dlg = desk.locator('dialog');
  const tab = async (name) => button(desk.locator('.switcher'), name).click();
  const type = (key, value) => dlg.getByLabel(key).fill(value);
  const submit = async (key) => {
    await type('操作说明', '质量验收');
    return save(page, key, '确认提交');
  };
  await button(desk, '新建标准').click();
  await type('物料编码', 'RM01');
  await type('项目名称', '含水率');
  await type('单位', '%');
  await type('下限', '0');
  await type('上限', '15');
  await submit('qSpec');
  await desk.locator('article').filter({ hasText: 'RM01' }).first().waitFor();
  await button(desk, '修订标准').first().click();
  await type('上限', '12');
  await submit('qSpec');
  await tab('版本历史');
  await desk.getByText('V2 · 启用').waitFor();
  await page.goto(base + '/#qms');
  await button(desk, '抽样检验').first().click();
  const values = dlg.locator('input[type=number]');
  assert.equal(await values.count(), 4);
  for (const [i, v] of ['101', '3', '100', '7'].entries())
    await values.nth(i).fill(v);
  assert.equal((await submit('qInspect')).defects, 1);
  await button(desk, '提出处置').first().click();
  await type('原因分析', '来料水分超限');
  await type('纠正及预防措施', '密封并核对运输记录');
  await type('责任人', '来料质检员');
  await type(
    '完成期限',
    new Date(Date.now() + 5 * 86400000).toISOString().slice(0, 10),
  );
  await submit('qPlan');
  await button(desk, '审批处置').first().waitFor();
  await page
    .getByText('提出处置成功', { exact: true })
    .waitFor({ state: 'hidden' });
  await page.screenshot({ path: '.local/v26-cases.png' });
  await tab('留样管理');
  await desk.getByText(/剩余 7 天/).waitFor();
  await tab('检验记录');
  await desk.locator('article').first().waitFor();
  await page.goto(base + '/#qanalysis');
  await tab('SPC 控制图');
  await desk.getByText('最新点超出控制限').first().waitFor();
  const signal = desk.locator('article').filter({ hasText: '最新点超出控制限' }).first();
  await signal.evaluate((card) => card.scrollIntoView({ block: 'center', behavior: 'instant' }));
  await signal.getByText(/上控限/).waitFor();
  await page.screenshot({ path: '.local/v26-spc.png' });
  await tab('供应商评分');
  await desk.locator('progress').first().waitFor();
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto(base + '/#qms');
  await tab('不合格与 CAPA');
  await button(desk, '审批处置').first().waitFor();
  assert(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth,
    ),
  );
  await page.screenshot({ path: '.local/v26-mobile.png' });
  const viewer = await staff('viewer', 'qstandards');
  await viewer.locator('.quality article').first().waitFor();
  assert.equal(await button(viewer, '新建标准').count(), 0);
  assert.deepEqual(errors, []);
  console.log(
    'QMS UI passed: specification revisions, input, containment, CAPA, samples, charts, viewer and 390px mobile',
  );
} finally {
  await browser.close();
}
