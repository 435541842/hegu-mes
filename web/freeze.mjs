import { chromium } from "./browser.mjs";
import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
import { readFileSync } from "node:fs";
import { execFileSync } from "node:child_process";
import { setTimeout as pause } from "node:timers/promises";

const base = process.env.BASE;
assert.equal(base, "http://127.0.0.1:5392");
const log = process.argv[2];
assert(log.startsWith(process.cwd() + "/.local/freeze-"));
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
const level = (minutes) => ({ minutes, day: ["@admin"], night: ["@admin"] });
await admin.api("operations/notifications", {
  id: randomUUID(),
  severity: "严重",
  revision: 0,
  spec: {
    enabled: true,
    template: "{单号} {标题} {动作} {阶段}",
    levels: [level(0), level(10)],
  },
});
const issue = {
  id: randomUUID(),
  lot,
  value: true,
  signMinutes: 3,
  note: "来料异常，立即停止投料并就地封存",
};
await qc.act("freeze", { ...issue, signMinutes: 31 }, 422);
const { ticket } = await qc.act("freeze", issue);
assert.equal((await qc.act("freeze", issue)).ticket, ticket);
await qc.act("freeze", { ...issue, id: randomUUID() }, 409);
await viewer.api("freezes", undefined, 403);
const read = async () => (await admin.api("freezes?ticket=" + ticket)).rows[0];
let s = await read();
assert.equal(s.pending, 4);
assert.equal(s.unsettled, 1);
assert.equal(s.revision, 1);
const a = s.tasks.find((x) => x.batch === batch);
assert.equal(a.station, "投料岗");
assert.deepEqual(a.reserved_ids, [grant]);
assert.equal(a.owner_login, "admin");
const post = (who, action, extra = {}, status = 200) =>
  who.api(
    "freezes",
    { id: randomUUID(), ticket, revision: s.revision, note, action, ...extra },
    status,
  );
const sign = { task: a.id, device: "D01" };
await post(worker, "sign", sign, 403);
await post(admin, "request", {}, 409);
await post(leader, "transfer", { ...sign, target: "worker" }, 403);
await post(admin, "transfer", { ...sign, target: "viewer" }, 403);
await admin.act("freeze", { lot, value: false, note }, 409);
await admin.act("feed", item, 422);
await admin.act(
  "sync",
  { ...item, grant, occurred: new Date().toISOString() },
  422,
);
await admin.act("settle", { batch, grant }, 422);
await admin.act("handover", { ...item, target: "D01", dest: "D02", note }, 422);
const inbox = async () => (await worker.api("messages?category=freeze")).items;
const [message] = await inbox();
await worker.api("messages/read", { tokens: [message.token], seen: true });
assert.equal((await read()).pending, 4);
assert.equal((await inbox())[0].token, message.token);
// Scoped accounts see their own devices and require the actual paired browser.
const save = async (kind, body) =>
  (await admin.api("security", { kind, note, ...body })).id;
const unit = await save("unit", {
  name: "二线投料",
  lines: [2],
  zones: ["原料库"],
});
const position = await save("post", { name: "投料操作", supervisor: false });
const role = await save("role", {
  name: "二线投料员",
  template: "worker",
  menus: ["feed"],
  actions: ["feed"],
  enabled: true,
});
const login = "freeze.temp",
  password = "Change!" + randomUUID();
await save("member", {
  unit,
  post: position,
  login,
  password,
  fullName: "二线投料员",
  enabled: true,
  emergency: false,
  assignments: [{ role }],
});
const station = client(),
  unbound = client(station.terminal);
const { code } = await admin.api("terminal", {
  mode: "enroll",
  line: 2,
  target: "D01",
  note,
});
await station.login("admin");
await station.api("terminal", { mode: "activate", code });
await station.api("logout", {});
await station.login(login, password);
await unbound.login(login, password);
const scoped = (await station.api("freezes")).rows[0];
assert.deepEqual(
  scoped.tasks.map((t) => t.line),
  [2],
);
const localSign = { task: scoped.tasks[0].id, device: "D01" };
await post(station, "sign", sign, 403);
await post(unbound, "sign", localSign, 403);
await post(station, "transfer", { ...localSign, target: "worker" }, 403);
const initialDue = s.due;
await post(admin, "transfer", { ...sign, target: "worker" });
s = await read();
assert.equal(s.due, initialDue);
assert.notEqual((await inbox())[0].token, message.token);
await post(worker, "sign", { ...sign, device: "D02" }, 403);
await post(other, "sign", sign, 403);
sql(
  "update stop_orders set issued=now()-interval '4 minutes', due=now()-interval '1 minute' where id=" +
    ticket,
);
const scan = () => admin.api("operations/alerts/scan", {});
await Promise.all([scan(), scan()]);
s = await read();
assert.equal(s.events.filter((x) => x.action === "签收超时").length, 1);
assert.equal(s.escalated, true);
assert.equal(
  sql(
    "select count(*) from ops_alerts where code='stop-" +
      ticket +
      "' and active",
  ),
  "1",
);
assert.equal(
  sql(
    "select count(*) from notify_queue n join ops_alerts a on a.id=n.alert where a.code='stop-" +
      ticket +
      "'",
  ),
  "2",
);
const alertId = Number(
  sql("select id from ops_alerts where code='stop-" + ticket + "'"),
);
const escalation =
  "select id::text||due from notify_queue where alert=" +
  alertId +
  " and stage=1 and state='待发送'";
