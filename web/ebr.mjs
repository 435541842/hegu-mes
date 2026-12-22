import { chromium } from './browser.mjs';
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import { setTimeout as pause } from 'node:timers/promises';

const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5401');
const log = process.argv[2];
assert(log.startsWith(process.cwd() + '/.local/ebr-'));
const schema = readFileSync(log, 'utf8').match(
  /^MES_TEST_SCHEMA=(test_[0-9a-f]{32})$/m,
)?.[1];
assert.match(schema, /^test_[0-9a-f]{32}$/);
const sql = (statement) =>
  execFileSync(
    'psql',
    [
      '-XAtqw',
      '-h',
      '127.0.0.1',
      '-p',
      process.env.HEGU_TEST_PORT || '55437',
      '-U',
      'hegu',
      '-d',
      'postgres',
      '-v',
      'ON_ERROR_STOP=1',
      '-c',
      'set search_path=' + schema + '; ' + statement,
    ],
    { stdio: ['ignore', 'pipe', 'pipe'] },
  )
    .toString()
    .trim();
let cookie = '',
  checks = 0;
const terminal = randomUUID();
async function api(path, body, status = 200) {
  const res = await fetch(base + '/api/v1/' + path, {
    method: body ? 'POST' : 'GET',
    headers: {
      Cookie: cookie,
      'X-Mes': '1',
      'X-Terminal': terminal,
      'Content-Type': 'application/json',
    },
    body: JSON.stringify(body),
  });
  const data = await res.text();
  assert(
    [status].flat().includes(res.status),
    path + ' ' + res.status + ' ' + data.slice(0, 240),
  );
  if (res.headers.has('set-cookie'))
    cookie = res.headers.get('set-cookie').split(';')[0];
  checks++;
  return data ? JSON.parse(data) : {};
}
const login = (login) => api('login', { login });
const act = (k, p, status) =>
  api(
    'actions/' + k,
    { id: randomUUID(), device: 'D01', terminal, ...p },
    status,
  );
await login('admin');
const note = '实物复核';
const browser = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
});
const page = await browser.newPage();
const photo = await page.evaluate(
  () => document.createElement('canvas').toDataURL('image/jpeg').split(',')[1],
);
await browser.close();
const state = () => api('state');
await act('product', {
  code: 'TS',
  name: '测试配方',
  bom: 'RM01',
  rates: '0.1',
  mode: '数量',
  limit: 10,
  strict: true,
});
const line = 15;
await act('configure', {
  line,
  minutes: 30,
  report: '工位独立',
  allocation: '指定设备',
  interval: 30,
  printing: '按需打印',
  printer: '包装区 01',
  backup: '包装区 02',
  failure: '暂停装箱',
  stations: '投料=D01,D02',
});
const sop = (action, data) =>
  api('sop', { action, line, id: randomUUID(), note, ...data });
const doc = await sop('save', {
  station: '投料',
  product: 'TS',
  process: '投料',
  title: '投料前批号与净重检查',
  steps: ['核对批号与有效期', '复核投料重量'],
});
await sop('submit', doc);
await login('qc');
await sop('approve', { doc: doc.doc, revision: 2 });
await login('admin');
const { wo } = await act('order', { line, product: 'TS', qty: 15 });
const { batch } = await act('start', { wo });
for (const kind of ['清场', '首袋喷码'])
  await act('inspect', { batch, kind, passed: true, photo });
const lot = 'FIX08',
  item = { batch, lot, qty: 1 },
  target = 'D01';
await act('receive', {
  material: 'RM01',
  lot,
  qty: 9,
  made: (await state()).today,
  supplier: '纠错验证',
});

await act('issue', { ...item, target });
const binding = { doc: doc.doc, batch, device: 'D01' };
await sop('sign', binding);
await sop('check', { ...binding, revision: 1, step: 1 });
await sop('check', { ...binding, revision: 2, step: 2 });
await act('feed', item);
await act('report', { batch, qty: 10 });
const read = async (version = 0) =>
  api('ebr?batch=' + batch + '&version=' + version);
const write = (action, data = {}, status = 200) =>
  api('ebr', { action, batch, id: randomUUID(), note, ...data }, status);
