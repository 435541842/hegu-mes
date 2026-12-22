import { chromium } from "./browser.mjs";
import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
import { readFileSync } from "node:fs";
import { execFileSync } from "node:child_process";
import { setTimeout as pause } from "node:timers/promises";

const base = process.env.BASE;
assert.equal(base, "http://127.0.0.1:5386");
const log = process.argv[2];
assert(log.startsWith(process.cwd() + "/.local/consistency-"));
const schema = readFileSync(log, "utf8").match(
  /^MES_TEST_SCHEMA=(test_[0-9a-f]{32})$/m,
)?.[1];
assert.match(schema, /^test_[0-9a-f]{32}$/);
const sql = (statement) =>
  execFileSync(
    "psql",
    [
      "-XAtqw",
      "-h",
      "127.0.0.1",
      "-p",
      process.env.HEGU_TEST_PORT || '55437',
      "-U",
      "hegu",
      "-d",
      "postgres",
      "-v",
      "ON_ERROR_STOP=1",
      "-c",
      "set search_path=" + schema + "; " + statement,
    ],
    { stdio: ["ignore", "pipe", "pipe"] },
  )
    .toString()
    .trim();
let cookie = "",
  checks = 0;
const terminal = randomUUID();
async function api(path, body, status = 200) {
  const res = await fetch(base + "/api/v1/" + path, {
    method: body ? "POST" : "GET",
    headers: {
      Cookie: cookie,
      "X-Mes": "1",
      "X-Terminal": terminal,
      "Content-Type": "application/json",
    },
    body: JSON.stringify(body),
  });
  const data = await res.text();
  assert(
    [status].flat().includes(res.status),
    path + " " + res.status + " " + data.slice(0, 240),
  );
  if (res.headers.has("set-cookie"))
    cookie = res.headers.get("set-cookie").split(";")[0];
  checks++;
  return data ? JSON.parse(data) : {};
}
const login = (login) => api("login", { login });
const act = (k, p, status) =>
  api(
    "actions/" + k,
    { id: randomUUID(), device: "D01", terminal, ...p },
    status,
  );
await login("admin");
const note = "实物复核";
const browser = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
});
const page = await browser.newPage();
const photo = await page.evaluate(
  () => document.createElement("canvas").toDataURL("image/jpeg").split(",")[1],
);
await browser.close();
const state = () => api("state");
await act("product", {
  code: "TS",
  name: "测试配方",
  bom: "RM01",
  rates: "0.1",
  mode: "数量",
  limit: 10,
  strict: true,
});
const line = 15;
await act("configure", {
  line,
  minutes: 30,
  report: "工位独立",
  allocation: "指定设备",
  interval: 30,
  printing: "按需打印",
  printer: "包装区 01",
  backup: "包装区 02",
  failure: "暂停装箱",
  stations: "投料=D01,D02",
});
const { wo } = await act("order", { line, product: "TS", qty: 15 });
const { batch } = await act("start", { wo });
for (const kind of ["清场", "首袋喷码"])
  await act("inspect", { batch, kind, passed: true, photo });
const lot = "FIX08",
  item = { batch, lot, qty: 1 },
  target = "D01";
await act("receive", {
  material: "RM01",
  lot,
  qty: 9,
  made: (await state()).today,
  supplier: "纠错验证",
});
await act("issue", { ...item, qty: 2, target });
await act("feed", item);
const other = await act("feed", item);
for (let n = 0; n < 2; n++)
  await act("remainder", { ...item, target, qty: 0.5, note });
