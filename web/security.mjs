import { chromium } from './browser.mjs';
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5281');
const browser = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
});
const admin = await browser.newPage({ viewport: { width: 1440, height: 940 } }),
  user = await browser.newPage({ viewport: { width: 390, height: 844 } });
const errors = [];
for (const page of [admin, user]) {
  page.setDefaultTimeout(6500);
  page.on('pageerror', (e) => errors.push(e.message));
}
const view = admin.locator('.security'),
  dialog = view.locator('dialog');

const pick = (t) =>
  view.locator('.tabs').getByRole('button', { name: t, exact: true }).click();
const add = () => view.locator('.toolbar .primary').click();
async function save() {
  await dialog.getByLabel('变更原因').fill('浏览器验收');
  const res = admin.waitForResponse(
    (r) => r.url().endsWith('/security') && r.request().method() === 'POST',
  );
  await dialog.getByText('保存', { exact: true }).click();
  const r = await res;
  assert.equal(r.status(), 200, (await r.text()).slice(0, 120));
  await dialog.waitFor({ state: 'hidden' });
}
try {
  await admin.goto(base + '/#security');
  await pick('角色与权限');
  await add();
  await dialog.getByLabel('角色名称').fill('开单专员');
  await dialog.getByLabel('生产工单').check();
  await dialog.getByLabel('新建工单').check();
  await admin.screenshot({ path: '.local/v19-role.png' });
  await save();
  await view.getByText('开单专员', { exact: true }).waitFor();
  await pick('用户管理');
  await add();
  const login = 'scope.test',
    password = 'Tmp!' + randomUUID();
  await dialog.getByLabel('登录账号').fill(login);
  await dialog.getByLabel('姓名').fill('测试专员');
  await dialog.getByLabel('所属部门').selectOption({ label: '一车间' });
  await dialog.getByLabel('所属岗位').selectOption({ label: '车间生产主管' });
  await dialog.getByLabel('初始密码').fill(password);
  await dialog.getByLabel('开单专员').check();
  await save();
  await view.getByText('测试专员', { exact: false }).first().waitFor();
  await admin.screenshot({ path: '.local/v19-security.png' });
  for (const t of [
    '部门',
    '岗位',
    '临时授权',
    '在线会话',
    '登录日志',
    '操作日志',
    '安全策略',
  ])
    await pick(t);
  const res = await user.request.post(base + '/api/v1/login', {
    headers: { 'X-Mes': '1', 'X-Terminal': randomUUID() },
    data: { login, password },
  });
  assert.equal(res.status(), 200);
  await user.goto(base + '/#security');
  await user.locator('.desk').getByText('新建工单').waitFor();
  assert.equal(await user.locator('nav button').count(), 1);
  assert.equal(await user.locator('.security').count(), 0);
  assert.equal(await user.getByText('开工', { exact: true }).count(), 0);
  assert(
    await user.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth,
    ),
  );
  await user.screenshot({ path: '.local/v19-scope.png' });
  await user.locator('.desk').getByText('新建工单').click();
  await user
    .locator('select')
    .filter({ hasText: /号线|产线|线/ })
    .first()
    .waitFor();
  await pick('在线会话');
  await view.locator('.tools button').first().click();
  const row = view.locator('tr').filter({ hasText: login }).first();
  await row.locator('button').click();
  await dialog.getByLabel('变更原因').fill('验收下线');
  await dialog.getByText('确认下线').click();
  await dialog.waitFor({ state: 'hidden' });
  assert.equal(
    (
      await user.request.get(base + '/api/v1/state', {
        headers: { 'X-Mes': '1' },
      })
    ).status(),
    401,
  );
  assert.deepEqual(errors, []);
  console.log(
    'Security browser passed: 10 tabs, role, account, scoped mobile, force logout',
  );
} catch (e) {
  console.error(
    errors,
    (await admin.locator('body').innerText()).slice(-320),
    (await user.locator('body').innerText()).slice(0, 160),
  );
  throw e;
} finally {
  await browser.close();
}
