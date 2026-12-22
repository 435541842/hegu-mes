import { randomBytes, createHash } from 'node:crypto';
import net from 'node:net';
import http from 'node:http';
import { mkdtempSync, writeFileSync, readdirSync, rmSync } from 'node:fs';
import { execFile } from 'node:child_process';
import { promisify } from 'node:util';
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5281');
let cookie = '',
  checks = 0;
async function api(path, body, expected = 200) {
  const res = await fetch(base + '/api/v1/' + path, {
    method: body ? 'POST' : 'GET',
    headers: {
      Cookie: cookie,
      'Content-Type': 'application/json',
      'X-Mes': '1',
    },
    body: JSON.stringify(body),
  });
  const text = await res.text();
  if (expected === 'race') return res.status;
  assert.equal(res.status, expected, path + ' ' + text.slice(0, 300));
  if (res.headers.has('set-cookie'))
    cookie = res.headers.get('set-cookie').split(';')[0];
  checks++;
  return text ? JSON.parse(text) : {};
}
const login = (login) => api('login', { login });
const act = (name, p, status) =>
  api(
    'actions/' + name,
    { device: 'D01', terminal: 'test-a', id: randomUUID(), ...p },
    status,
  );
await login('admin');

const month = '2024-03',
  note = '能源验收',
  point = 'Energy.Total';
const token = randomBytes(32).toString('hex'),
  digest = createHash('sha256').update(token).digest('hex');
const meterConfig = (meter, kind = '电', billing = true) => ({
  meter,
  kind,
  billing,
  line: 1,
  workshop: '烘焙车间',
  start: '2024-02',
  point,
  limit: kind === '电' ? 1.2 : 0,
  night: kind === '水' ? 0.5 : 0,
  gap: 26,
  revision: 0,
  digest,
  note,
});
const read = (meter = 'EM-01') =>
  api('energy?month=' + month + '&meter=' + meter);
const send = async (meter, samples, status = 200, key = token) => {
  const res = await fetch(base + '/api/v1/energy/push', {
    method: 'POST',
    headers: {
      Authorization: 'Bearer ' + key,
      'Content-Type': 'application/json',
      'X-Mes': '1',
    },
    body: JSON.stringify({ meter, point, samples }),
  });
  const text = await res.text();
  assert.equal(res.status, status, text.slice(0, 180));
  checks++;
  return JSON.parse(text);
};
const sample = (hour, value) => ({
  id: randomUUID(),
  observed: new Date(
    Date.parse('2024-03-01T00:00:00+08:00') + hour * 3600000,
  ).toISOString(),
  value,
});
const price = (kind, normal = 1) => ({
  month,
  kind,
  normal,
  peak: 2,
  valley: 0.5,
  hours:
    kind === '电'
      ? '谷'.repeat(8) + '平'.repeat(8) + '峰'.repeat(8)
      : '平'.repeat(24),
  revision: 0,
  note,
});
const first = meterConfig('EM-01');
await act('energyMeter', first);
await act('energyMeter', first, 409);
await act('energyRate', { ...price('电'), hours: '峰' }, 422);
const begin = sample(-1, 99),
  end = sample(745, 845);
