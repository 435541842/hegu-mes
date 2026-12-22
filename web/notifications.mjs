import { chromium } from "./browser.mjs";
import assert from "node:assert/strict";
import { randomUUID, createHmac } from "node:crypto";
import { readFileSync } from "node:fs";
import { execFileSync } from "node:child_process";
import { setTimeout as pause } from "node:timers/promises";

const base = process.env.BASE;
assert.equal(base, "http://127.0.0.1:5381");
const log = process.argv[2];
assert(log.startsWith(process.cwd() + "/.local/notify-"));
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
const path = "operations/notifications";
let checks = 0;
async function client(login, password) {
  let cookie = "";
  async function call(route = path, body, status = 200) {
    const response = await fetch(base + "/api/v1/" + route, {
      method: body ? "POST" : "GET",
      headers: {
        "Content-Type": "application/json",
        "X-Mes": "1",
        Cookie: cookie,
      },
      body: JSON.stringify(body),
    });
    if (status === "race") return response.status;
    const result = await response.text();
    assert.equal(response.status, status, route + " " + result.slice(0, 230));
    if (response.headers.has("set-cookie"))
      cookie = response.headers.get("set-cookie").split(";")[0];
    checks++;
    return result ? JSON.parse(result) : {};
  }
  await call("login", { login, password });
  return call;
}
const admin = await client("admin");
const viewer = await client("viewer");
import http from "node:http";
import net from "node:net";
const calls = [],
  mail = [];
let accept = false;
const hook = http.createServer(async (req, res) => {
  let body = "";
  for await (const chunk of req) body += chunk;
  const data = JSON.parse(body);
  const url = new URL(req.url, "http://127.0.0.1");
  const id = req.headers["idempotency-key"];
  assert.match(id, /^[0-9a-f-]{36}$/);
  calls.push({ id, path: url.pathname });
  if (url.pathname === "/sms") {
    assert.equal(
      req.headers.authorization,
      "Bearer mock-sms-gateway-authorization",
    );
    assert.equal(data.id, id);
    assert.equal(data.to, "test-duty");
    assert.match(data.text, /流程审批/);
    res.end(JSON.stringify({ accepted: true, id: accept ? id : "wrong" }));
    return;
  }
  assert.equal(data.msgtype, "text");
  assert.match(data.text.content, /流程审批/);
  if (url.pathname === "/ding") {
    const timestamp = url.searchParams.get("timestamp");
    assert(Math.abs(Number(timestamp) - Date.now()) < 15000);
    assert.equal(
      url.searchParams.get("sign"),
      createHmac("sha256", "mock-ding")
        .update(timestamp + "\nmock-ding")
        .digest("base64"),
    );
  } else assert.equal(url.searchParams.get("key"), "mock-key");
  res.end('{"errcode":0}');
});
const smtp = net.createServer((s) => {
  s.on("error", (e) => {
    if (e.code !== "ECONNRESET") throw e;
  });
  s.write("220 localhost\r\n");
  let raw = "",
    body = null;
  s.on("data", (chunk) => {
    raw += chunk;
    while (raw.includes("\r\n")) {
      const i = raw.indexOf("\r\n"),
        line = raw.slice(0, i);
      raw = raw.slice(i + 2);
      if (body !== null) {
        if (line !== ".") {
          body += line + "\n";
          continue;
        }
        mail.push(body);
        body = null;
      } else if (line === "DATA") {
        s.write("354 send\r\n");
        body = "";
        continue;
      } else if (line === "QUIT") {
        s.end("221 bye\r\n");
        return;
      }
      s.write("250 localhost\r\n");
    }
  });
});
for (const [server, port] of [
  [hook, 5397],
  [smtp, 5398],
])
  await new Promise((resolve) => server.listen(port, "127.0.0.1", resolve));
