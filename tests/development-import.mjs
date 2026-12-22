import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5281');
let checks = 0;
function client(terminal = randomUUID()) {
  const cookies = new Map();
  async function api(path, body, expected = 200, headers = {}) {
    const res = await fetch(base + '/api/v1/' + path, {
      method: body ? 'POST' : 'GET',
      headers: {
        Cookie: [...cookies.values()].join('; '),
        'Content-Type': 'application/json',
        'X-Mes': '1',
        'X-Terminal': terminal,
        ...headers,
      },
      body: JSON.stringify(body),
    });
    const text = await res.text();
    assert.equal(res.status, expected, path + ' ' + text.slice(0, 250));
    for (const raw of res.headers.getSetCookie())
      cookies.set(raw.split('=')[0], raw.split(';')[0]);
    checks++;
    return text ? JSON.parse(text) : {};
  }
  const act = (action, p, status) =>
    api(
      'actions/' + action,
      { id: randomUUID(), device: 'D01', terminal, ...p },
      status,
    );
  return {
    api,
    cookies,
    terminal,
    act,
    state: () => api('state'),
    login: (login, password, status) =>
      api('login', { login, password }, status),
  };
}
import {
  zipSync,
  unzipSync,
  strToU8,
  strFromU8,
} from '../web/node_modules/fflate/esm/index.mjs';
import { setTimeout as delay } from 'node:timers/promises';
const admin = client(),
  viewer = client(),
  worker = client();
await admin.login('admin');
await viewer.login('viewer');
await worker.login('worker');
const day = (await admin.state()).today;
const prefix = 'ASY-' + randomUUID().slice(0, 6);
const header = [
  '类型',
  '批号或工单号',
  '客商名称',
  '物料或产品编码',
  '数量',
  '生产日期',
  '收货日或计划日',
  '仓区',
  '产线号',
];
function workbook(data) {
  const rows = [header, ...data]
    .map(
      (values, i) =>
        '<row r="' +
        (i + 1) +
        '">' +
        values
          .map(
            (s, j) =>
              '<c r="' +
              String.fromCharCode(65 + j) +
              (i + 1) +
              '" t="inlineStr"><is><t>' +
              s +
              '</t></is></c>',
          )
          .join('') +
        '</row>',
    )
    .join('');
  return zipSync({
    'xl/worksheets/sheet1.xml': strToU8(
      '<worksheet><sheetData>' + rows + '</sheetData></worksheet>',
    ),
  });
}
async function raw(user, path, body, status = 200) {
  const r = await fetch(base + '/api/v1/transfers/' + path, {
    method: body ? 'POST' : 'GET',
    headers: {
      'X-Mes': '1',
      ...(!body && { 'X-Mes-Envelope': '1' }),
      Cookie: [...user.cookies.values()].join('; '),
    },
    body,
  });
  assert.equal(r.status, status, path + ' ' + r.status);
  checks++;
  return r;
}
async function upload(data, user = admin, status = 200, key = randomUUID()) {
  const r = await raw(user, 'upload?id=' + key, workbook(data), status);
  if (status === 200) assert.equal((await r.json()).id, key);
  return key;
}
async function wait(id, status, user = admin) {
  for (let i = 0; i < 150; i++) {
    const t = (await user.api('transfers')).find((r) => r.id === id);
    if (t && t.status === status) return t;
    if (t && !['排队中', '处理中'].includes(t.status))
      assert.fail(JSON.stringify(t));
    await delay(200);
  }
  assert.fail('transfer timeout ' + id);
}
const control = (t, op, status = 200) =>
  admin.api(
    'transfers/' + t.id + '/control',
    { op, attempt: t.attempt, stage: t.stage, note: '盘点核对' },
    status,
  );

const order = ['计划工单', prefix + 'WO', '', 'PLM27', '5', '', day, '', '1'];
const opening = [
  '期初库存',
  prefix,
  '研发测试',
  'FO27',
  '20',
  day,
  day,
  '原料库',
];
const ready = await wait(await upload([opening]), '待确认');
await admin.act('qSpec', {
  stage: 'IQC',
  item: 'FO27',
  version: 0,
  enabled: true,
  samples: 1,
  accept: 0,
  retention: 0,
  tests: [{ name: '重量', unit: 'g', low: 95, high: 105 }],
  note: '测试入库',
});
await control(ready, '确认');
assert.equal((await wait(ready.id, '有错误')).errors, 1);
assert.equal((await wait(await upload([order, opening]), '有错误')).errors, 2);
assert(!(await admin.state()).lots.some((l) => l.code === prefix));
console.log('PLM and IQC bulk import gating passed');