const deadline = sql(escalation);
assert.ok(deadline);
await admin.api("operations/alerts", {
  id: randomUUID(),
  alert: alertId,
  revision: 1,
  action: "认领",
  note,
});
assert.equal(sql(escalation), deadline);
assert.equal((await read()).pending, 4);
if (process.env.BROWSER_TEST === "1") {
  const browser = await chromium.launch({
    headless: true,
    args: ["--disable-gpu"],
    executablePath:
      process.env.CHROME ||
      "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
  });
  try {
    const page = await browser.newPage({
      viewport: { width: 1366, height: 900 },
    });
    page.setDefaultTimeout(10000);
    await page.goto(base);
    await page.getByRole("button", { name: "签收与追溯" }).click();
    const dlg = page.getByRole("dialog", { name: "现场冻结单" });
    await dlg.getByText("查看处置记录").click();
    await dlg.getByText("签收超时", { exact: true }).waitFor();
    assert(
      await dlg
        .locator("h2")
        .evaluate((el) => el.clientWidth > 110 && el.clientHeight < 50),
    );
    await page.screenshot({ path: ".local/v53-receipts.png" });
    await page.setViewportSize({ width: 390, height: 844 });
    await dlg.getByText("现场见证签收", { exact: true }).first().click();
    await dlg.getByLabel("冻结处置说明").fill(note);
    assert(
      await dlg.getByRole("button", { name: "提交确认现场已停投" }).isEnabled(),
    );
    assert(await dlg.evaluate((el) => el.scrollWidth <= el.clientWidth));
    await dlg
      .locator(".confirm-stop")
      .evaluate((el) => el.scrollIntoView({ block: "center" }));
    await page.screenshot({ path: ".local/v53-mobile.png" });
  } finally {
    await browser.close();
  }
}
const operation = randomUUID();
const [r1, r2] = await Promise.all([
  post(worker, "sign", { ...sign, id: operation }),
  post(worker, "sign", { ...sign, id: operation }),
]);
assert.deepEqual(r1, r2);
await post(worker, "sign", { ...sign, id: operation, note: "篡改内容" }, 409);
await post(admin, "sign", sign, 409);
s = await read();
assert.equal(s.pending, 3);
await post(station, "sign", localSign);
s = await read();
assert.equal(s.pending, 2);
for (const t of s.tasks.filter((t) => !t.signed_at)) {
  await post(admin, "sign", { task: t.id });
  s = await read();
}
await scan();
assert.equal(
  sql("select active from ops_alerts where code='stop-" + ticket + "'"),
  "f",
);
assert.equal(s.pending, 0);
await post(admin, "request", {}, 409);
await admin.act("reconcile", { batch, grant, qty: 0, note });
await post(admin, "request");
s = await read();
const release = (who, expected = 200) =>
  who.act(
    "freeze",
    { lot, value: false, ticket, revision: s.revision, note },
    expected,
  );
await release(admin, 403);
await post(qc, "reject");
await release(qc, 409);
s = await read();
await post(admin, "request");
s = await read();
await release(qc);
s = await read();
assert.equal(s.reviewer, "qc");
assert.equal(s.applicant, "admin");
assert.equal(
  s.events.filter((x) => x.action.includes("签收") && x.task === a.id).length,
  1,
);
assert.equal((await inbox()).length, 0);
assert.throws(() => sql("delete from stop_events where ticket=" + ticket));
assert.equal(
  (await admin.api("freezes?history=true&lot=" + lot)).rows.length,
  1,
);
// A late final signature before the next sample still creates one durable escalation.
const lateLot = "L-PK03";
const late = (await qc.act("freeze", { lot: lateLot, note, value: true }))
  .ticket;
const pending = (await admin.api("freezes?ticket=" + late)).rows[0];
assert.equal(pending.targets, 2);
const both = await Promise.all(
  [0, 1].map(async (n) => {
    const res = await fetch(base + "/api/v1/freezes", {
      method: "POST",
      headers: {
        Cookie: [...admin.cookies.values()].join("; "),
        "Content-Type": "application/json",
        "X-Mes": "1",
        "X-Terminal": admin.terminal,
      },
      body: JSON.stringify({
        action: "sign",
        ticket: late,
        task: pending.tasks[0].id,
        revision: 1,
        id: randomUUID(),
        note: note + n,
      }),
    });
    return res.status;
  }),
);
assert.deepEqual(both.sort(), [200, 409]);
sql("update stop_orders set due=now()-interval '1 minute' where id=" + late);
await post(admin, "sign", {
  ticket: late,
  task: pending.tasks[1].id,
  revision: 2,
});
await scan();
await scan();
assert.equal(
  sql(
    "select count(*) from ops_alerts where code='stop-" +
      late +
      "' and not active",
  ),
  "1",
);
assert.equal(sql("select count(*) from stop_signals"), "0");
assert.equal(
  sql(
    "select count(*) from stop_events where ticket=" +
      late +
      " and action='签收超时'",
  ),
  "1",
);
await post(admin, "request", { ticket: late, revision: 3 });
await qc.act("freeze", {
  lot: lateLot,
  note,
  value: false,
  ticket: late,
  revision: 4,
});
const warehouse = { lot: "Y-RM03", note, value: true };
assert.equal((await qc.act("freeze", warehouse)).ticket, undefined);
await qc.act("freeze", { ...warehouse, value: false });
const manual = await qc.act("freeze", { ...warehouse, emergency: true });
assert.ok(manual.ticket);
await qc.act("freeze", { ...warehouse, value: false }, 409);
await post(admin, "request", { ticket: manual.ticket, revision: 1 });
await qc.act("freeze", {
  ...warehouse,
  value: false,
  ticket: manual.ticket,
  revision: 2,
});
console.log(
  "现场冻结通过",
  checks,
  "HTTP requests, 4 lines, reservations, escalation, replay, receipts, handover and independent review",
);