const route = "operations/alerts";
const scan = () => admin(route + "/scan", {});
const start = await admin();
assert.deepEqual(start.targets.map((t) => t.key).sort(), [
  "@admin",
  "DING",
  "MAIL",
  "SMS",
  "WX",
]);
assert.equal(start.rules.length, 0);
await viewer(path, undefined, 403);
await viewer(path, {}, 403);
await viewer(path + "/retry", {}, 403);
await admin(path + "?status=bad", undefined, 422);
const level = (minutes, ...day) => ({ minutes, day, night: day });
const spec = {
  enabled: true,
  template: "禾谷 {工厂} {级别} {单号} {标题} · {动作} · {阶段} · {时间}",
  levels: [
    level(0, "@admin", "DING", "WX", "MAIL", "SMS"),
    level(10, "@admin", "DING"),
    level(30, "@admin"),
  ],
};
const pub = (change = {}) => ({
  id: randomUUID(),
  severity: "关注",
  revision: 0,
  spec: { ...spec, ...change },
});
await admin(path, pub({ template: "{单号}{标题}{密码}" }), 422);
await admin(path, pub({ levels: [level(0, "@admin"), level(0, "WX")] }), 422);
await admin(path, pub({ levels: [level(0, "MISSING")] }), 409);
const req = pub();
await admin(path, req);
await admin(path, req);
const edit = () => admin(path, { ...pub(), revision: 1 }, "race");
assert.deepEqual((await Promise.all([edit(), edit()])).sort(), [200, 409]);
sql(
  "insert into wf_templates values('试运行',1,true,'[]','admin','超期测试',now());insert into wf_cases(ticket,kind,version,requester,title,amount,reference,payload,route,due,reminded) values('ops51','试运行',1,'admin','样本',0,'','{}','[]',now()-interval '1 day',now())",
);
function source(active) {
  sql(
    "update wf_cases set due=now()" +
      (active ? "-" : "+") +
      "interval '1 day' where ticket='ops51'",
  );
}
await Promise.all([scan(), scan()]);
const [alert] = (await admin(route + "?q=overdue")).rows;
assert.equal(alert.severity, "关注");
const records = path + "?alert=" + alert.id;
async function until(ok) {
  let rows;
  for (let i = 0; i < 60; i++) {
    rows = (await admin(records)).rows;
    if (ok(rows)) return rows;
    await pause(250);
  }
  throw Error(
    JSON.stringify(rows.map((r) => [r.stage, r.channel, r.state, r.message])),
  );
}
const rows = await until(
  (rows) =>
    rows.filter((r) => r.state === "已受理").length === 4 &&
    rows.some((r) => r.state === "待重试"),
);
assert.equal(rows.length, 8);
assert.equal(mail.length, 1);
assert(mail[0].includes(rows.find((r) => r.target === "MAIL").id));
assert.equal(calls.length, 3);
assert(!JSON.stringify(await admin()).match(/mock-|mes.invalid|test-duty/));
const inbox = async () => (await admin("messages?category=operations")).items;
const [msg] = await inbox();
assert.equal(msg.code, String(alert.id));
await admin("messages/read", { seen: true, tokens: [msg.token] });
assert((await inbox())[0].seen);
assert.equal((await viewer("messages?category=operations")).items.length, 0);
const sms = rows.find((r) => r.target === "SMS");
const retry = { job: sms.seq, id: randomUUID(), attempts: 3 };
await admin(path + "/retry", retry, 409);
for (const [n, seconds] of [
  [1, 30],
  [2, 120],
]) {
  await until((rows) =>
    rows.some(
      (r) => r.seq === sms.seq && r.state === "待重试" && r.attempts === n,
    ),
  );
  assert.equal(
    +sql(
      "select round(extract(epoch from next_at-updated)) from notify_queue where seq=" +
        sms.seq,
    ),
    seconds,
  );
  sql("update notify_queue set next_at=now() where seq=" + sms.seq);
}
await until((rows) =>
  rows.some((r) => r.seq === sms.seq && r.state === "已失败"),
);
accept = true;
await admin(path + "/retry", retry);
await admin(path + "/retry", retry);
await until((rows) =>
  rows.some((r) => r.seq === sms.seq && r.state === "已受理"),
);
assert.equal(calls.filter((c) => c.id === sms.id).length, 4);
assert.equal((await admin(records + "&job=" + sms.seq)).history.length, 5);
sql(
  // Simulate an API process stopping after claiming a delivery.
  "update notify_queue set next_at=now(), state='发送中', lease=gen_random_uuid(), attempts=1 where stage=1 and alert=" +
    alert.id,
);
await until(
  (rows) =>
    rows.filter((r) => r.stage === 1 && r.state === "已受理").length === 2,
);
assert.equal((await inbox()).filter((m) => !m.seen).length, 1);
const job1 = rows.find((r) => r.stage === 1 && r.channel === "钉钉");
const leaseHistory = (await admin(records + "&job=" + job1.seq)).history;
assert.deepEqual(
  leaseHistory.map((h) => h.state),
  ["已受理", "租约超时"],
);
assert.equal(leaseHistory[0].attempt, 2);
for (const table of ["notify_history", "notify_rules"]) {
  assert.throws(() => sql("begin;delete from " + table + ";rollback"));
}
source(false);
await scan();
await until(
  (rows) =>
    rows.some((r) => r.stage === 2 && r.state === "已取消") &&
    rows.filter((r) => r.event === 2 && r.state === "已受理").length === 5,
);
assert.equal((await admin(records + "&status=已取消")).rows.length, 1);
source(true);
await scan();
await until((rows) => rows.some((r) => r.stage === 2 && r.state === "待发送"));
await admin(path, { ...pub(), revision: 2 });
assert((await admin(records)).rows.every((r) => r.state !== "待发送"));
assert(
  !readFileSync(log, "utf8").match(
    /mock-key|mock-ding|mock-sms-gateway-authorization|duty@mes.invalid/,
  ),
);
console.log(
  "Notification channels, retries, escalation, recovery, revision and isolation passed",
  checks,
  "HTTP requests",
);
// A separate check with the default two 12-hour shifts.
source(false);
await scan();
const roster = (minutes) => ({ minutes, day: ["WX"], night: ["DING"] });
await admin(path, {
  ...pub({ levels: [roster(0), roster(720), roster(1440)] }),
  revision: 3,
});
source(true);
await scan();
const upcoming = (
  await until((rows) =>
    rows.some((r) => r.policy === 4 && r.state === "已受理"),
  )
).filter((r) => r.policy === 4);
assert.equal(upcoming.length, 3);
assert.notEqual(upcoming[0].shift, upcoming[1].shift);
assert.equal(upcoming[0].shift, upcoming[2].shift);
for (const r of upcoming)
  assert.equal(r.target, r.shift === "白班" ? "WX" : "DING");
