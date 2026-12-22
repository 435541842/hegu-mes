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
  const p = await open('admin', 1440, 'security');
  const g = p.locator('.govern');
  const shot = (k) => p.screenshot({ path: '.local/v45-' + k + '.png' });
  const change = async (name) => {
    await btn(g, name).click();
    await g.getByLabel('处理依据').fill('试点管控操作核实');
    const wait = p.waitForResponse(
      (r) => r.url().endsWith('/governance') && r.request().method() === 'POST',
    );
    await btn(g, '确认提交').click();
    const res = await wait;
    assert.equal(res.status(), 200, await res.text());
    await g.locator('dialog').waitFor({ state: 'hidden' });
  };
  await btn(p, '审计中心').click();
  await btn(g, '管控策略').click();
  await g.getByLabel('启用导出审批').check();
  await change('保存管控策略');
  await btn(g, '审计记录').click();
  await g.getByLabel('审计类型').selectOption('变更');
  await g.locator('.diff').first().waitFor();
  await shot('changes');
  const leader = await open('leader', 1350, 'home');
  const panel = leader.locator('.report');
  await btn(leader, '自定义报表').click();
  await panel.locator('tbody tr').first().waitFor();
  leader.once('dialog', (d) => d.accept());
  await btn(panel, 'Excel').click();
  await panel.getByText(/已提交审批/).waitFor();
  await btn(g, '刷新审计').click();
  await btn(g, '导出审批').click();
  await btn(g, '批准').first().waitFor();
  await shot('approvals');
  await change('批准');
  const dl = leader.waitForEvent('download');
  await btn(panel, 'Excel').click();
  const file = await dl;
  await file.saveAs('.local/v45-approved.xlsx');
  const { readFileSync } = await import('node:fs');
  const { unzipSync, strFromU8 } = await import('fflate');
  const xml = strFromU8(
    unzipSync(readFileSync('.local/v45-approved.xlsx'))[
      'xl/worksheets/sheet1.xml'
    ],
  );
  assert(xml.includes('内部资料 · leader'));
  await btn(g, '归档校验').click();
  await change('封存新记录');
  await shot('archive');
  await btn(g, '管控策略').click();
  await shot('policy');
  await p.setViewportSize({ width: 390, height: 850 });
  await btn(g, '审计记录').click();
  await g.evaluate((el) => el.scrollIntoView({ block: 'start' }));
  await p.evaluate(() => window.scrollBy(0, -75));
  await shot('mobile');
  assert(await g.evaluate((el) => el.scrollWidth <= el.clientWidth + 1));
  assert.deepEqual(errors, []);
  console.log(
    'Audit browser: policy, changes, dual review, watermark, archive and mobile passed',
  );
} finally {
  await browser.close();
}
