import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
import { readFileSync } from "node:fs";
import { execFileSync } from "node:child_process";
import { setTimeout as pause } from "node:timers/promises";

const base = process.env.BASE;
assert.equal(base, "http://127.0.0.1:5388");
const log = process.argv[2];
assert(log.startsWith(process.cwd() + "/.local/workspace-load-"));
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
const term = randomUUID();
const headers = {
  "Content-Type": "application/json",
  "X-Mes": "1",
  "X-Terminal": term,
};
const login = await fetch(base + "/api/v1/login", {
  method: "POST",
  body: JSON.stringify({ login: "admin" }),
  headers,
});
headers.Cookie = login.headers.get("set-cookie").split(";")[0];
import { chromium } from "./browser.mjs";
async function read(cursor, filter = "", terminal = term) {
  const start = performance.now();
  const r = await fetch(base + "/api/v1/state?compact=1&rows=1" + filter, {
    headers: {
      ...headers,
      "X-Terminal": terminal,
      ...(cursor ? { "X-Mes-Since": cursor } : {}),
    },
  });
  const data = await r.text();
  assert.equal(r.status, 200, data.slice(0, 150));
  const json = JSON.parse(data);
  return {
    json,
    bytes: Buffer.byteLength(data),
    ms: Math.round(performance.now() - start),
  };
}
function merge(current, patch) {
  if (!patch.partial) return patch;
  const { delta, baseCursor, ...sections } = patch;
  const result = { ...current, ...sections };
  for (const [key, parts] of Object.entries(delta || {})) {
    assert.equal(current.cursor, baseCursor);
    result[key] = parts.flatMap((row) =>
      Array.isArray(row) ? current[key].slice(row[0], row[0] + row[1]) : [row],
    );
  }
  return result;
}
function stats(label, data) {
  const p = (items, n) =>
    items.sort((a, b) => a - b)[Math.ceil((items.length * n) / 100) - 1];
  console.log(
    label,
    "样本",
    data.length,
    "最大字节",
    Math.max(...data.map((x) => x.bytes)),
    "P50/P95(ms)",
    p(
      data.map((x) => x.ms),
      50,
    ),
    p(
      data.map((x) => x.ms),
      95,
    ),
  );
}
const pre = (await read()).json;
for (const key of ["totals", "usage"]) {
  const legacy = await fetch(base + "/api/v1/state", { headers }).then((r) =>
    r.json(),
  );
  const sorted = (arr) =>
    arr
      .slice()
      .sort((a, b) =>
        (a.batch + a.material).localeCompare(b.batch + b.material),
      );
  assert.deepEqual(sorted(pre[key]), sorted(legacy[key]));
}
let low = 1;
for (const size of [5000, 50000, 100000]) {
  sql(`insert into orders(code,line,product,plan,day,state)
 select 'AUDWO-'||n,1,'P001',48,'2025-01-02','已完工' from generate_series(${low},${size}) n;
 insert into batches(code,wo,version,bom,rules,config,state,qty,started,closed)
 select 'AUDB-'||n,'AUDWO-'||n,1,'{RM01}','{}','{}','已结批',48,'2025-01-02 20:00+08','2025-01-03 08:00+08' from generate_series(${low},${size}) n;
 analyze orders; analyze batches;`);
  low = size + 1;
  const full = await read();
  console.log(
    size,
    "首屏",
    full.bytes,
    "字节",
    full.ms,
    "ms",
    full.json.batches.length,
    "行",
  );
  assert(full.bytes < 180000 && full.json.batches.length <= 40);
  let current = full.json;
  if (size === 5000) {
    const r = await fetch(base + "/api/v1/actions/order", {
      method: "POST",
      headers,
      body: JSON.stringify({
        id: randomUUID(),
        device: "D01",
        terminal: term,
        line: 15,
        product: "P001",
        qty: 100,
      }),
    });
    const o = await r.json();
    assert(r.ok, JSON.stringify(o));
    const run = await fetch(base + "/api/v1/actions/start", {
      method: "POST",
      headers,
      body: JSON.stringify({
        id: randomUUID(),
        device: "D01",
        terminal: term,
        wo: o.wo,
      }),
    });
    assert(run.ok, await run.text());
    const change = await read(current.cursor);
    console.log("新增一批", change.bytes, "字节", change.ms, "ms");
    assert(change.bytes < 12000 && change.json.partial && !change.json.batches);
    assert.equal(
      change.json.delta.batches.filter((x) => !Array.isArray(x)).length,
      1,
    );
    current = merge(current, change.json);
  }
  const idle = [],
    changes = [],
    pages = [];
  const code = current.batches.find((x) => x.code.startsWith("AUDB-")).code;
  for (let n = 0; n < 20; n++) {
    let r = await read(current.cursor);
    assert.equal(r.json.cursor, current.cursor);
    assert(r.bytes < 300);
    idle.push(r);
    sql(`update batches set qty=${n + 1} where code='${code}'`);
    r = await read(current.cursor);
    assert(
      r.json.partial &&
        r.bytes < 4500 &&
        !r.json.batches &&
        r.json.delta.batches,
    );
    changes.push(r);
    current = merge(current, r.json);
    assert.equal(current.batches.find((x) => x.code === code).qty, n + 1);
    const page = await read(
      current.cursor,
      "&batchBefore=" + encodeURIComponent(current.batchPage.next),
    );
    assert(!page.json.partial);
    const keys = new Set(current.batches.map((x) => x.code));
    const history = page.json.batches.filter((x) => x.code.startsWith("AUDB-"));
    assert.equal(history.length, 25);
    assert(history.every((x) => !keys.has(x.code)));
    assert(
      current.batches
        .filter((x) => x.state === "生产中")
        .every((b) => page.json.batches.some((x) => x.code === b.code)),
    );
    pages.push(page);
  }
  stats(size + " 空闲", idle);
  stats(size + " 单批", changes);
  stats(size + " 下页", pages);
  const dashboard = await read(null, "&dashboard=1");
  assert.equal(
    dashboard.json.orderSummary.reduce((n, x) => n + x.done, 0),
    Number(sql("select sum(qty) from batches")),
  );
  const concurrent = await Promise.all(
    Array.from({ length: 8 }, () => read(current.cursor)),
  );
  assert(concurrent.every((r) => r.json.cursor === current.cursor));
  console.log(
    size,
    "首页含汇总",
    dashboard.ms,
    "ms，8 路并发空闲最慢",
    Math.max(...concurrent.map((r) => r.ms)),
    "ms",
  );
  const snapshot = (await read()).json;
  for (const k of [
    "orders",
    "batches",
    "usage",
    "totals",
    "checks",
    "batchPage",
  ])
    assert.deepEqual(current[k], snapshot[k]);
  sql(`delete from batches where code='${code}'`);
  const removed = await read(current.cursor);
  current = merge(current, removed.json);
  assert(!current.batches.some((x) => x.code === code));
  assert.deepEqual(current.batches, (await read()).json.batches);
  assert(!(await read(current.cursor, "", randomUUID())).json.partial);
  assert(!(await read(randomUUID().replaceAll("-", ""))).json.partial);
  assert((await read(null, "&batchBefore=UNKNOWN")).json.batchPage.invalid);
}
sql(
  "insert into batches(code,wo,version,bom,rules,config,state,qty,started) values ('SPLIT-OLD','AUDWO-100000',1,'{RM01}','{}','{}','已结批',7,'2024-01-01')",
);
const filter = "&batchQ=AUDWO-100000&batchState=已结批";
const hit = (await read(null, filter)).json;
assert.equal(hit.batchPage.count, 2);
const split = (await read(null, "&batchQ=AUDB-100000")).json;
assert.equal(split.batchPage.count, 1);
assert.equal(split.orders.find((o) => o.code === "AUDWO-100000").done, 55);
sql("delete from batches where code='SPLIT-OLD'");
assert(hit.batches.some((b) => b.code === "AUDB-100000"));
sql("update sync_version set epoch=gen_random_uuid()");
assert(!(await read(hit.cursor, filter)).json.partial);
console.log("快照一致、删除、换终端、失效游标、同时间分页和筛选通过");
if (process.env.BROWSER_TEST === "1") {
  const browser = await chromium.launch({
    headless: true,
    executablePath:
      process.env.CHROME ||
      "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
  });
  try {
    const context = await browser.newContext({
      viewport: { width: 1440, height: 980 },
    });
    const page = await context.newPage();
    const errors = [];
    page.on("pageerror", (e) => errors.push(e.message));
    const cdp = await context.newCDPSession(page);
    await cdp.send("Performance.enable");
    await page.goto(base + "/#qc");
    const form = page.getByRole("form", { name: "历史批次分页" });
    await form.waitFor();
    await form.getByText("下一页").click();
    await form.getByText(/第 2 页/).waitFor();
    await page.screenshot({ path: ".local/v523-history.png" });
    await page.setViewportSize({ width: 390, height: 844 });
    await cdp.send("Network.enable");
    await cdp.send("Network.emulateNetworkConditions", {
      offline: false,
      latency: 180,
      downloadThroughput: 128000,
      uploadThroughput: 64000,
    });
    await form.getByRole("textbox").fill("AUDWO-100000");
    const start = performance.now();
    await form.getByText("查历史").click();
    await page.locator('[data-batch="AUDB-100000"]').waitFor();
    assert(
      await form.evaluate(
        (f) =>
          f.scrollWidth <= f.clientWidth + 1 &&
          f.getBoundingClientRect().right <= innerWidth + 1,
      ),
    );
    const searchTime = Math.round(performance.now() - start);
    await page.screenshot({ path: ".local/v523-mobile.png" });
    const heap = async () =>
      Math.round(
        (await cdp.send("Performance.getMetrics")).metrics.find(
          (x) => x.name === "JSHeapUsedSize",
        ).value / 1048576,
      );
    console.log(
      "Chrome 390px 弱网查历史",
      searchTime,
      "ms, JS堆",
      await heap(),
      "MiB",
    );
    await context.setOffline(true);
    await page.evaluate(() => window.dispatchEvent(new Event("offline")));
    await pause(700);
    sql("update batches set state='待放行' where code='AUDB-100000'");
    await context.setOffline(false);
    await page.evaluate(() => window.dispatchEvent(new Event("online")));
    await page
      .locator('[data-batch="AUDB-100000"]')
      .getByText("待放行", { exact: true })
      .first()
      .waitFor();
    await form.getByText("重置").click();
    await form.getByText(/第 1 页 · 25 批/).waitFor();
    await pause(500);
    const saved = await page.evaluate(
      () =>
        new Promise((resolve) => {
          const request = indexedDB.open("hegu-v1");
          request.onsuccess = () => {
            const r = request.result
              .transaction("cache")
              .objectStore("cache")
              .get("state");
            r.onsuccess = () =>
              resolve({
                bytes: new Blob([JSON.stringify(r.result)]).size,
                history: r.result.batches.some((x) =>
                  x.code.startsWith("AUDB-"),
                ),
              });
          };
        }),
    );
    assert(!saved.history && saved.bytes < 120000);
    assert.deepEqual(errors, []);
    console.log("Chrome 重连刷新、重置、离线缓存通过", saved.bytes, "字节");
  } finally {
    await browser.close();
  }
}
