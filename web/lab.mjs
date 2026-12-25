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
let page;
try {
  page = await staff('admin', 'qstandards');
  const click = (name) => button(page, name).click();
  const fill = (key, value) =>
    page.getByLabel(key, { exact: true }).fill(value);
  const fits = async () =>
    assert(
      await page.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth + 1,
      ),
    );
  await click('行业标准');
  await fill('检验对象编码', 'DEMO-79');
  await click('打开或新建标准');
  await click('pH');
  assert.equal(await page.getByLabel('项目名称').inputValue(), 'pH');
  await fill('标准依据', '演练标准文件');
  await fill('项目名称', '报告评分');
  await fill('方法或报告依据', '外部报告');
  await fill('单位', '分');
  await fill('下限', '5');
  await fill('上限', '10');
  await click('+ 包材相容性');
  await page.getByLabel('项目名称').last().fill('包材外观');
  await page.getByLabel('方法或报告依据').last().fill('报告核对');
  await fill('期望结论', '符合');
  await fill('提交或审批意见', '隔离演练标准');
  await click('提交标准');
  await button(page, '撤销提交').waitFor();
  await page.setViewportSize({ width: 390, height: 844 });
  await fits();
  page = await staff('qc', 'qstandards');
  await click('行业标准');
  await page.locator('.result').filter({ hasText: 'DEMO-79' }).click();
  await fill('提交或审批意见', '独立审核标准');
  await click('批准发布');
  await page
    .getByText(/生效 V1 · 演练标准文件/)
    .first()
    .waitFor();
  await page.goto(base + '/#qms');
  await click('专项质检');
  await click('登记样品');
  await page
    .getByRole('combobox', { name: '适用标准' })
    .selectOption({ index: 1 });
  await fill('样品编号', 'UI-NEW');
  await fill('模拟批号', 'LABEL-79');
  await page.getByRole('combobox', { name: '所属产线' }).selectOption('12');
  await fill('留样位置', '留样室 02');
  await fill('留样数量', '1');
  await fill('数量单位', '份');
  await fill('登记说明', '用于演练的样品');
  await click('确认登记');
  await page.getByText('检验与审批履历 · 1').waitFor();
  await button(page, '录入结果').first().click();
  await fill('实测值', '4.5');
  await fill('原始报告编号', 'UI-01');
  await fill('检验说明', '记录模拟结果');
  await click('保存结果');
  await button(page, '复测').waitFor();
  await fits();
  await page.screenshot({ path: '.local/lab.png', fullPage: true });
  await page.setViewportSize({ width: 390, height: 844 });
  await click('复测');
  await fill('实测值', '7.5');
  await fill('原始报告编号', 'UI-02');
  await fill('检验说明', '重新核查报告');
  await click('提交复测');
  await page.getByText('检验与审批履历 · 3').waitFor();
  await fits();
  await page.evaluate(() => window.scrollTo(0, 0));
  await page.screenshot({ path: '.local/lab-mobile.png', fullPage: true });
  await page.locator('.result').filter({ hasText: 'LAB-79' }).click();
  await page
    .getByText(/未到检验时间/)
    .first()
    .waitFor();
  await fits();
  assert.deepEqual(errors, []);
  console.log(
    '行业标准提交和异人审批、专项留样登记、失败复测、手持布局与跟踪时间点通过',
  );
} catch (e) {
  console.log(
    (
      await page
        ?.locator('.lab79')
        .innerText({ timeout: 1000 })
        .catch(() => '')
    )?.slice(0, 1100),
  );
  throw e;
} finally {
  await browser.close();
}
