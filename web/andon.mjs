import { chromium } from "./browser.mjs";
import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
import { readFileSync } from "node:fs";
import { execFileSync } from "node:child_process";
import { setTimeout as pause } from "node:timers/promises";

const base = process.env.BASE;
assert.equal(base, "http://127.0.0.1:5399");
const log = process.argv[2];
assert(log.startsWith(process.cwd() + "/.local/andon-"));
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
const admin = client(),
  leader = client(),
  worker = client(),
  viewer = client(),
  warehouse = client(),
  qc = client();
await worker.api("andon", undefined, 401);
for (const [c, n] of [
  [worker, "worker"],
  [admin, "admin"],
  [leader, "leader"],
  [viewer, "viewer"],
  [qc, "qc"],
  [warehouse, "warehouse"],
])
  await c.login(n);
const note = "安灯测试专用记录";
const read = (c = admin, q = "", status = 200) =>
  c.api("andon" + q, undefined, status);
const call = (c, p = {}, status = 200) =>
  c.api(
    "andon",
    {
      id: randomUUID(),
      action: "call",
      kind: "缺料",
      line: 1,
      device: "D01",
      note,
      ...p,
    },
    status,
  );
const config = { action: "configure", minutes: 3 };
await call(leader, config, 403);
await call(admin, { ...config, minutes: 241 }, 422);
await call(admin, config);
await call(admin, config, 409);
await call(viewer, {}, 403);
await call(worker, { device: "BAD" }, 409);
await call(worker, { kind: "故障" }, 422);
const id = randomUUID();
const [one, two] = await Promise.all([
  call(worker, { id }),
  call(worker, { id }),
]);
assert.deepEqual(one, two);
const { ticket } = one;
await call(worker, { id, kind: "设备" }, 409);
await call(worker, {}, 409);
const detail = async () => (await read(admin, "?ticket=" + ticket)).items[0];
const get = await detail();
assert.equal(get.station, "投料岗");
assert.equal(get.batch, "B-1");
assert.equal(Date.parse(get.due) - Date.parse(get.opened), 180000);
assert(
  (await read(admin, "?ticket=" + ticket)).people.some(
    (x) => x.login === "warehouse",
  ),
);
const act = (c, action, revision, status = 200, p = {}) =>
  call(c, { ticket, action, revision, ...p }, status);
await act(worker, "assign", 1, 403, { target: "qc" });
await act(admin, "assign", 1, 403, { target: "viewer" });
await act(admin, "assign", 1, 422, { target: "worker" });
await act(leader, "assign", 1, 200, { target: "warehouse" });
await act(qc, "accept", 2, 403);
await act(warehouse, "accept", 1, 409);
await call(admin, { ...config, minutes: 10, revision: 1 });
assert.equal((await detail()).due, get.due);
const msg = (await warehouse.api("messages?category=andon")).items[0];
await warehouse.api("messages/read", { tokens: [msg.token], seen: true });
assert.equal((await detail()).state, "待响应");
sql(
  "update andon_calls set opened=now()-interval '4 minutes',due=now()-interval '1 minute' where id=" +
    ticket,
);
const scan = () => admin.api("operations/alerts/scan", {});
await Promise.all([scan(), scan()]);
assert.equal(
  sql(
    "select count(*) from ops_alerts where active and code='andon-" +
      ticket +
      "'",
  ),
  "1",
);
const board = await viewer.api("production-board");
assert(!JSON.stringify(board).includes(note));
assert.equal(board.lines[0].andon.late, 1);
assert.equal(board.lines[0].stop, null);
assert.equal((await read(leader, "?filter=late")).items[0].id, ticket);
assert.notEqual(
  (await warehouse.api("messages?category=andon")).items[0].token,
  msg.token,
);
await act(warehouse, "accept", 2);
await scan();
assert.equal(
  sql(
    "select count(*) from ops_alerts where active and code='andon-" +
      ticket +
      "'",
  ),
  "0",
);
await act(worker, "cancel", 3, 409);
await act(warehouse, "progress", 3);
await act(leader, "assign", 4, 200, { target: "admin" });
await act(warehouse, "resolve", 5, 403);
await act(admin, "resolve", 5);
await act(admin, "rate", 6, 403, { rating: 5 });
await act(worker, "rate", 6, 422, { rating: 6 });
await act(worker, "rework", 6);
await act(admin, "resolve", 7);
await act(worker, "rate", 8, 200, { rating: 4 });
await act(worker, "rate", 9, 409, { rating: 5 });
const archive = await read(admin, "?ticket=" + ticket);
assert.equal(archive.events.length, 9);
assert.equal(archive.items[0].rating, 4);
assert.deepEqual(
  archive.stats.map((s) => [s.answered, s.late, s.stars]),
  [[1, 1, 4]],
);
assert.equal((await read(admin, "?filter=history")).items[0].id, ticket);
assert.equal((await admin.api("messages?category=andon")).items.length, 0);
assert.throws(() => sql("delete from andon_events where ticket=" + ticket));
const race = await Promise.allSettled([
  call(worker, { kind: "设备" }),
  call(worker, { kind: "设备" }),
]);
assert.equal(race.filter((r) => r.status === "fulfilled").length, 1);
assert.equal(race.find((r) => r.status === "rejected").reason.actual, 409);
const eq = race.find((r) => r.status === "fulfilled").value.ticket;
const accept = await Promise.allSettled([
  act(qc, "accept", 1, 200, { ticket: eq }),
  act(leader, "accept", 1, 200, { ticket: eq }),
]);
assert.equal(accept.filter((r) => r.status === "fulfilled").length, 1);
assert.equal(accept.find((r) => r.status === "rejected").reason.actual, 409);
const save = async (kind, p) =>
  (await admin.api("security", { kind, note, ...p })).id;
