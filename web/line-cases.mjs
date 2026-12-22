import { chromium } from "./browser.mjs";
import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
import { readFileSync } from "node:fs";
import { execFileSync } from "node:child_process";
import { setTimeout as pause } from "node:timers/promises";

const base = process.env.BASE;
assert.equal(base, "http://127.0.0.1:5396");
const log = process.argv[2];
assert(log.startsWith(process.cwd() + "/.local/line-cases-"));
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
let checks = 0;
function client(terminal = randomUUID()) {
  const cookies = new Map();
  async function api(path, body, expected = 200, headers = {}) {
    const res = await fetch(base + "/api/v1/" + path, {
      method: body ? "POST" : "GET",
      headers: {
        Cookie: [...cookies.values()].join("; "),
        "Content-Type": "application/json",
        "X-Mes": "1",
        "X-Terminal": terminal,
        ...headers,
      },
      body: JSON.stringify(body),
    });
    const text = await res.text();
    assert.equal(res.status, expected, path + " " + text.slice(0, 250));
    for (const raw of res.headers.getSetCookie())
      cookies.set(raw.split("=")[0], raw.split(";")[0]);
    checks++;
    return text ? JSON.parse(text) : {};
  }
  const act = (action, p, status) =>
    api(
      "actions/" + action,
      { id: randomUUID(), device: "D01", terminal, ...p },
      status,
    );
  return {
    api,
    cookies,
    terminal,
    act,
    state: () => api("state"),
    login: (login, password, status) =>
      api("login", { login, password }, status),
  };
}
import { photo } from "../tests/inspection-photo.mjs";
const admin = client(),
  viewer = client();
await admin.login("admin");
await viewer.login("viewer");
const batch = "B-1",
  item = { batch, lot: "L-RM01", qty: 1 };
await admin.act("inspect", { batch, kind: "清场", passed: true, photo });
const grant = (await admin.act("reserve", item)).id;

const qc = client(),
  leader = client(),
  worker = client(),
  other = client();
for (const [c, l] of [
  [qc, "qc"],
  [leader, "leader"],
  [worker, "worker"],
  [other, "operator"],
])
  await c.login(l);
const note = "现场复核，物料已封存",
  lot = item.lot;

const path = "line-cases";
const staged = {
  line: 1,
  action: "stop",
  cause: "设备",
  note: "一号线异常，已现场暂停",
  minutes: 15,
};
const open = (c, params = {}, status = 200) =>
  c.api(path, { ...staged, id: randomUUID(), ...params }, status);
await viewer.api(path, undefined, 403);
await open(leader, {}, 403);
await open(worker, {}, 403);
await open(qc, {}, 403);
await open(admin, { minutes: 0 }, 422);
await admin.act("supervisor", { value: true, note });
const id = randomUUID();
const [first, retry] = await Promise.all([
  open(admin, { id }),
  open(admin, { id }),
]);
assert.deepEqual(first, retry);
const { ticket } = first;
await open(admin, { id, cause: "物料" }, 409);
await open(leader, {}, 409);
const read = async () => admin.api(path + "?ticket=" + ticket + "&line=1");
const act = (c, action, revision, status = 200, extra = {}) =>
  c.api(
    path,
    { id: randomUUID(), line: 1, action, note, ticket, revision, ...extra },
    status,
  );
const snapshot = await read();
assert.equal(snapshot.items[0].batch, batch);
assert(snapshot.risks.some((r) => r.ref === grant && r.kind === "离线核账"));
assert.equal(snapshot.events.length, 1);
assert((await admin.state()).grants.some((g) => g.id === grant && g.blocked));
for (const k of [
  "feed",
  "sync",
  "issue",
  "report",
  "reserve",
  "confirm",
  "pack",
  "label",
  "split",
  "close",
  "handover",
  "correct",
  "print",
]) {
  const response = await admin.act(
    k,
    {
      ...item,
      grant,
      device: "D01",
      target: "D01",
      dest: "D02",
      mode: "同版分批",
      report: "CASE",
      revision: 1,
      note,
      occurred: new Date().toISOString(),
    },
    409,
  );
  assert.match(response.error, /停线/);
}
const m = (await worker.api("messages?category=linecase")).items[0];
assert.equal(m.code, String(ticket));
await worker.api("messages/read", { tokens: [m.token], seen: true });
assert.equal((await read()).items[0].resumed, null);
await admin.act("inspect", { batch: "B-2", kind: "清场", passed: true, photo });
await admin.act("feed", { ...item, batch: "B-2" });
await act(admin, "request", 1, 409);
await act(leader, "progress", 1, 403);
await admin.act("reconcile", { batch, grant, qty: 0, note });
await act(leader, "takeover", 1);
await act(admin, "progress", 2, 403);
await act(leader, "progress", 1, 409);
await act(leader, "progress", 2);
await act(leader, "request", 3);
await act(leader, "approve", 4, 403);
const failure = await admin.act("deviceFault", {
  line: 1,
  target: "D02",
  note,
});
assert((await read()).risks.some((r) => r.kind === "工位故障"));
await act(admin, "approve", 4, 409);
await act(admin, "reject", 4);
await act(leader, "request", 5, 409);
await admin.act("deviceRestore", {
  line: 1,
  target: "D02",
  note,
  fault: failure.id,
});
const patrol = {
  batch,
  kind: "巡检",
  metal: true,
  seal: true,
  weightOk: true,
  grams: 80.3,
};
const issue = (
  await qc.act("inspect", { ...patrol, passed: true, seal: false, note })
).id;
assert((await read()).risks.some((r) => r.kind === "食安质检"));
await act(leader, "request", 5, 409);
await leader.act("remedy", { batch, issue, note });
await act(leader, "request", 5, 409);
await qc.act("recheck", { ...patrol, issue });
const freeze = (await qc.act("freeze", { lot, value: true, note })).ticket;
assert((await read()).risks.some((r) => r.kind === "物料冻结"));
await act(leader, "request", 5, 409);
let revision = 1;
for (const t of (await admin.api("freezes?ticket=" + freeze)).rows[0].tasks)
  await admin.api("freezes", {
    action: "sign",
    task: t.id,
    id: randomUUID(),
    ticket: freeze,
    revision: revision++,
    note,
  });
