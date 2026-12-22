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
const read = (urgent = "") =>
  api("aps?days=7&urgent=" + encodeURIComponent(urgent));
const { today } = await read();
const day = (n) =>
  new Date(Date.parse(today) + 86400000 * n).toISOString().slice(0, 10);
const note = "排程验收",
  machine = "M28";
await api("aps?days=0", undefined, 422);
await api("aps?days=15", undefined, 422);
await api("aps?revision=2", undefined, 409);
await login("warehouse");
await api("aps", undefined, 403);
await login("admin");
await act("material", {
  code: "F28",
  name: "燕麦片",
  kind: "主料",
  unit: "袋",
  days: 30,
  kg: 1,
});
await act("receive", {
  lot: "F28-1",
  material: "F28",
  qty: 100,
  made: today,
  supplier: "测试",
  zone: "原料库",
});
for (const code of ["A28", "B28"])
  await act("product", {
    code,
    name: code === "A28" ? "原味脆片" : "蜂蜜脆片",
    bom: "F28",
    rates: "1",
    mode: "手动",
  });
const asset = {
  machine,
  name: "自动包装机",
  model: "PK-800",
  line: 11,
  owner: "包装班组",
  unit: "箱",
  ideal: 120,
  inspectDays: 1,
  maintainDays: 30,
  instructions: "检查传动与温控",
  protocol: "OPC UA",
  point: "Line1.Packer",
  enabled: true,
  revision: 0,
  note,
};

await act("machineSave", asset);
const line = {
  line: 11,
  revision: 0,
  enabled: true,
  products: ["A28", "B28"],
  machine,
  start: 480,
  end: 1020,
  speed: 60,
  people: 5,
  required: 3,
  setup: 15,
  clean: 30,
  calendar: [{ day: today, people: 0 }],
  note,
};
await act("apsLine", { ...line, products: [] }, 422);
await act("apsLine", { ...line, start: 1030 }, 422);
await act("apsLine", { ...line, machine: "missing" }, 422);
await act("apsLine", { ...line, line: 12 }, 422);
await act("apsLine", { ...line, products: ["unknown"] }, 422);
await act("apsLine", line);
await act("apsLine", line, 409);
const lane2 = { ...line, line: 12, machine: "", speed: 20 };
await act("apsLine", lane2);
const { sale } = await act("sale", {
  product: "A28",
  due: today,
  qty: 50,
  customer: "演练客户",
});
const job = (product, qty, more = {}) =>
  act("planOrder", { line: 11, day: today, product, qty, ...more });
const a = (await job("A28", 50, { sale })).wo;
const b = (await job("B28", 40)).wo;
const c = (await job("A28", 25)).wo;
const first = await read(c);
assert.equal(first.plans.length, 3);
const best = first.plans[0];
assert.equal(best.slots.length, 2);
assert.equal(best.slots[0].job.code, c);
assert.equal(best.slots[0].day, day(1));
assert.equal(best.slots[0].end, 480 + 45 + 50);
assert.equal(best.late, 2);
assert.match(best.waiting[0].reason, /缺料/);
assert.equal((await api("state")).orders.find((o) => o.code === a).day, today);
const publish = (s, more = {}) => ({
  strategy: "交期优先",
  days: 7,
  urgent: c,
  token: s.token,
  note,
  acceptWaiting: true,
  ...more,
});
await act("apsPublish", publish(first, { acceptWaiting: false }), 422);
await act("apsPublish", publish(first, { urgent: b }), 409);
await act("freeze", { lot: "F28-1", value: true, note });
assert.equal((await read()).plans[0].slots.length, 0);
await act("apsPublish", publish(first), 409);
await act("freeze", { lot: "F28-1", value: false, note });
const stop = await act("stopLog", { machine, reason: "保养", note });
assert.ok((await read()).plans[0].slots.every((s) => s.line === 12));
await act("stopEnd", { machine, stop: stop.stop, note });
await act("capacity", { line: 11, day: day(1), boxes: 0 });
const cap = await read(c);
assert.ok(cap.plans[0].slots.every((s) => s.line === 12));
await act("apsPublish", publish(first), 409);
const key = randomUUID(),
  payload = publish(cap, { id: key });
const res = await act("apsPublish", payload);
assert.equal(res.count, 2);
assert.equal((await act("apsPublish", payload)).revision, 1);
assert.equal((await api("state")).orders.find((o) => o.code === c).line, 12);
await act("apsPublish", publish(cap), 409);
const hist = await api("aps?revision=1");
assert.equal(hist.plan.slots[0].job.code, c);
assert.deepEqual(hist.changed, []);
await act("movePlan", {
  wo: c,
  line: 11,
  day: today,
  previousDay: day(1),
  previousLine: 12,
});
assert.ok((await api("aps?revision=1")).changed.includes(c));
const next = await read(c);
assert.deepEqual(
  (
    await Promise.all(
      [1, 2].map(() => act("apsPublish", publish(next), "race")),
    )
  ).sort(),
  [200, 409],
);
assert.equal((await read()).revision, 2);
await act("capacity", { line: 11, day: day(1), boxes: 160 });
await act("receive", {
  lot: "F28-2",
  material: "F28",
  qty: 90,
  made: today,
  supplier: "测试",
  zone: "原料库",
});
await job("B28", 35, { day: day(2) });
await job("A28", 40, { day: day(2) });
await job("B28", 60, { day: day(3) });
const demo = await read();
assert.equal(demo.plans[0].waiting.length, 1);
assert.equal(new Set(demo.plans[0].slots.map((s) => s.line)).size, 2);

await login("viewer");
await read();
await act("apsLine", line, 403);
await act("apsPublish", publish(next), 403);
console.log("APS passed", checks, "HTTP checks plus concurrent publish");