const unit = await save("unit", {
  name: "安灯三线",
  lines: [3],
  zones: ["原料库"],
});
const post = await save("post", { name: "三线维修", supervisor: false });
const login = "andon.tech",
  password = "Change!" + randomUUID();
const role = await save("role", {
  name: "三线安灯",
  template: "mechanic",
  menus: ["andon"],
  actions: ["andonHandle"],
  enabled: true,
});
await save("member", {
  login,
  password,
  unit,
  post,
  fullName: "三线维修",
  enabled: true,
  emergency: false,
  assignments: [{ role }],
});
const scoped = client();
await scoped.login(login, password);
assert.deepEqual(
  (await read(scoped)).lines.map((x) => x.id),
  [3],
);
await read(scoped, "?ticket=" + eq, 403);
await read(scoped, "?line=1", 403);
await act(scoped, "progress", 2, 403, { ticket: eq });
assert(
  !(await read(admin, "?ticket=" + eq)).people.some((x) => x.login === login),
);
const station = client();
await station.login("operator");
const { code } = await admin.api("terminal", {
  mode: "enroll",
  line: 3,
  target: "D01",
  note,
});
await station.api("terminal", { mode: "activate", code });
await call(worker, { line: 3 }, 403);
await call(station, { line: 3, device: "D02" }, 403);
const third = (await call(station, { line: 3, kind: "质量" })).ticket;
assert.equal((await scoped.api("messages?category=andon")).items.length, 1);
await act(admin, "assign", 1, 200, { line: 3, ticket: third, target: login });
await act(scoped, "accept", 2, 200, { line: 3, ticket: third });
await act(scoped, "resolve", 3, 200, { line: 3, ticket: third });
await act(station, "rate", 4, 200, { line: 3, ticket: third, rating: 5 });
const extra = (await call(worker, { line: 4, kind: "其他" })).ticket;
await act(worker, "cancel", 1, 200, { line: 4, ticket: extra });
assert.equal((await read(admin, "?line=4")).stats[0].cancelled, 1);
console.log(
  "安灯呼叫、派单、超时、消息、大屏、复核评价、角色产线、配对、防重与并发通过",
  checks,
  "HTTP checks",
);
if (process.env.BROWSER_TEST === "1") {
  const browser = await chromium.launch({
    executablePath:
      process.env.CHROME ||
      "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
    headless: true,
    args: ["--disable-gpu"],
  });
  let p;
  const errors = [];
  const click = (root, name) =>
    root.getByRole("button", { name, exact: true }).click();
  const enter = async (login, route, width = 1440, height = 960) => {
    p = await browser.newPage({ viewport: { width, height } });
    p.setDefaultTimeout(14000);
    p.on("pageerror", (e) => errors.push(e.message));
    assert.equal(
      (
        await p.request.post(base + "/api/v1/login", {
          headers: { "X-Mes": "1" },
          data: { login },
        })
      ).status(),
      200,
    );
    await p.goto(base + "/#" + route);
    return p;
  };
  const screenshot = async (k) => {
    await p.waitForTimeout(250);
    assert(
      await p.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth + 1,
      ),
    );
    await p.screenshot({ path: ".local/v56-" + k + ".png" });
  };
  const dialog = () => p.getByRole("dialog", { name: "安灯操作" });
  const confirm = async (action, record) => {
    if (record) await dialog().getByLabel("现场记录").fill(record);
    await click(dialog(), action);
    await dialog().waitFor({ state: "hidden" });
  };
  const refresh = async () => {
    await click(p.locator(".ad"), "刷新安灯");
  };
  try {
    const user = await enter("worker", "feed", 390, 844);
    await p.locator("select.wide").selectOption("B-1");
    await p.locator(".ad-quick").getByText("1 号线 · D01").waitFor();
    await p.context().setOffline(true);
    await p.getByText("断网无法送达，请电话或对讲通知").waitFor();
    assert.equal(
      await p.getByRole("button", { name: "一键呼叫缺料" }).count(),
      0,
    );
    await p.context().setOffline(false);
    await click(p, "一键呼叫缺料");
    await p.locator(".ad-case").getByText("待响应", { exact: true }).waitFor();
    await p.getByText(/安灯已送达/).waitFor({ state: "hidden" });
    await screenshot("mobile");
    const otherLine = await call(worker, {
      line: 5,
      device: "D02",
      kind: "质量",
      note: "封口偏移，已留样，请质检到线复核",
    });
    await act(leader, "assign", 1, 200, {
      line: 5,
      ticket: otherLine.ticket,
      target: "qc",
    });
    sql(
      "update andon_calls set opened=now()-interval '6 minutes',due=now()-interval '1 minute' where id=" +
        otherLine.ticket,
    );
    const dispatch = await enter("admin", "andon");
    await p.locator(".ad-card").filter({ hasText: "缺料" }).first().waitFor();
    await p.getByLabel("呼叫工位").selectOption("1/D01");
    await screenshot("desk");
    await p.locator(".ad-card").filter({ hasText: "缺料" }).first().click();
    await click(p.locator(".ad-case"), "派单");
    await dialog().locator("select").selectOption("warehouse");
    await confirm("确认派单");
    await p
      .locator(".ad-case")
      .getByText("warehouse", { exact: true })
      .waitFor();
    const handler = await enter("warehouse", "andon");
    await p.locator(".ad-card").filter({ hasText: "缺料" }).first().click();
    await click(p.locator(".ad-case"), "响应接单");
    await confirm("响应接单");
    await p.locator(".ad-case").getByText("处理中", { exact: true }).waitFor();
    await click(p.locator(".ad-case"), "记录进展");
    await confirm("记录进展", "已复核工单，补料送往一号线");
    await p.getByText("已复核工单，补料送往一号线").waitFor();
    await click(p.locator(".ad-case"), "提交处理");
    await confirm("提交处理", "物料已到工位，现场核对完成");
    await p.locator(".ad-case").getByText("待评价", { exact: true }).waitFor();
    assert.equal(await p.getByRole("button", { name: "评价关闭" }).count(), 0);
    p = user;
    await refresh();
    await click(p.locator(".ad-case"), "评价关闭");
    await click(dialog(), "5 分");
    await confirm("评价关闭", "到线及时，物料批号一致");
    await p.locator(".ad-case").getByText("已关闭", { exact: true }).waitFor();
    p = dispatch;
    await refresh();
    await p.locator(".ad-case").getByText("已关闭", { exact: true }).waitFor();
    await screenshot("history");
    await click(p, "返回队列");
    await click(p.locator(".ad"), "响应统计");
    await p.locator(".ad-stats .ad-box").first().waitFor();
    await screenshot("stats");
    await p.getByLabel("安灯产线").selectOption("5");
    await p.getByRole("button", { name: "响应时限 5 分钟" }).click();
    await dialog().getByRole("spinbutton").fill("8");
    await confirm("保存时限", "模拟五号线值班调整");
    await p.getByRole("button", { name: "响应时限 8 分钟" }).waitFor();
    await p.goto(base + "/#screen");
    const card = p.locator('.wall article[data-line="1"]');
    await card.getByText(/安灯 · 设备/).waitFor();
    await card.click();
    await p.getByRole("button", { name: /进入安灯协同/ }).click();
    await p.locator(".ad-card").first().waitFor();
    assert.equal(await p.getByLabel("安灯产线").inputValue(), "1");
    assert.deepEqual(errors, []);
    console.log(
      "移动端断网、工位一键呼叫、管理员派单、仓管接单、处理评价、统计与指挥中心跳转通过",
    );
  } catch (e) {
    if (p) {
      console.log((await p.locator("body").innerText()).slice(-460));
      await p.screenshot({ path: ".local/v56-fail.png" }).catch(() => {});
    }
    throw e;
  } finally {
    await browser.close();
  }
}