await admin.api("freezes", {
  action: "request",
  id: randomUUID(),
  ticket: freeze,
  revision: revision++,
  note,
});
await qc.act("freeze", { lot, value: false, ticket: freeze, revision, note });
assert.equal((await read()).risks.length, 0);
await admin.act("feed", item, 409);
sql("update line_cases set due=now()-interval '1 minute' where id=" + ticket);
const scan = () => admin.api("operations/alerts/scan", {});
await Promise.all([scan(), scan()]);
assert.equal(
  sql(
    "select count(*) from ops_alerts where code='linecase-" +
      ticket +
      "' and active",
  ),
  "1",
);
await act(leader, "request", 5);
await act(leader, "withdraw", 6);
await act(leader, "request", 7);
const approveId = randomUUID();
await act(admin, "approve", 8, 200, { id: approveId });
await act(admin, "approve", 8, 200, { id: approveId });
await act(admin, "approve", 8, 409);
await scan();
assert.equal(
  sql("select active from ops_alerts where code='linecase-" + ticket + "'"),
  "f",
);
assert.equal((await read()).events.length, 9);
assert.equal(
  (await admin.api(path + "?history=true")).items[0].reviewer,
  "admin",
);
assert.equal((await worker.api("messages?category=linecase")).items.length, 0);
assert.throws(() => sql("delete from line_case_events where ticket=" + ticket));
await admin.act("feed", item);
await admin.act(
  "sync",
  { ...item, grant, occurred: new Date().toISOString() },
  409,
);
const idle = (await open(leader, { line: 9 })).ticket;
const wo = (await admin.state()).orders.find((o) => o.line === 9).code;
await admin.act("start", { wo }, 409);
await act(leader, "request", 1, 200, { ticket: idle, line: 9 });
await act(admin, "approve", 2, 200, { ticket: idle, line: 9 });
await admin.act("start", { wo });
const save = async (kind, body) =>
  (await admin.api("security", { kind, note, ...body })).id;
const unit = await save("unit", {
  name: "三线",
  lines: [3],
  zones: ["原料库"],
});
const position = await save("post", { name: "停线主管", supervisor: true });
const role = await save("role", {
  name: "仅限停线整改",
  template: "leader",
  menus: ["feed"],
  actions: ["lineStop"],
  enabled: true,
});
const password = "Change!" + randomUUID(),
  login = "line.supervisor";
await save("member", {
  login,
  password,
  unit,
  post: position,
  fullName: "授权三线主管",
  enabled: true,
  emergency: true,
  assignments: [{ role }],
});
const scoped = client();
await scoped.login(login, password);
assert.deepEqual(
  (await scoped.api(path)).lines.map((l) => l.id),
  [3],
);
await scoped.api(path + "?line=1", undefined, 403);
await open(scoped, { line: 1 }, 403);
const restricted = (await open(scoped, { line: 3 })).ticket;
await act(scoped, "request", 1, 200, { line: 3, ticket: restricted });
await act(scoped, "approve", 2, 403, { line: 3, ticket: restricted });
await act(admin, "approve", 2, 200, { line: 3, ticket: restricted });
// Two different stop requests race a feed. Only a feed serialized before the
// stop can succeed. The next scan must fail until independent approval.
const race = await Promise.allSettled([
  open(admin),
  open(leader),
  admin.act("feed", item),
]);
assert.equal(
  race.slice(0, 2).filter((r) => r.status === "fulfilled").length,
  1,
);
for (const result of race)
  if (result.status === "rejected") {
    assert.equal(result.reason.actual, 409, String(result.reason));
    assert.match(result.reason.message, /已停线/);
  }
await admin.act("feed", item, 409);
const [owner, reviewer] =
  race[0].status === "fulfilled" ? [admin, leader] : [leader, admin];
