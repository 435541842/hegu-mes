// Inject only in the local test schema created by scripts/test.sh.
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

const all = await api("overview?span=14&line=1");
const day = (n) =>
  new Date(Date.parse(all.today) - n * 86400000).toISOString().slice(0, 10);
const pick = (n) => all.rows.find((r) => r.day === day(n));
assert.equal(all.rows.length, 28);
assert.equal(pick(3).boxes, 1320);
assert.equal(pick(3).pending, 210);
assert.equal(pick(3).checks, 2);
assert.equal(pick(3).failures, 1);
assert.equal(pick(3).loss, 1.52);
assert.equal(pick(3).shipped, 800);
const selling = all.sales.find((r) => r.day === day(3));
assert.equal(selling.revenue, 19200);
assert.equal(selling.profit, 7200);
assert.equal(selling.unlinked, 0);
assert.equal(pick(3).downtime, 45);
assert.equal(pick(4).downtime, 30);
assert.equal(pick(2).loss, null);
assert.equal(all.rules.length, 6);
for (const q of [
  "span=0",
  "span=32",
  "until=" + day(-1),
  "line=999999",
  "page=-1",
])
  await api("overview?" + q, undefined, 422);
const baseRule = {
  line: 1,
  metric: "pending",
  threshold: 210,
  enabled: true,
  revision: 0,
  note: "待核报工",
};
for (const invalid of [
  { metric: "profit" },
  { threshold: 0 },
  { threshold: 2.2 },
  { note: "" },
  { line: 0 },
])
  await act("overviewRule", { ...baseRule, ...invalid }, 422);
const cfg = { ...baseRule, id: randomUUID() };
const saved = await act("overviewRule", cfg);
assert.deepEqual(await act("overviewRule", cfg), saved);
await act("overviewRule", baseRule, 409);
const find = async (metric) =>
  (await api("overview?line=1")).alerts.find(
    (r) => r.day === day(3) && r.metric === metric,
  );
const item = await find("pending");
assert.equal(item.status, "待认领");
const req = {
  metric: "pending",
  day: item.day,
  line: 1,
  observed: 210,
  revision: 0,
  ruleVersion: 1,
  decision: "认领",
  note: "现场复核",
};
await act("overviewAct", { ...req, observed: 211 }, 409);
await act("overviewAct", { ...req, decision: "处理" }, 409);
await act("overviewAct", { ...req, ruleVersion: 0 }, 409);
await act("overviewAct", { ...req, day: day(2) }, 409);
const race = await Promise.all([
  act("overviewAct", req, "race"),
  act("overviewAct", req, "race"),
]);
assert.deepEqual(race.sort(), [200, 409]);
assert.equal((await find("pending")).status, "处理中");
await login("leader");
assert.equal((await api("overview")).sales, null);
await act("overviewAct", { ...req, revision: 1, decision: "处理" }, 403);
await login("admin");
await act("overviewAct", { ...req, revision: 1, decision: "退回" });
assert.equal((await find("pending")).status, "待认领");
await act("overviewAct", { ...req, revision: 2 });
await act("overviewAct", { ...req, revision: 3, decision: "处理" });
assert.equal((await find("pending")).status, "已处理");
await act("overviewRule", { ...baseRule, enabled: false, revision: 1 });
assert.equal(await find("pending"), undefined);
await act("overviewRule", { ...baseRule, revision: 2 });
assert.equal((await find("pending")).status, "待认领");
await act("overviewRule", { ...baseRule, metric: "downtime", threshold: 40 });
await act("overviewRule", { ...baseRule, metric: "loss", threshold: 1.5 });
assert.equal((await find("loss")).observed, 1.52);
assert.equal((await find("downtime")).observed, 45);
assert.equal(
  (await api("overview?line=2")).alerts.some((x) => x.line !== 2),
  false,
);
await login("viewer");
await api("overview");
await act("overviewRule", baseRule, 403);
await act("overviewAct", req, 403);
await login("operator");
await api("overview", undefined, 403);
console.log(
  "Overview thresholds, periods, clipping, privacy and alert lifecycle passed",
  checks,
  "HTTP checks plus concurrent claim",
);