await admin(path, { ...pub({ enabled: false }), revision: 4 });
assert.equal(
  (await admin(records)).rows.filter(
    (r) => r.policy === 4 && r.state === "已取消",
  ).length,
  2,
);
await admin(path, { ...pub(), revision: 5 });
console.log(
  "Expired lease recovery, immutable notification history, 12h and 24h duty routing and policy disable passed",
);
smtp.close();
hook.close();
if (process.env.BROWSER_TEST !== "1") process.exit(0);
const b = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
});
try {
  const errors = [];
  const btn = (p, name) => p.getByRole("button", { name, exact: true });
  async function page(account) {
    const p = await b.newPage({ viewport: { width: 1480, height: 1360 } });
    p.setDefaultTimeout(9000);
    p.on("pageerror", (e) => errors.push(e.message));
    assert.equal(
      (
        await p.request.post(base + "/api/v1/login", {
          data: account,
          headers: { "X-Mes": "1" },
        })
      ).status(),
      200,
    );
    await p.goto(base + "/#config");
    await btn(p, "通知与升级").click();
    const card = p.locator(".notice52");
    await card.locator("textarea").waitFor();
    return { p, card };
  }
  async function snap(p, n) {
    await p.waitForTimeout(180);
    assert(
      await p.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth + 1,
      ),
      n + " overflow",
    );
    await p.screenshot({ path: ".local/v52-" + n + ".png" });
  }
  const { p, card } = await page({ login: "admin" });
  p.on("dialog", (d) => d.accept());
  await card.getByLabel("启用严重级别通知").check();
  for (const shift of ["白班", "夜班"])
    await card.getByLabel("首发 " + shift + " @admin").check();
  await btn(card, "发布策略").click();
  await card.getByText("策略已发布").waitFor();
  await btn(card, "关注").click();
  await card.getByLabel("二级升级分钟").waitFor();
  await card.evaluate((el) => el.scrollIntoView({ block: "center" }));
  await snap(p, "overview");
  await card.getByRole("button", { name: /发送记录/ }).click();
  await p.setViewportSize({ width: 1480, height: 1000 });
  await btn(card, "下一页").click();
  await card
    .locator(".records52 button")
    .filter({ hasText: "短信" })
    .filter({ hasText: "4 次" })
    .first()
    .click();
  await btn(card, "收起详情").waitFor();
  await snap(p, "review");
  await p.setViewportSize({ width: 390, height: 844 });
  await btn(card, "收起详情").scrollIntoViewIfNeeded();
  await snap(p, "mobile");
  await p.context().setOffline(true);
  await card.getByText(/已断网/).waitFor();
  await p.context().setOffline(false);
  await card.locator(".records52 button").first().waitFor();
  await btn(p, "消息与待办").click();
  await p.getByLabel("消息来源").selectOption("operations");
  await p
    .locator(".msg-list article")
    .filter({ hasText: "流程审批超期" })
    .first()
    .locator(".msg-actions button")
    .first()
    .click();
  await p
    .locator(".detail51 h3")
    .filter({ hasText: "#" + alert.id + " 流程审批超期" })
    .waitFor();
  assert.deepEqual(errors, []);
  console.log(
    "Notification UI published, history, 390px mobile, offline and reconnect passed",
  );
} finally {
  await b.close();
}
