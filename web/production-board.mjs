import { chromium } from "./browser.mjs";
import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
import { readFileSync } from "node:fs";
import { execFileSync } from "node:child_process";
import { setTimeout as pause } from "node:timers/promises";

const base = process.env.BASE;
assert.equal(base, "http://127.0.0.1:5397");
const log = process.argv[2];
assert(log.startsWith(process.cwd() + "/.local/production-board-"));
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
  viewer = client(),
  worker = client();
const path = "production-board",
  note = "测试停线记录禁止展示";
await admin.api(path, undefined, 401);
for (const [c, login] of [
  [admin, "admin"],
  [leader, "leader"],
  [viewer, "viewer"],
  [worker, "worker"],
])
  await c.login(login);
await admin.act("supervisor", { value: true, note });
const read = () => admin.api(path);
const initial = await read();
assert.equal(initial.lines.length, 15);
const daily = await admin.api("production-day");
assert.equal(initial.day, daily.day);
for (const l of initial.lines) {
  const slots = daily.slots.filter((s) => s.line === l.id);
  assert.equal(
    l.day + l.night,
    slots.reduce((a, b) => a + b.confirmed, 0),
  );
  assert.equal(
    l.pending,
    slots.reduce((a, b) => a + b.pending, 0),
  );
  assert.equal(l.plan, daily.plans?.find((p) => p.line === l.id)?.plan ?? 0);
  assert.equal(
    Object.values(l.hours).reduce((a, b) => a + b, 0),
    l.day + l.night,
  );
  assert.equal(l.stop, null);
  assert(!l.efficiency);
}
const machine = "PACK55",
  day = sql("select production_date(now())-1");
const asset = {
  machine,
  name: "一号包装机",
  model: "Q55",
  line: 1,
  owner: "包装班组",
  unit: "箱",
  ideal: 1,
  inspectDays: 5,
  maintainDays: 30,
  instructions: "检查包装机",
  protocol: "OPC UA",
  point: "Line1.Pack55",
  enabled: true,
  revision: 0,
  note,
};
await admin.act("machineSave", asset);
const detail = {
  machine,
  day,
  shift: "白班",
  starts: day + "T19:00",
  ends: day + "T20:00",
  total: 3000,
  rejects: 120,
  source: "设备计数",
  ideal: 1,
  revision: 0,
  note,
};
await admin.act("oeeSave", detail);
assert.equal((await read()).lines[0].efficiency.percent, 80);
await admin.act("oeeSave", { ...detail, revision: 1, rejects: 30 });
assert.deepEqual((await viewer.api(path)).lines[0].efficiency, {
  day,
  shift: "白班",
  percent: 82.5,
  samples: 1,
  abnormal: false,
});
assert(!(await worker.api(path)).lines[0].efficiency);
await admin.act("machineSave", {
  ...asset,
  machine: "PACK56",
  name: "二号包装机",
  point: "Line1.Pack56",
});
await admin.act("oeeSave", {
  ...detail,
  machine: "PACK56",
  starts: day + "T18:00",
  total: 6000,
  rejects: 600,
});
assert.deepEqual((await read()).lines[0].efficiency, {
  day,
  shift: "白班",
  percent: 77.5,
  samples: 2,
  abnormal: false,
});
const save = async (kind, p) =>
  (await admin.api("security", { kind, note, ...p })).id;
const unit = await save("unit", {
  name: "三线看板",
  lines: [3],
  zones: ["原料库"],
});
const post = await save("post", { name: "看板", supervisor: false });
const login = "screen.three",
  password = "Change!" + randomUUID();
const role = await save("role", {
  name: "三线展示",
  template: "viewer",
  menus: ["command"],
  actions: [],
  enabled: true,
});
await save("member", {
  login,
  password,
  unit,
  post,
  fullName: "三线看板",
  enabled: true,
  emergency: false,
  assignments: [{ role }],
});
const scoped = client();
await scoped.login(login, password);
assert.deepEqual(
  (await scoped.api(path)).lines.map((l) => l.id),
  [3],
);
await scoped.api("production-day", undefined, 403);
await scoped.api("line-cases", undefined, 403);
const stop = (line, cause) =>
  admin.api("line-cases", {
    line,
    id: randomUUID(),
    note,
    cause,
    minutes: 20,
    action: "stop",
  });
const act = (by, line, ticket, action, revision) =>
  by.api("line-cases", {
    line,
    ticket,
    id: randomUUID(),
    note,
    action,
    revision,
  });
