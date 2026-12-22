import { randomBytes, createHash } from "node:crypto";
import net from "node:net";
import http from "node:http";
import { mkdtempSync, writeFileSync, readdirSync, rmSync } from "node:fs";
import { execFile } from "node:child_process";
import { promisify } from "node:util";
import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
const base = process.env.BASE;
assert.equal(base, "http://127.0.0.1:5281");
let cookie = "",
  checks = 0;
async function api(path, body, expected = 200) {
  const res = await fetch(base + "/api/v1/" + path, {
    method: body ? "POST" : "GET",
    headers: {
      Cookie: cookie,
      "Content-Type": "application/json",
      "X-Mes": "1",
    },
    body: JSON.stringify(body),
  });
  const text = await res.text();
  if (expected === "race") return res.status;
  assert.equal(res.status, expected, path + " " + text.slice(0, 300));
  if (res.headers.has("set-cookie"))
    cookie = res.headers.get("set-cookie").split(";")[0];
  checks++;
  return text ? JSON.parse(text) : {};
}
const login = (login) => api("login", { login });
const act = (name, p, status) =>
  api(
    "actions/" + name,
    { device: "D01", terminal: "test-a", id: randomUUID(), ...p },
    status,
  );
await login("admin");
const machine = "EQ-025",
  note = "设备验收",
  part = "BR-25";
const asset = {
  machine,
  name: "自动包装机",
  model: "PK-800",
  line: 1,
  owner: "包装班组",
  unit: "箱",
  ideal: 10,
  inspectDays: 1,
  maintainDays: 30,
  instructions: "检查传动与温控",
  protocol: "OPC UA",
  point: "Line1.Packer",
  enabled: true,
  revision: 0,
  note,
};

const key = () => randomBytes(32).toString("hex");
const digest = (s) => createHash("sha256").update(s).digest("hex");
const token = key(),
  point = { machine, protocol: "Modbus TCP", point: "Line1.Counter" };
const binding = {
  ...point,
  enabled: true,
  revision: 0,
  timeoutSeconds: 3600,
  low: 95,
  high: 105,
  digest: digest(token),
  note,
};
await act("machineSave", { ...asset, ...point });
await act("ioBind", { ...binding, timeoutSeconds: 0 }, 422);
await act("ioBind", { ...binding, low: 106 }, 422);
await act("ioBind", { ...binding, digest: null }, 422);
await act("ioBind", binding);
await act("ioBind", binding, 409);
await act(
  "machineSave",
  { ...asset, ...point, point: "Different", revision: 1 },
  409,
);
const read = () => api("telemetry?machine=" + machine);
const send = async (samples, status = 200, secret = token, source = point) => {
  const res = await fetch(base + "/api/v1/telemetry/push", {
    method: "POST",
    headers: {
      "X-Mes": "1",
      "Content-Type": "application/json",
      Authorization: "Bearer " + secret,
    },
    body: JSON.stringify({ ...source, samples }),
  });
  const text = await res.text();
  assert.equal(res.status, status, text.slice(0, 200));
  checks++;
  return status === 200 ? JSON.parse(text) : null;
};
const now = Date.now();
const sample = (t, n, extra = {}) => ({
  id: randomUUID(),
  observed: new Date(t).toISOString(),
  total: n,
  rejects: 1,
  running: true,
  ...extra,
});
const recent = sample(now - 4000, 130, { grams: 106 });
assert.equal((await read()).rows[0].status, "待采集");
await send([recent], 403, key());
await send([recent], 403, token, { ...point, point: "wrong" });
await send([sample(now + 90000, 10)], 422);
await send([recent, recent], 422);
await send([recent, sample(now - 5000, 1, { rejects: 10 })], 422);
await send([sample(now - 6000, 10, { grams: 0.0001 })], 422);
await send([sample(now - 7000, 10, { fault: "通信失败" })], 422);
assert.equal((await read()).samples.length, 0);
const old = sample(now - 4000000, 100);
await send([old]);
assert.equal((await read()).rows[0].status, "离线");
const copies = await Promise.all([send([recent]), send([recent])]);
assert.equal(copies[0].inserted + copies[1].inserted, 1);
await send([sample(now - 6200, 20), { ...recent, total: 101 }], 409);
await send([{ ...recent, id: randomUUID() }], 409);
assert.equal((await read()).samples.length, 2);
await send([sample(now - 5000, 120)]);
const data = await read();
assert(!JSON.stringify(data).includes(binding.digest));
assert.equal(data.rows[0].total, 130);
assert.equal(data.rows[0].status, "重量越限");
const day = (await api("oee?section=entry")).previous;
const preview = () =>
  api("oee?section=preview&day=" + day + "&machine=" + machine + "&shift=白班");