const current = race.slice(0, 2).find((r) => r.status === "fulfilled").value;
await act(owner, "request", 1, 200, current);
await act(reviewer, "approve", 2, 200, { ticket: current.ticket });
console.log(
  "现场停线、设备故障、质检与冻结、核账、复核驳回、并发重试、跨线授权、消息告警通过",
  checks,
);
if (process.env.BROWSER_TEST === "1") {
  const browser = await chromium.launch({
    headless: true,
    executablePath:
      process.env.CHROME ||
      "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
    args: ["--disable-gpu"],
  });
  const errors = [];
  async function enter(login, width, height) {
    const page = await browser.newPage({ viewport: { width, height } });
    page.on("pageerror", (e) => errors.push(e.message));
    page.setDefaultTimeout(12000);
    assert.equal(
      (
        await page.request.post(base + "/api/v1/login", {
          headers: { "X-Mes": "1" },
          data: { login },
        })
      ).status(),
      200,
    );
    await page.goto(base + "/#feed");
    await page.getByRole("button", { name: "停线与复产", exact: true }).click();
    return page;
  }
  const click = (d, name) =>
    d.getByRole("button", { name, exact: true }).click();
  const submit = async (d, action, title) => {
    await d.getByLabel("现场记录").fill(title);
    await click(d.locator("form.lc-edit"), action);
  };
  try {
    const page = await enter("admin", 1366, 900);
    const desk = page.locator("dialog.lc");
    await click(desk, "现场停线");
    await desk.locator(".lc-edit select").first().selectOption("1");
    await submit(
      desk,
      "确认现场停线",
      "封口设备温度异常，现场已停投并隔离产品",
    );
    await click(desk, "记录整改");
    await submit(desk, "记录整改", "完成温控校准及试机，已复查首件与留样");
    await desk
      .getByText("完成温控校准及试机，已复查首件与留样", { exact: true })
      .waitFor();
    await click(desk, "申请复产");
    await submit(desk, "申请复产", "现场风险逐项排除，申请恢复一号线生产");
    await desk.getByText("待复产审批", { exact: true }).waitFor();
    assert.equal(await desk.getByText("批准复产", { exact: true }).count(), 0);
    await page.screenshot({ path: ".local/v54-request.png" });
    const mobile = await enter("leader", 390, 844);
    const otherDesk = mobile.locator("dialog.lc");
    await click(otherDesk, "查看与处置");
    await otherDesk.getByText("批准复产", { exact: true }).waitFor();
    assert(await otherDesk.evaluate((el) => el.scrollWidth <= el.clientWidth));
    await mobile.screenshot({ path: ".local/v54-mobile.png" });
    await click(otherDesk, "批准复产");
    await submit(otherDesk, "批准复产", "独立核实设备温度及样品记录，允许复产");
    await otherDesk.getByText("已复产", { exact: true }).waitFor();
    await click(desk, "刷新停线状态");
    await desk.getByText("已复产", { exact: true }).waitFor();
    await page.screenshot({ path: ".local/v54-complete.png" });
    await click(desk, "复产历史");
    await desk.getByText("封口设备温度异常", { exact: false }).waitFor();
    const terminal = await page.evaluate(() =>
      localStorage.getItem("terminal"),
    );
    const local = client(terminal);
    await local.login("admin");
    const ids = [];
    for (const lot of ["L-RM01", "L-RM02"])
      ids.push((await local.act("reserve", { ...item, lot })).id);
    await page.reload();
    await page.locator("select.wide").selectOption(batch);
    await page.getByText("本机离线授权").first().waitFor();
    await page.waitForFunction(() => !!navigator.serviceWorker.controller);
    await page.context().setOffline(true);
    page.once("dialog", (dialog) => dialog.accept());
    await click(page, "本机停用本线授权");
    await page.waitForFunction(async (ids) => {
      const read = (req) =>
        new Promise((resolve, reject) => {
          req.onsuccess = () => resolve(req.result);
          req.onerror = () => reject(req.error);
        });
      const db = await read(indexedDB.open("hegu-v1"));
      try {
        const tx = db.transaction(["queue", "cache"]);
        const [queued, ...balances] = await Promise.all([
          read(tx.objectStore("queue").getAll()),
          ...ids.map((id) =>
            read(tx.objectStore("cache").get("grant-balance:" + id)),
          ),
        ]);
        return (
          balances.every((q) => q === 0) &&
          ids.every((id) =>
            queued.some((e) => e.grant === id && e.action === "hold"),
          )
        );
      } finally {
        db.close();
      }
    }, ids);
    await page.context().setOffline(false);
    for (let i = 0; i < 60; i++) {
      if (sql("select count(*) from grants where blocked and active") === "2")
        break;
      await pause(250);
    }
    assert.equal(
      sql("select count(*) from grants where blocked and active"),
      "2",
    );
    for (const grant of ids)
      await admin.act("reconcile", { batch, grant, qty: 0, note });
    console.log(
      "Offline two-grant hold, durable queue, reconnect and reconciliation verified",
    );
    assert.deepEqual(errors, []);
    console.log(
      "Desktop and mobile stop, progress, independent restart and archive verified",
    );
  } finally {
    await browser.close();
  }
}