await send(first.meter, [begin], 403, '0'.repeat(64));
assert.equal((await send(first.meter, [end, begin])).inserted, 2);
assert.equal((await send(first.meter, [begin])).inserted, 0);
await send(first.meter, [sample(6, 777), { ...begin, value: 0 }], 409);
const missing = await read();
assert.equal(missing.ready, false);
assert.equal(missing.rows[0].current.gaps, 1);
assert.equal(missing.rows[0].current.fee, null);
assert(!JSON.stringify(missing).includes(digest));
assert.equal(missing.state.outputs[0].qty, 30);
const post = (d) => ({
  month,
  revision: d.state.revision,
  fingerprint: d.fingerprint,
  note,
});
await act('energyPost', post(missing), 409);
for (const [meter, kind, mult] of [
  ['EM-01', '电', 1],
  ['WM-01', '水', 2],
  ['GM-01', '燃气', 3],
  ['ST-01', '蒸汽', 4],
  ['SUB-01', '电', 0.5],
]) {
  if (meter !== 'EM-01')
    await act('energyMeter', meterConfig(meter, kind, meter !== 'SUB-01'));
  if (meter !== 'SUB-01') await act('energyRate', price(kind));
  const readings = Array.from({ length: 32 }, (_, i) =>
    sample(
      i * 24,
      100 +
        i * 24 * mult +
        (kind === '电' && i > 0 && i < 31
          ? Math.round(Math.sin(i * 1.5) * 6)
          : 0),
    ),
  );
  if (kind === '水') readings.push(sample(1, 102));
  await send(meter, readings.reverse());
}
await send(
  first.meter,
  Array.from({ length: 29 }, (_, i) => sample((i - 29) * 24, 3 * i)),
);
let d = await read();
assert.equal(d.rows.find((r) => r.config.meter === 'EM-01').previous, 100);
assert(d.ready);
assert.equal(d.rows.find((r) => r.config.kind === '水').current.nightFlow, 1);
assert.deepEqual(d.fees, { 电: 868, 水: 1488, 燃气: 2232, 蒸汽: 2976 });
const beforeLink=await act('costRun',{note});
await act('costClose',{month,revision:0,run:beforeLink.run,note},409);
const correction = {
  meter: first.meter,
  observed: sample(6, 0).observed,
  value: 90,
  note,
};
await act('energyRead', correction);
await act('energyRead', correction, 409);
d = await read();
assert.equal(d.ready, false);
const replace = d.state.samples.find((s) => s.value === 90).id;
await act('energyRead', { ...correction, replace, value: 106 });
await act('energyRead', { ...correction, replace, value: 107 }, 409);
d = await read();
assert(d.ready);
await act('energyRate', { ...price('水', 1.5), revision: 1 });
await act('energyPost', post(d), 409);
await act('costPool', {
  month,
  basis: '产量',
  revision: 0,
  labor: 10,
  depreciation: 2,
  water: 8,
  power: 20,
  note,
});
d = await read();
const id = randomUUID();
await act('energyPost', { ...post(d), id });
await act('energyPost', { ...post(d), id });
await act('energyPost', post(await read()), 409);
const pool = (await api('cost-period?month=' + month)).pool;
assert.equal(pool.labor, 10);
assert.equal(pool.water, 2232);
assert.equal(pool.gas, 2232);
assert.equal(pool.steam, 2976);
assert.equal(pool.revision, 2);
const update = {
  month,
  basis: '产量',
  revision: 2,
  labor: 12,
  depreciation: 2,
  water: pool.water,
  power: pool.power,
  note,
};
await act('costPool', { ...update, power: 0 }, 409);
await act('costPool', update);
const set = (kind, target, price, extra = {}) =>
  act('costInput', { kind, target, price, revision: 0, note, ...extra });
for (const [code, price] of [
  ['F33', 2],
  ['PK33', 1],
]) {
  await set('批号价', code, price);
  await set('标准价', code, price);
}
await set('加工费', 'CP-33-1', 1, { labor: 4, overhead: 1 });
await set('加工费', 'CP-33-2', 1, { labor: 6, overhead: 3 });
const close = async (status = 200) =>
  act(
    'costClose',
    { month, run: (await act('costRun', { note })).run, revision: 0, note },
    status,
  );
await act('energyRate', { ...price('水'), revision: 2 });
await close(409);
await act('energyPost', post(await read()));
await close();
const journal = (await api('cost-period?month=' + month)).journal;
assert.equal(
  journal.lines.find((l) => l.account === '生产成本-蒸汽').credit,
  2976,
);
assert.equal(
  journal.lines.find((l) => l.account === '生产成本-燃气').credit,
  2232,
);
// The extra 06:00 reading shifts 4/3 CNY of consumption out of valley hours.
assert.equal(pool.power, 869.33);
assert.equal(journal.amount, 869.33 + 1488 + 2232 + 2976 + 14 + 91 + 14);
const dashboard=(await api('group?month=2024-03')).sites[0].stats
assert.equal(dashboard.finance.settled,journal.amount)
assert.equal(dashboard.energy.usage['电'],744)
assert.equal(dashboard.energy.fees['电'],869.33)
const shipped=(await api('group?month=2024-04')).sites[0].stats
assert.equal(shipped.finance.revenue,300)
assert.equal(shipped.finance.profit,300-journal.amount)
await act('energyRate', { ...price('水'), revision: 3 }, 409);
await act('energyPost', post(await read()), 409);
await act('energyMeter', meterConfig('BAD'), 409);
await act('energyMeter', {
  ...first,
  revision: 1,
  disconnect: true,
  digest: null,
});
await send(first.meter, [begin], 403);
await login('viewer');
await read();
await act('energyRate', price('水'), 403);
await login('operator');
await api('energy', undefined, 403);
await login('admin');
console.log('能源费率、跨月、冲突、权限、成本与结转通过', checks);