const window = await preview();
assert(window.signal.issue);
const shift = Array.from({ length: 13 }, (_, i) =>
  sample(Date.parse(window.starts + "+08:00") + i * 3600000, 200 + i * 30, {
    rejects: 2 + i,
  }),
);
await send(shift.filter((_, i) => i !== 5));
assert.match((await preview()).signal.issue, /间隔/);
await send([shift[5]]);
const signal = (await preview()).signal;
assert.deepEqual([signal.issue, signal.total, signal.rejects], [null, 360, 12]);
const entry = {
  machine,
  day,
  shift: "白班",
  starts: window.starts,
  ends: window.ends,
  source: "联网采集",
  ideal: 10,
  total: 360,
  rejects: 12,
  note,
  revision: 0,
};
await act("oeeSave", { ...entry, total: 359 }, 409);
await act("oeeSave", entry);
const version = (await api("oee?section=versions&q=" + machine)).rows[0];
assert.deepEqual(
  [
    version.source,
    version.evidence.samples,
    version.evidence.total,
    version.evidence.rejects,
  ],
  ["联网采集", 13, 360, 12],
);
await send([sample(Date.parse(window.starts + "+08:00") + 1500000, 100)]);
assert.match((await preview()).signal.issue, /回退/);
await act("oeeSave", { ...entry, revision: 1 }, 409);
await login("viewer");
await api("telemetry");
await act("ioBind", { ...binding, revision: 1 }, 403);
await login("admin");
const scale = {
  machine: "SC-31",
  protocol: "电子秤 TCP",
  point: "Line1.Weight",
};
const scaleToken = key();
await act("machineSave", {
  ...asset,
  ...scale,
  name: "包装复核秤",
  unit: "袋",
});
await act("ioBind", { ...binding, ...scale }, 409);
await act("ioBind", { ...binding, ...scale, digest: digest(scaleToken) });
await send([recent], 403, token, scale);
const temp = mkdtempSync(".local/io-test-");
const serve = async (server) => {
  await new Promise((resolve) => server.listen(0, "127.0.0.1", resolve));
  return server.address().port;
};
let malformed = false,
  drop = true,
  reads = 0;