const head = await read();
assert(head.live.gaps.length > 0);
await write('submit', { digest: head.live.digest }, 409);
const sample = { temperature: 21.6, humidity: 51, point: '投料台' };
await write('observe', { ...sample, humidity: 123 }, 422);
await write('observe', { ...sample, observed: '2021-01-01T00:00:00Z' }, 422);
await write('observe', sample);
await act('close', { batch });
await act('stock', { batch });
const job = await act('print', { batch, qty: 10 });
await act('printed', { batch, qty: 10, job: job.id });
await act('label', { batch, qty: 10 });
await act('inspect', { batch, kind: '终检', passed: true });
await act('inspect', {
  batch,
  kind: '巡检',
  metal: true,
  seal: true,
  weightOk: true,
  grams: 81,
});
await login('qc');
await act('release', { batch, qty: 1 });
const released = await read();
assert.deepEqual(released.live.gaps, []);
assert(released.live.counts['工位指导'] >= 4);
const logEntries = await api('ebr?batch=' + batch + '&section=操作流水');
assert(logEntries.rows.some((e) => e.动作 === 'feed' && e.账号 === 'admin'));
assert.equal(released.live.counts['设备与环境'], 1);
assert((await api('ebr?q=' + lot)).items.some((x) => x.code === batch));
assert.equal(
  (await api('ebr?batch=' + batch + '&section=物料平衡')).rows[0].净耗,
  1,
);
const v1 = { id: randomUUID(), digest: released.live.digest };
await write('submit', v1, 403);
await login('admin');
await write('submit', { ...v1, digest: 'stale' }, 409);
assert.deepEqual(await write('submit', v1), await write('submit', v1));
await write('submit', { ...v1, note: '变化' }, 409);
const qa = { version: 1, step: 1, digest: v1.digest };
await write('review', qa, 403);
await login('qc');
assert(
  (await api('messages?category=ebr')).items.some((x) => x.code === batch),
);
await write('review', qa);
await api('ebr/export', { batch, version: 1 }, 409);
await login('warehouse');
await api('ebr?batch=' + batch, undefined, 403);
await act('ship', { batch, qty: 1, customer: '试验客户' });
await login('leader');
const final = { ...qa, step: 2 };
await write('archive', final, 409);
await write('reject', final);
const original = await read(1);
assert.notEqual(original.snapshot.digest, original.live.digest);
assert.equal(original.snapshot.state, '退回');
const v2 = { ...final, step: 3, digest: original.live.digest };
await write('submit', v2);
const next = { version: 2, step: 1, digest: v2.digest };
await login('qc');
await write('review', next);
await login('leader');
await write('archive', { ...next, step: 2 }, 403);
await login('admin');
await write('archive', { ...next, step: 2 });
const done = await read(2);
assert.equal(done.snapshot.reviews.length, 3);
assert.equal(done.snapshot.state, '已归档');
await write('submit', { ...next, step: 3 }, 409);
assert((await api('ebr/export', { batch, version: 2 })).watermark);
assert.throws(() => sql('delete from ebr_pages'));
assert.throws(() => sql('truncate ebr_reviews'));
assert.throws(() =>
  sql(
    'insert into ebr_pages select batch,version,section,page+8,content from ebr_pages',
  ),
);
await login('viewer');
await api('ebr/export', { batch, version: 2 }, 403);
await write('observe', sample, 403);
await login('warehouse');
await act('ship', { batch, qty: 1, customer: '补发客户' });
await login('admin');
const changed = await read(2);
assert.notEqual(changed.live.digest, changed.snapshot.digest);
assert.equal(changed.snapshot.digest, done.snapshot.digest);
assert.equal(
  (await api('ebr?batch=' + batch + '&version=2&section=批次与配方')).rows[0]
    .发货,
  1,
);
assert.equal(
  (await api('ebr?batch=' + batch + '&section=批次与配方')).rows[0].发货,
  2,
);
console.log(
  '批次生产、环境、追溯、权限、幂等、在审变化、退回、归档、出库与补版通过',
  checks,
);
const gov = (op, data, status) =>
  api('governance', { op, note, ...data }, status);
const policy = (await api('governance')).policy;
await gov('policy', { ...policy, approval: true });
await login('leader');
const file = { batch, version: 2 };
assert((await api('ebr/export', file)).ask);
const pending = await api('ebr/export?apply=true', file);
assert(pending.ticket);
await login('admin');
await gov('approve', { id: pending.ticket });
await login('leader');
assert((await api('ebr/export', file)).watermark);
await login('admin');

const setup = async (kind, p) =>
  (await api('security', { kind, note, ...p })).id;
