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
const snap = (p, label) =>
  p.screenshot({ path: '.local/v39-' + label + '.png' });
const post = async (root, text) => {
  const modal = root.locator('dialog:modal');
  await modal.getByLabel('办理说明').fill('现场核对无误');
  await btn(modal, '确认' + text).click();
  await modal.waitFor({ state: 'hidden' });
};
try {
  const origin = await open('warehouse', 1440, 'home');
  await btn(origin,'消息与待办').click();
  const message=origin.locator('.message-center article').filter({hasText:'车间照明检修'});
  await message.waitFor();
  await message.scrollIntoViewIfNeeded();
  await origin.screenshot({path:'.local/v42-results.png'});
  await btn(message,'查看单据').click();
  await origin.locator('.flowdesk article').filter({hasText:'车间照明检修'}).filter({hasText:'已驳回'}).waitFor();
  await origin.close();
  const p = await open('admin'),
    root = p.locator('.flowdesk');
  await btn(root, '全部流程').click();
  await root.getByText('移动审批验收', { exact: true }).waitFor();
  await snap(p, 'cases');
  await btn(root, '流程设计').click();
  await root.getByLabel('业务类型').selectOption('维修申请');
  await root.getByLabel('节点名称').fill('维修初审');
  await root.getByLabel('生产主管 · leader').check();
  await btn(root, '增加金额分支').click();
  const high = root.locator('.wfmatch');
  await high.getByLabel('节点名称').fill('设备主管复核');
  await high.getByLabel('生产主管 · leader').check();
  await btn(high, '增加审批节点').click();
  await high.getByLabel('节点名称').last().fill('厂级终审');
  await high.getByLabel('管理员 · admin').last().check();
  await p.setViewportSize({width:1440,height:1650});
  await p.screenshot({ path: '.local/v39-builder.png', fullPage: true });
  await p.setViewportSize({width:1440,height:970});
  await btn(root, '发布流程').click();
  await post(root, '发布流程');
  await root.getByText(/已发布 · 维修申请/).waitFor();
  await btn(root, '发布记录').click();
  await root.locator('details summary').first().click();
  await snap(p, 'versions');
  const warehouse = await open('warehouse'),
    apply = warehouse.locator('.flowdesk');
  await btn(apply, '发起申请').click();
  const dialog = apply.locator('dialog:modal');
  await dialog.getByLabel('申请类别').selectOption('维修申请');
  await dialog.getByLabel('申请主题').fill('维修压缩机');
  await dialog.getByLabel('申请金额').fill('1650');
  await post(apply, '发起申请');
  await apply.getByText('维修压缩机', { exact: true }).waitFor();
  const mobile = await open('leader', 390, 'pda');
  await mobile.getByRole('button', { name: /流程待审/ }).click();
  const panel = mobile.locator('.flowdesk');
  const first = panel.locator('article').filter({ hasText: '移动审批验收' });
  await first.locator('summary').click();
  await first.getByText(/超时催办/).waitFor();
  await snap(mobile, 'mobile');
  assert(
    await mobile.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth,
    ),
  );
  await btn(first, '同意').click();
  await post(panel, '同意');
  await first.waitFor({ state: 'detached' });
  const second = panel.locator('article').filter({ hasText: '维修压缩机' });
  await btn(second, '同意').click();
  await post(panel, '同意');
  await second.waitFor({ state: 'detached' });
  await root.locator('.wftabs button').first().click();
  const final = root.locator('article').filter({ hasText: '维修压缩机' });
  await final.locator('summary').click();
  await snap(p, 'review');
  await btn(final, '同意').click();
  await post(root, '同意');
  await final.waitFor({ state: 'detached' });
  await btn(root, '我经办的').click();
  await root
    .locator('article')
    .filter({ hasText: '维修压缩机' })
    .getByText('已批准', { exact: true })
    .waitFor();
  await mobile.context().setOffline(true);
  await panel.getByText(/已离线/).waitFor({ timeout: 18000 });
  assert.equal(await panel.locator('article').count(), 0);
  assert.deepEqual(errors, []);
  console.log(
    'Workflow desktop designer, amount preview, publication, application, mobile overdue, multi-approval and offline lock passed',
  );
} finally {
  await browser.close();
}