const fault = await admin.act("deviceFault", { line: 2, target: "D02", note });
const ticket = (await stop(1, "设备")).ticket;
await act(admin, 1, ticket, "request", 1);
const other = (await stop(3, "质检")).ticket;
sql("update line_cases set due=now()-interval '1 minute' where id=" + other);
const ready = await read();
assert.equal(ready.lines[0].stop.pending, true);
assert.equal(ready.lines[1].risks["工位故障"], 1);
assert.equal(ready.lines[1].stop, null);
assert(!JSON.stringify(ready).includes(note));
assert.deepEqual(
  (await scoped.api(path + "?line=1")).lines.map((l) => l.id),
  [3],
);
assert.equal((await scoped.api(path)).lines[0].stop.id, other);
console.log(
  "看板权限、生产日、班次、风险、修订版 OEE 与停线状态通过",
  checks,
  "HTTP checks",
  JSON.stringify(ready).length,
  "chars",
);
if (process.env.BROWSER_TEST === "1") {
  const b = await chromium.launch({
    headless: true,
    executablePath:
      process.env.CHROME ||
      "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
    args: ["--disable-gpu"],
  });
  const errors = [];
  let page;
  try {
    async function enter(user, pass, route, width, height) {
      const p = await b.newPage({ viewport: { width, height } });
      p.setDefaultTimeout(15000);
      p.on("pageerror", (e) => errors.push(e.message));
      assert.equal(
        (
          await p.request.post(base + "/api/v1/login", {
            headers: { "X-Mes": "1" },
            data: { login: user, password: pass },
          })
        ).status(),
        200,
      );
      await p.goto(base + "/#" + route);
      return p;
    }
    const click = (p, name) =>
      p.getByRole("button", { name, exact: true }).click();
    page = await enter("admin", undefined, "screen", 1366, 768);
    const wall = page.locator(".wall"),
      cards = wall.locator("article");
    await cards.nth(14).waitFor();
    const noOverflow = async () =>
      assert(
        await wall.evaluate(
          (el) =>
            el.scrollWidth <= el.clientWidth + 1 &&
            el.scrollHeight <= el.clientHeight + 1,
        ),
        JSON.stringify(
          await wall.evaluate((el) => [
            el.scrollWidth,
            el.clientWidth,
            el.scrollHeight,
            el.clientHeight,
          ]),
        ),
      );
    await noOverflow();
    await page.screenshot({ path: ".local/v55-wall.png" });
    assert.equal(await cards.count(), 15);
    await cards.nth(0).getByText("待复产审批").waitFor();
    await cards.nth(2).getByText(/超时/).waitFor();
    assert.match(await cards.nth(0).innerText(), /77.5%/);
    await click(wall, "在产");
    assert.equal(await cards.count(), 6);
    await click(wall, "停线");
    assert.equal(await cards.count(), 2);
    await wall
      .locator(".wb-tabs button")
      .filter({ hasText: "指挥队列" })
      .click();
    await wall.locator(".wb-queue button").first().waitFor();
    assert.equal(
      await wall.locator(".wb-queue button").first().getAttribute("data-line"),
      "3",
    );
    await page.waitForTimeout(200);
    await page.screenshot({ path: ".local/v55-queue.png" });
    await wall.locator('.wb-queue button[data-line="1"]').click();
    const handle = wall.getByRole("button", { name: "进入停线与复产" });
    await handle.waitFor();
    await page.context().setOffline(true);
    await wall.getByText("数据未更新", { exact: true }).waitFor();
    assert(await handle.isDisabled());
    await page.context().setOffline(false);
    await wall.getByText("实时更新", { exact: true }).waitFor();
    await handle.click();
    const desk = page.locator("dialog.lc");
    await desk.getByText("待复产审批", { exact: true }).waitFor();
    await click(desk, "关闭停线面板");
    await click(wall, "设备效率");
    await wall.locator(".wb-oee").getByText("77.5%").waitFor();
    await click(wall, "产量排名");
    await wall.locator(".rank button").first().click();
    await click(wall, "关闭详情");
    await click(wall, "产线看板");
    await act(leader, 1, ticket, "approve", 2);
    await cards
      .first()
      .getByText("生产中", { exact: true })
      .waitFor({ timeout: 21000 });
    await click(wall, "轮播");
    await wall.locator(".wb-queue").waitFor({ timeout: 18000 });
    await click(wall, "暂停轮播");
    await click(wall, "产线看板");
    await page.setViewportSize({ width: 390, height: 844 });
    assert(await wall.evaluate((el) => el.scrollWidth <= el.clientWidth + 1));
    await page.screenshot({ path: ".local/v55-mobile.png" });
    await click(wall, "返回总览");
    await wall.waitFor({ state: "hidden" });
    const sc = await enter(login, password, "command", 1100, 800);
    const one = sc.locator(".wall");
    await one.locator("article").first().waitFor();
    assert.equal(await one.locator("article").count(), 1);
    assert.equal(
      await one.locator("article").first().getAttribute("data-line"),
      "3",
    );
    await one.locator("article").first().click();
    await one.getByText("现场风险与提醒").waitFor();
    assert(!/停线与复产|设备效率|OEE/.test(await one.innerText()));
    await click(one, "关闭详情");
    await click(one, "退出登录");
    await one.waitFor({ state: "hidden" });
    assert.deepEqual(errors, []);
    console.log(
      "15线同屏、过滤、处置跳转、倒计时、复网、异人批准后自动刷新、移动端与受限账号通过",
    );
  } catch (e) {
    if (page) {
      await page.screenshot({ path: ".local/v55-fail.png" }).catch(() => {});
      console.log((await page.locator("body").innerText()).slice(-390));
    }
    throw e;
  } finally {
    await b.close();
  }
}