const unit = await setup('unit', {
  name: '限一线',
  lines: [1],
  zones: ['原料库'],
});
const post = await setup('post', { name: '测量员', supervisor: false });
const role = await setup('role', {
  name: '环境登记',
  template: 'worker',
  menus: ['ebr'],
  actions: ['ebrObserve'],
  enabled: true,
});
const identity = { login: 'ebr.sample', password: 'Ebr!' + randomUUID() };
await setup('member', {
  ...identity,
  unit,
  post,
  fullName: '测量员',
  enabled: true,
  emergency: false,
  assignments: [{ role }],
});
await api('login', identity);
assert.deepEqual(
  (await api('ebr')).lines.map((x) => x.id),
  [1],
);
await api('ebr?batch=' + batch + '&version=2&section=操作流水', undefined, 403);
await write('observe', sample, 403);
await api('ebr/export', file, 403);
await login('admin');
console.log('归档导出审批、动态菜单及跨线隔离通过，累计', checks);
if (process.env.BROWSER_TEST === '1') {
  const b = await chromium.launch({
    executablePath:
      process.env.CHROME ||
      '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
    args: ['--disable-gpu'],
  });
  const errors = [];
  let p, root;
  async function open(user) {
    p = await b.newPage({ viewport: { width: 1440, height: 985 } });
    p.setDefaultTimeout(13000);
    p.on('pageerror', (e) => errors.push(e.message));
    assert.equal(
      (
        await p.request.post(base + '/api/v1/login', {
          headers: { 'X-Mes': '1' },
          data: { login: user },
        })
      ).status(),
      200,
    );
    await p.goto(base + '/#ebr');
    root = p.locator('.ebr');
    await root.locator('.batchRow').filter({ hasText: batch }).waitFor();
  }
  const click = async (name) =>
    root.getByRole('button', { name, exact: true }).click();
  const shot = async (name) => {
    await pause(300);
    assert(
      await p.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth,
      ),
    );
    await p.screenshot({ path: '.local/v59-' + name + '.png' });
  };
  const enter = () =>
    root.locator('.batchRow').filter({ hasText: batch }).click();
  try {
    await open('leader');
    await shot('list');
    await root.getByPlaceholder(/完整原料/).fill(lot);
    await click('查询');
    await enter();
    await root
      .getByPlaceholder('编制说明或补充原因')
      .fill('补录本批次第二次发货记录');
    await click('提交质审');
    await root.getByText(/V3 · 待质审/).waitFor();
    await p.close();
    await open('qc');
    await enter();
    await click('V3 · 待质审');
    await root
      .getByPlaceholder('审核意见或退回原因')
      .fill('发货数量、终检与留样凭据核对通过');
    await root.getByRole('button', { name: /质检与整改/ }).click();
    await root.locator('.detail59 article').first().waitFor();
    await shot('review');
    await click('质审通过');
    await root.getByText(/V3 · 待终审/).waitFor();
    await p.close();
    await open('admin');
    await enter();
    await click('V3 · 待终审');
    await root
      .getByPlaceholder('审核意见或退回原因')
      .fill('批准归档，保留前版及出库记录');
    await click('终审归档');
    await root.getByText('V3 · 已归档').waitFor();
    await root.getByRole('button', { name: /物料平衡/ }).click();
    await root.locator('.detail59 article').first().waitFor();
    await shot('archive');
    await p.close();
    await open('leader');
    await enter();
    await click('V3 · 已归档');
    p.once('dialog', (dialog) => dialog.accept());
    const approval = p.waitForResponse((r) =>
      r.url().includes('/ebr/export?apply=true'),
    );
    await click('导出归档 PDF');
    const ticket = (await (await approval).json()).data.ticket;
    assert(ticket);
    await gov('approve', { id: ticket });
    const download = p.waitForEvent('download');
    await click('导出归档 PDF');
    const pdf = await download;
    await pdf.saveAs('.local/v59-sample.pdf');
    const bytes = readFileSync('.local/v59-sample.pdf');
    assert.equal(bytes.subarray(0, 4).toString(), '%PDF');
    assert(bytes.toString('latin1').match(/\/Type \/Page /g).length >= 2);
    await p.setViewportSize({ width: 390, height: 844 });
    await shot('mobile');
    await click('批次列表');
    await root.getByPlaceholder(/完整原料/).fill('B-1');
    await click('查询');
    await root.locator('.batchRow').filter({ hasText: 'B-1' }).first().click();
    await click('登记环境');
    await root.getByLabel('测点').fill('包装间');
    await root.getByLabel('温度 ℃').fill('22');
    await root.getByLabel('湿度 %RH').fill('52');
    await root.getByPlaceholder('测量说明').fill('班中检查');
    await click('保存实测');
    await root.getByRole('button', { name: /设备与环境/ }).click();
    await root.locator('.detail59').getByText('包装间').waitFor();
    await shot('observe');
    assert.deepEqual(errors, []);
    console.log('浏览器补版、质审、终审、归档 PDF、手机登记环境通过');
  } catch (e) {
    console.error((await p.locator('body').innerText()).slice(-490));
    await p.screenshot({ path: '.local/v59-error.png' });
    throw e;
  } finally {
    await b.close();
  }
}
if (process.env.EBR_LOAD === '1') {
  sql(
    "begin; set local mes.bulk_transfer='yes'; insert into events(id,action,actor,device,batch,at) select 'ebr-load-'||n,'scan','worker','D01','B-1',now()+n*interval '1 millisecond' from generate_series(1,100000) n;commit; analyze events",
  );
  let start = Date.now();
  const summary = await api('ebr?batch=B-1');
  assert(summary.live.counts['操作流水'] >= 100000);
  const elapsed = Date.now() - start;
  start = Date.now();
  const block = await api('ebr?batch=B-1&section=操作流水&page=998');
  assert.equal(block.rows.length, 100);
  console.log(
    '十万流水完整性耗时',
    elapsed,
    'ms，深页',
    Date.now() - start,
    'ms，响应',
    JSON.stringify(block).length,
  );
}