const plc = net.createServer((socket) => {
  socket.on("error", (err) => assert.equal(err.code, "ECONNRESET"));
  let packet = Buffer.alloc(0);
  socket.on("data", (chunk) => {
    packet = Buffer.concat([packet, chunk]);
    if (packet.length < 12) return;
    assert.equal(packet.subarray(2).toString("hex"), "000000060104000a0004");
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
const balance = net.createServer((socket) => socket.end("98.75\r\n"));
const relay = http.createServer(async (req, res) => {
  let body = "";
  for await (const chunk of req) body += chunk;
  const result = await fetch(base + req.url, {
    method: "POST",
    headers: {
      "X-Mes": "1",
      "Content-Type": "application/json",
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
  res.writeHead(result.status, { "content-type": "application/json" });
  res.end(await result.text());
});
try {
  const port = await serve(plc),
    scalePort = await serve(balance),
    proxy = await serve(relay);
  const worker =
    process.env.IO_WORKER ||
    "src/Hegu.MES.Worker/bin/Debug/net10.0/Hegu.MES.Worker.dll";
  const run = async (cfg, key, code = 0) => {
    writeFileSync(cfg.tokenFile, key, { mode: 0o600 });
    writeFileSync(temp + "/config.json", JSON.stringify(cfg));
    const result = await promisify(execFile)(
      "dotnet",
      [worker, "--collect", temp + "/config.json", "--once"],
      { timeout: 20000 },
    ).catch((e) => e);
    assert.equal(result.code || 0, code, result.stderr?.slice(0, 340));
  };
  const cfg = {
    ...point,
    host: "127.0.0.1",
    port,
    server: "http://127.0.0.1:" + proxy,
    tokenFile: temp + "/key",
    spool: temp + "/queue",
    function: 4,
    address: 10,
    length: 4,
    total: 0,
    rejects: 1,
    running: 2,
    weight: 3,
    gramsPerUnit: 0.1,
  };
  const pending = () =>
    readdirSync(cfg.spool).filter((x) => x.endsWith(".pending")).length;
  await run(cfg, token, 2);
  assert.equal(pending(), 1);
  await run(cfg, token);
  assert.equal(pending(), 0);
  const replay = await read();
  assert.equal(replay.samples.filter((r) => r.total === 151).length, 1);
  assert.equal(replay.rows[0].grams, 100.1);
  malformed = true;
  await run(cfg, token, 2);
  assert.equal((await read()).rows[0].status, "数据异常");
  malformed = false;
  await run(cfg, token);
  assert.equal((await read()).rows[0].status, "在线");
  const widePlc = net.createServer((socket) =>
    socket.once("data", (packet) => {
      assert.equal(packet.subarray(2).toString("hex"), "00000006010300140006");
      const reply = Buffer.alloc(21);
      packet.copy(reply, 0, 0, 8);
      reply.writeUInt16BE(15, 4);
      reply[8] = 12;
      [1, 2, 300, 0, 0, 950].forEach((v, j) =>
        reply.writeUInt16BE(v, 9 + j * 2),
      );
      socket.end(reply);
    }),
  );
  const widePort = await serve(widePlc);
  const wide = {
    ...cfg,
    port: widePort,
    spool: temp + "/wide",
    function: 3,
    address: 20,
    length: 6,
    counterWords: 2,
    lowWordFirst: true,
    total: 0,
    rejects: 2,
    running: 4,
    weight: 5,
  };
  try {
    await run(wide, token);
    const stopped = (await read()).rows[0];
    assert.deepEqual(
      [stopped.total, stopped.rejects, stopped.status, stopped.grams],
      [131073, 300, "设备停止", 95],
    );
  } finally {
    widePlc.close();
  }
  await run(wide, token, 2);
  assert.equal((await read()).rows[0].status, "通信失败");
  await run(cfg, token);
  await run(
    {
      ...scale,
      host: "127.0.0.1",
      port: scalePort,
      server: base,
      tokenFile: temp + "/scale",
      spool: temp + "/q2",
    },
    scaleToken,
  );
  assert.equal((await api("telemetry?machine=SC-31")).rows[0].grams, 98.75);
} finally {
  plc.close();
  balance.close();
  relay.close();
  rmSync(temp, { recursive: true, force: true });
}
await act("ioBind", {
  ...binding,
  ...scale,
  enabled: false,
  revision: 1,
  digest: null,
});
await send([recent], 403, scaleToken, scale);
await act(
  "ioBind",
  { ...binding, ...scale, revision: 2, digest: digest(scaleToken) },
  409,
);
console.log(
  "Industrial telemetry, read-only Modbus TCP, scale, durable retry, OEE and key revocation passed",
  checks,
  "HTTP checks",
);