await act("undoFeed", { batch, original: other.id, note });
await act("return", { ...item, target });
const first = await act("report", { batch, qty: 10 });
const t = await api("trace/" + batch);
assert.equal(t.usage[0].net, 0);
await Promise.all(
  ["close", "split"].map(async (key) =>
    assert.match(
      (await act(key, { batch, mode: "同版分批" }, 422)).error,
      /净耗/,
    ),
  ),
);
// Simulate the previously permitted transitions only inside the isolated test schema.
assert.match(batch, /^[A-Za-z0-9-]+$/);
function legacy(status) {
  sql("update batches set state='" + status + "' where code='" + batch + "'");
}
for (const [status, key] of [
  ["已结批", "stock"],
  ["待放行", "release"],
  ["已放行", "ship"],
]) {
  legacy(status);
  assert.match(
    (await act(key, { batch, qty: 1, customer: "测试" }, 422)).error,
    /净耗/,
  );
}
const audit = () =>
  sql(
    readFileSync("ops/check-consumption.sql", "utf8")
      .replace(/^\\set.*$/m, "")
      .replace(':"plant"', schema),
  );
assert(audit().includes(batch + "|"));
legacy("生产中");
console.log("R01 零净耗并发结批、分批及历史单据拦截通过");
const adjust = (original, qty) =>
  act("adjustReport", { batch, original, revision: 1, qty, note });
await adjust(first.id, 9);
await act("issue", { ...item, qty: 2, target });
const grant = (await act("reserve", { ...item, qty: 2 })).id;
const second = { batch, lot: "FIX09", qty: 1, device: "D02" };
await act("receive", {
  material: "RM01",
  lot: second.lot,
  qty: 3,
  made: (await state()).today,
  supplier: "多设备验证",
});
await act("issue", { ...second, target: "D02" });
const alternate = (await act("reserve", second)).id;
await pause(50);
const pre = {
  ...item,
  grant,
  id: randomUUID(),
  occurred: new Date().toISOString(),
};
await pause(50);
const report = await act("report", { batch, qty: 1 });
const getGrant = async () => (await state()).grants.find((g) => g.id === grant);
assert.equal((await getGrant()).cutoff, true);
await act("feed", item, 422);
const [receipt, denial] = await Promise.all([
  act("sync", pre),
  act(
    "sync",
    { ...second, grant: alternate, occurred: new Date().toISOString() },
    422,
  ),
]);
assert.match(denial.error, /核账/);
assert.equal((await state()).grants.find((g) => g.id === alternate).qty, 1);
await act("reconcile", { batch, grant: alternate, qty: 0, note });
await act("return", { ...second, target: "D02" });
assert.equal(receipt.grant, grant);
assert.equal(receipt.remaining, 1);
assert.deepEqual(await act("sync", pre), receipt);
const post = { ...pre, id: randomUUID(), occurred: new Date().toISOString() };
await adjust(report.id, 0);
for (let i = 0; i < 2; i++)
  assert.match((await act("sync", post, 422)).error, /核账/);
assert.equal((await getGrant()).blocked, true);
assert.equal((await getGrant()).qty, 1);
assert.equal(
  sql(
    "select count(*) from events where id='" +
      post.id +
      "' and action='hold' and qty=0",
  ),
  "1",
);
await act("settle", { batch, grant }, 422);
await act("reconcile", { batch, grant, qty: 0, note });
const fresh = (await act("reserve", item)).id;
await pause(30);
assert.equal(
  (
    await act("sync", {
      ...item,
      grant: fresh,
      occurred: new Date().toISOString(),
    })
  ).remaining,
  0,
);
await act("settle", { batch, grant: fresh });
await act("report", { batch, qty: 1 });
console.log("R03 满批前迟到、幂等、下调报工后的旧授权、人工核账和新授权通过");
await act("close", { batch });
await act("stock", { batch });
const job = await act("print", { batch, qty: 10 });
await act("printed", { batch, qty: 10, job: job.id });
await act("label", { batch, qty: 10 });
await act("inspect", { batch, kind: "终检", passed: true });
await act("inspect", {
  batch,
  kind: "巡检",
  metal: true,
  seal: true,
  weightOk: true,
  grams: 81,
});
await login("qc");
await act("release", { batch, qty: 1 });
await login("warehouse");
await act("ship", { batch, qty: 1, customer: "试验客户" });
assert(!audit().includes(batch + "|"));
console.log("R01 正净耗质检放行及出货通过，HTTP 检查", checks);
