import { chromium } from "./browser.mjs";
import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
import { readFileSync } from "node:fs";
import { execFileSync } from "node:child_process";
import { setTimeout as pause } from "node:timers/promises";

const base = process.env.BASE;
assert.equal(base, "http://127.0.0.1:5381");
const log = process.argv[2];
assert(log.startsWith(process.cwd() + "/.local/alerts-"));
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
const path = "operations/alerts";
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
const second = { login: "review.51", password: "Aa!" + randomUUID() };
await admin("accounts", {
  ...second,
  fullName: "告警复核员",
  enabled: true,
  roleKey: "admin",
  emergency: false,
  note: "独立告警测试",
});
const review = await client(second.login, second.password);
await viewer(path, undefined, 403);
await viewer(path + "/scan", {}, 403);
await viewer(path, {}, 403);
await admin(path + "?tab=bad", undefined, 422);
const scan = () => admin(path + "/scan", {});
const queue = async () => (await admin(path + "?q=overdue")).rows;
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
for (let n = 0; n < 38 && !(await queue()).length; n++) await pause(500);
assert.equal((await queue()).length, 1, "background detection");
await Promise.all([scan(), scan(), scan()]);
const [first] = await queue();
assert.equal(first.revision, 1);
const detail = async (id = first.id) =>
  (await admin(path + "?alert=" + id)).detail;
function act(action, revision, id = randomUUID(), alert = first.id) {
  return { id, revision, alert, action, note: "告警验证记录 " + action };
}
await admin(path, { ...act("认领", 1), note: "短" }, 422);
const claim = act("认领", 1);
assert.deepEqual(
  (
    await Promise.all([
      admin(path, claim, "race"),
      review(path, act("认领", 1), "race"),
    ])
  ).sort(),
  [200, 409],
);
const owner = (await detail()).owner === "admin" ? admin : review;
const other = owner === admin ? review : admin;
assert.equal((await detail()).revision, 2);
await other(path, act("提交处理", 2), 403);
const takeover = act("接管", 2);
const ack = await other(path, takeover);
assert.deepEqual(await other(path, takeover), ack);
await other(path, { ...takeover, note: "同号不同说明" }, 409);
await other(path, act("提交处理", 3));
await other(path, act("复核关闭", 4), 403);
await owner(path, act("复核关闭", 4), 409);
await owner(path, act("退回", 4));
await other(path, act("提交处理", 5));
source(false);
await scan();
assert.equal((await detail()).state, "待复核");
source(true);
await owner(path, act("复核关闭", 7), 409);
const reopened = await detail();
assert.equal(reopened.state, "处理中");
assert.equal(reopened.revision, 8);
assert.equal(reopened.history[0].action, "再次触发");
source(false);
await scan();
await other(path, act("提交处理", 9));
const close = act("复核关闭", 10);
const closed = await owner(path, close);
assert.equal(closed.state, "已关闭");
assert.deepEqual(closed, await owner(path, close));
assert.equal((await queue()).length, 0);
const history = await detail();
assert.equal(history.history.length, 11);
assert.equal(history.active, false);
assert.equal(
  (await admin(path + "?tab=已关闭&severity=关注&q=" + first.id)).rows[0].id,
  first.id,
);
for (const stmt of [
  "update ops_alert_events set note='篡改'",
  "delete from ops_alert_events",
  "truncate ops_alert_events",
])
  assert.throws(() => sql(stmt));
source(true);
await scan();
const [secondCase] = await queue();
assert(secondCase.id > first.id);
assert.equal(
  (await admin(path + "?tab=全部&q=overdue&before=" + secondCase.id)).rows
    .length,
  1,
);
assert.equal((await detail()).state, "已关闭");
console.log(
  "Alert service passed",
  checks,
  "HTTP checks plus background scan, parallel claim, takeover, replay, recovery, recurrence and immutable events",
);
// Repeated relapses should keep a single pending case, with independently paged evidence.
for (let n = 0; n < 16; n++) {
  source(false);
  await scan();
  source(true);
  await scan();
}
const many = await detail(secondCase.id);
assert(many.more && many.history.length === 30);
const older = (
  await admin(
    path + "?alert=" + secondCase.id + "&older=" + many.history.at(-1).revision,
  )
).detail;
assert(!older.more && older.history.length === 3);
assert.equal(
  new Set([...many.history, ...older.history].map((x) => x.revision)).size,
  33,
);
// Fault only the test schema. Listing and history must remain readable during a broken probe.
sql("alter table worker_pulse rename to missing_worker_pulse");
try {
  for (let n = 0; n < 44 && !(await admin()).interrupted; n++) await pause(500);
  assert((await admin()).interrupted);
} finally {
  sql("alter table missing_worker_pulse rename to worker_pulse");
}
await scan();
const restored = await admin(path + "?q=sampling");
assert(!restored.interrupted && restored.sampled && restored.rows.length === 1);
console.log(
  "Paged timeline and detection outage recovery passed",
  checks,
  "HTTP checks",
);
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
    const p = await b.newPage({ viewport: { width: 1480, height: 980 } });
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
    await btn(p, "告警工单").click();
    const card = p.locator(".ops51");
    await card.locator(".cases51").waitFor();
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
    await p.screenshot({ path: ".local/v51-" + n + ".png" });
  }
  const { p, card } = await page({ login: "admin" });
  await card.getByLabel("搜索告警").fill("流程审批");
  await btn(card, "查询").click();
  await card.locator(".cases51 button").first().click();
  async function action(root, name, text) {
    await root.getByLabel("处理说明或证据编号").fill(text);
    await btn(root, name).click();
    await root.getByText(name + "已记录", { exact: true }).waitFor();
  }
  await action(card, "认领", "值班接手，核查流程负责人");
  await action(card, "提交处理", "审批人已收到提醒，等待回执");
  await card.getByText("请由另一位管理员独立复核。").waitFor();
  await snap(p, "overview");
  const { p: r, card: panel } = await page(second);
  await panel
    .locator(".cases51 button")
    .filter({ hasText: "流程审批超期" })
    .click();
  await panel.getByLabel("处理说明或证据编号").fill("复验现场结果");
  assert(await btn(panel, "复核关闭").isDisabled());
  source(false);
  await btn(panel, "立即检测").click();
  await panel.getByText("信号已恢复", { exact: true }).waitFor();
  await snap(r, "review");
  await action(panel, "复核关闭", "已确认审批不再逾期");
  await panel.getByLabel("工单状态").selectOption("已关闭");
  await panel
    .locator(".cases51 button")
    .filter({ hasText: "流程审批超期" })
    .first()
    .click();
  await panel.getByText("已确认审批不再逾期", { exact: true }).waitFor();
  await r.setViewportSize({ width: 390, height: 844 });
  await panel.locator(".detail51").scrollIntoViewIfNeeded();
  await snap(r, "mobile");
  await r.context().setOffline(true);
  await panel.getByText(/连接已中断/).waitFor();
  assert.equal(await panel.locator("textarea").count(), 0);
  await r.context().setOffline(false);
  await panel.locator(".cases51").waitFor();
  assert.deepEqual(errors, []);
  console.log(
    "Alert UI passed: two admins, active-source veto, history, mobile, offline and reconnect",
  );
} finally {
  await b.close();
}
