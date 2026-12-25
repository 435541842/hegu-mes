import { randomUUID } from 'node:crypto';
import { chromium } from './browser.mjs';
import { readFileSync } from 'node:fs';
import assert from 'node:assert/strict';
const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5281');
const { batch, lot } = JSON.parse(readFileSync('.local/weighing-fixture.json'));
const browser = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
});
const p = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
try {
  p.setDefaultTimeout(12000);
  const errors = [];
  p.on('pageerror', (error) => errors.push(error.message));
  assert.equal(
    (
      await p.request.post(base + '/api/v1/login', {
        headers: { 'X-Mes': '1' },
        data: { login: 'admin' },
      })
    ).status(),
    200,
  );
  const button = (name) => p.getByRole('button', { name, exact: true });
  await p.goto(base + '/#config');
  await button('计量规则').click();
  const policy = p.getByRole('region', { name: '物料计量规则' });
  await policy.getByLabel('筛选物料').fill('RM01');
  await button('查询物料').click();
  await policy.getByText('马铃薯全粉 · V2').waitFor();
  await policy.getByLabel('配方允许偏差', { exact: false }).fill('1');
  await policy.getByLabel('变更说明').fill('按演练标准设置');
  await button('保存计量规则').click();
  await policy.getByText(/计量规则已保存/).waitFor();
  await p.goto(base + '/#feed');
  await p.getByLabel('选择批次', { exact: true }).selectOption(batch);
  await button('精密称量').click();
  const scan = p.getByPlaceholder('扫描物料批号，或手动输入');
  await scan.fill(lot);
  await scan.press('Enter');
  await button('读取配方与秤').click();
  const panel = p.getByRole('region', { name: '精密称量投料' });
  await panel.getByLabel('毛重 / 数量').fill('530');
  await panel.getByLabel('皮重').fill('20');
  await button('核对净量').click();
  await panel.getByText(/超差，禁止本次入账/).waitFor();
  assert(
    await panel.getByRole('button', { name: /确认称量投料/ }).isDisabled(),
  );
  await panel.getByLabel('毛重 / 数量').fill('520');
  assert.equal(
    await panel.getByRole('button', { name: /确认称量投料/ }).count(),
    0,
  );
  await button('核对净量').click();
  const confirm = button('确认称量投料 0.25 袋');
  await confirm.waitFor();
  await panel.scrollIntoViewIfNeeded();
  await p.screenshot({ path: '.local/weighing.png' });
  await p.setViewportSize({ width: 390, height: 844 });
  assert(
    await p.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth + 1,
    ),
  );
  await panel.screenshot({ path: '.local/weighing-mobile.png' });
  await confirm.click();
  await p.getByText(/称量入账 0.25 袋/).waitFor();
  await scopedFeed();
  assert.deepEqual(errors, []);
  console.log('计量配置、扫码回车保护、超差、修改重算、称量扣料与 390px 通过');
} catch (e) {
  console.error((await p.locator('body').innerText()).slice(0, 1500));
  throw e;
} finally {
  await browser.close();
}

async function scopedFeed() {
  const note = '称量授权测试',
    ref = { batch, lot, device: 'D01' };
  async function api(path, data) {
    const r = await p.request.fetch(base + '/api/v1/' + path, {
      method: data ? 'POST' : 'GET',
      headers: { 'X-Mes': '1' },
      data,
    });
    assert.equal(r.status(), 200, path + ' ' + (await r.text()).slice(0, 120));
    return r.json();
  }
  const save = async (kind, body) =>
    api('security', { kind, note: '计量专项验证', ...body });
  const post = (await save('post', { name: '车间计量员', supervisor: false }))
    .id;
  const role = (
    await save('role', {
      name: '计量投料员',
      enabled: true,
      template: 'worker',
      menus: ['feed'],
      actions: ['feed'],
    })
  ).id;
  const password = 'Hegu!' + randomUUID();
  for (let n = 0; n < 3; n++) {
    const unit = (
      await save('unit', {
        name: '车间' + n,
        lines: [n == 1 ? 13 : 12],
        zones: [n == 2 ? '包材库' : '原料库'],
      })
    ).id;
    await save('member', {
      unit,
      post,
      login: 'measure.0' + n,
      password,
      fullName: '演练员' + n,
      enabled: true,
      emergency: false,
      assignments: [{ role }],
    });
  }
  const { code } = await api('terminal', {
    mode: 'enroll',
    line: 12,
    target: 'D01',
    note,
  });
  const terminal = randomUUID();

  const page = await browser.newPage({ viewport: { width: 390, height: 844 } });
  try {
    page.setDefaultTimeout(8000);
    const send = async (path, data, expected = 200) => {
      const res = await page.request.post(base + '/api/v1/' + path, {
        headers: { 'X-Mes': '1', 'X-Terminal': terminal },
        data,
      });
      assert.equal(
        res.status(),
        expected,
        path + ' ' + (await res.text()).slice(0, 130),
      );
      return res.json();
    };
    await send('login', { login: 'measure.00', password });
    await send('weighing/preview', ref, 403);
    await send('terminal', { mode: 'activate', code }, 403);
    await send('login', { login: 'admin' });
    await send('terminal', { mode: 'activate', code });
    await send('login', { login: 'measure.00', password });
    await send(
      'metrology',
      {
        id: randomUUID(),
        factory: 'MAIN',
        material: 'RM01',
        revision: 3,
        tolerance: '2',
        note,
      },
      403,
    );
    await send('weighing/preview', ref);
    for (const n of [1, 2]) {
      await send('login', { login: 'measure.0' + n, password });
      await send('weighing/preview', ref, 403);
      await send(
        'actions/feed',
        { ...ref, qty: 1, terminal, id: randomUUID() },
        403,
      );
    }
    await send('login', { login: 'measure.00', password });
    console.log('unbound terminal, cross-line and cross-zone access rejected');
    await page.addInitScript(
      ({ terminal, batch }) => {
        localStorage.setItem('terminal', terminal);
        localStorage.setItem('currentBatch', batch);
        localStorage.setItem('device', 'D01');
      },
      { terminal, batch },
    );
    await page.goto(base + '/#feed');
    try {
      const button = (name) => page.getByRole('button', { name, exact: true });
      await button('精密称量').click();
      await page.getByPlaceholder('扫描或输入物料批号').fill(lot);
      await button('读取配方与秤').click();
      const panel = page.getByRole('region', { name: '精密称量投料' });
      await panel.getByLabel('毛重 / 数量').fill('500');
      await button('核对净量').click();
      await button('确认称量投料 0.25 袋').click();
      await page.getByText(/称量入账 0.25 袋/).waitFor();
      assert.equal((await api('lot-ledger?lot=' + lot)).balance.consumed, 1.75);
      console.log('bound scoped mobile user completed 0.25, ledger 1.75');
    } catch (e) {
      console.log((await page.locator('body').innerText()).slice(0, 600));
      throw e;
    }
  } finally {
    await page.close();
  }
}