const temp = mkdtempSync('.local/ems-test-');
const serve = async (server) => {
  await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
  return server.address().port;
};
let malformed = false,
  drop = true,
  reads = 0;
const plc = net.createServer((socket) => {
  socket.on('error', (err) => assert.equal(err.code, 'ECONNRESET'));
  let packet = Buffer.alloc(0);
  socket.on('data', (chunk) => {
    packet = Buffer.concat([packet, chunk]);
    if (packet.length < 12) return;
    assert.equal(packet.subarray(2).toString('hex'), '000000060104000a0004');
    const reply = Buffer.alloc(17);
    packet.copy(reply, 0, 0, 8);
    reply.writeUInt16BE(11, 4);
    reply[8] = 8;
    if (malformed) reply[0] ^= 1;
    reply.writeUInt16BE(151 + reads++, 9);
    reply.writeUInt16BE(2, 11);
    reply.writeUInt16BE(1, 13);
    reply.writeUInt16BE(1001, 15);
    socket.write(reply.subarray(0, 5));
    setTimeout(() => socket.end(reply.subarray(5)), 5);
  });
});
const balance = net.createServer((socket) => socket.end('98.75\r\n'));
const relay = http.createServer(async (req, res) => {
  let body = '';
  for await (const chunk of req) body += chunk;
  const result = await fetch(base + req.url, {
    method: 'POST',
    headers: {
      'X-Mes': '1',
      'Content-Type': 'application/json',
      Authorization: req.headers.authorization,
    },
    body,
  });
  if (drop) {
    drop = false;
    res.writeHead(503);
    res.end();
    return;
  }
  res.writeHead(result.status, { 'content-type': 'application/json' });
  res.end(await result.text());
});
try {
  const port = await serve(plc),
    scalePort = await serve(balance),
    proxy = await serve(relay);
  const worker =
    process.env.IO_WORKER ||
    'src/Hegu.MES.Worker/bin/Debug/net10.0/Hegu.MES.Worker.dll';
  const run = async (cfg, key, code = 0) => {
    writeFileSync(cfg.tokenFile, key, { mode: 0o600 });
    writeFileSync(temp + '/config.json', JSON.stringify(cfg));
    const result = await promisify(execFile)(
      'dotnet',
      [worker, '--collect', temp + '/config.json', '--once'],
      { timeout: 20000 },
    ).catch((e) => e);
    assert.equal(result.code || 0, code, result.stderr?.slice(0, 340));
  };

  const cfg = {
    machine: 'SUB-01',
    protocol: 'Modbus TCP',
    point,
    host: '127.0.0.1',
    port,
    server: 'http://127.0.0.1:' + proxy,
    tokenFile: temp + '/key',
    spool: temp + '/queue',
    function: 4,
    address: 10,
    length: 4,
    total: 0,
    energyPerUnit: 0.01,
  };
  await run(cfg, token, 2);
  assert.equal(
    readdirSync(cfg.spool).filter((f) => f.endsWith('.pending')).length,
    1,
  );
  await run(cfg, token);
  assert.equal(
    readdirSync(cfg.spool).filter((f) => f.endsWith('.pending')).length,
    0,
  );
  const now = await api('energy?meter=SUB-01');
  assert.deepEqual(
    now.state.samples.map((s) => s.value),
    [1.52, 1.51],
  );
  console.log('Modbus TCP 表计读数、倍率与回执丢失补传通过');
} finally {
  plc.close();
  balance.close();
  relay.close();
  rmSync(temp, { recursive: true, force: true });
}
