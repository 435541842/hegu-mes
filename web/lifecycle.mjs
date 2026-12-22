import { chromium } from "./browser.mjs";
import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
import { readFileSync } from "node:fs";
import { execFileSync } from "node:child_process";
import { setTimeout as pause } from "node:timers/promises";

const base = process.env.BASE;
assert.equal(base, "http://127.0.0.1:5389");
const log = process.argv[2];
assert(log.startsWith(process.cwd() + "/.local/lifecycle-"));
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
const scan = () => admin.api("operations/alerts/scan", {});
const messages = (filter = "") =>
  admin.api("messages?category=operations" + filter);
const inbox = async () =>
  (await messages()).items.filter((x) => x.title.includes("冻结授权"));
const mark = (tokens, seen = true, status = 200) =>
  admin.api("messages/read", { tokens, seen }, status);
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
async function waitFor(n) {
  for (let i = 0; i < 60; i++) {
    const list = await inbox();
    if (list.length >= n) return list;
    await pause(250);
  }
  throw Error(JSON.stringify(await messages()));
}
async function hold(id) {
  await admin.act("hold", {
    batch,
    grant: id,
    occurred: new Date().toISOString(),
  });
  await scan();
}
await hold(grant);
const [first] = await waitFor(1);
assert(first.urgent && !first.seen);
await mark([first.token]);
assert((await inbox())[0].seen);
await admin.act("reconcile", {
  batch,
  grant,
  qty: 0,
  note: "停用实物清点完成",
});
await scan();
const recovered = await waitFor(2);
const original = recovered.find((x) => x.detail === first.detail);
console.log(
  "恢复后原通知",
  original.detail,
  "seen=",
  original.seen,
  "token相同",
  first.token === original.token,
);
assert(original.seen && !original.urgent && first.token === original.token);
const recovery = recovered.find((x) => x.token !== first.token);
assert(!recovery.seen && !recovery.urgent);
assert(
  !(await messages("&filter=unread")).items.some(
    (x) => x.token === first.token,
  ),
);
assert(
  !(await messages("&filter=urgent")).items.some((x) => x.code === first.code),
);
await viewer.api("messages/read", { tokens: [first.token], seen: true }, 409);
await mark([first.token, "f".repeat(64)], false, 409);
assert((await inbox()).find((x) => x.token === first.token).seen);
// Recreate both historical hashes, including a user who read the same alert twice.
const old =
  sql(`select encode(sha256(convert_to(jsonb_build_array('operations',a.id::text,'运维告警 · '||a.title,n.id::text,b.flag)::text,'UTF8')),'hex')
  from notify_queue n join ops_alerts a on a.id=n.alert cross join (values(true),(false)) b(flag)
  where n.alert=${Number(first.code)} and n.stage=0 and n.event=1 and n.target='@admin' order by b.flag desc`).split(
    "\n",
  );
assert.equal(old.length, 2);
await mark([first.token], false);
for (const token of old) {
  assert.match(token, /^[a-f0-9]{64}$/);
  sql(
    `insert into message_receipts(login,simulated,token) values ('admin',true,'${token}')`,
  );
  assert((await inbox()).find((x) => x.token === first.token).seen);
}
assert.equal((await inbox()).length, 2);
await mark([first.token, old[0]], false, 409);
await mark([old[1]], false);
assert((await inbox()).every((x) => !x.seen));
await mark([old[0]]);
await mark([first.token]);
assert.equal((await inbox()).filter((x) => x.seen).length, 1);
await mark([recovery.token]);
const next = (await admin.act("reserve", item)).id;
await hold(next);
const again = await waitFor(3);
assert.equal(again.filter((x) => x.seen).length, 2);
assert(again.every((x) => x.urgent));
const repeat = again.find((x) => !x.seen);
assert(repeat.detail.includes("再次触发"));
assert.equal(new Set(again.map((x) => x.token)).size, 3);
await mark([repeat.token]);
sql(
  `update notify_queue set next_at=now(),due=now() where alert=${Number(first.code)} and stage=1 and state='待发送'`,
);
const escalated = await waitFor(4);
assert.equal(escalated.filter((x) => !x.seen).length, 1);
assert.equal(new Set(escalated.map((x) => x.token)).size, 4);
const before = await messages();
await mark(escalated.map((x) => x.token));
assert.equal((await messages()).unread, before.unread - 1);
await mark([repeat.token], false);
assert.deepEqual(
  (await inbox()).filter((x) => !x.seen).map((x) => x.token),
  [repeat.token],
);
console.log(
  "R07 历史两种凭证、重复标记、取消已读、失效批量、权限、复发、升级和计数通过",
  checks,
);
if (process.env.BROWSER_TEST === "1") {
  const browser = await chromium.launch({
    headless: true,
    executablePath:
      process.env.CHROME ||
      "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
  });
  try {
    const page = await browser.newPage({
      viewport: { width: 1366, height: 900 },
    });
    page.setDefaultTimeout(12000);
    await page.goto(base);
    await page.getByRole("button", { name: "消息与待办", exact: true }).click();
    await page.getByLabel("消息来源").selectOption("operations");
    const rows = page
      .locator(".msg-list article")
      .filter({ hasText: "冻结授权" });
    await rows.nth(3).waitFor();
    const row = rows.filter({ hasText: repeat.detail });
    await row.getByText("标为已读").click();
    await row.getByText("标为未读").waitFor();
    await admin.act("reconcile", {
      batch,
      grant: next,
      qty: 0,
      note: "复发授权核实实物",
    });
    await scan();
    await waitFor(5);
    await page.getByLabel("刷新消息").click();
    await rows.nth(4).waitFor();
    assert.equal(await rows.locator("em").count(), 0);
    assert.equal(await rows.getByText("标为已读", { exact: true }).count(), 1);
    await page.screenshot({ path: ".local/v524-receipts.png" });
    await page.setViewportSize({ width: 390, height: 844 });
    await row.getByText("标为未读").click();
    await row.getByText("标为已读").waitFor();
    assert.equal((await inbox()).filter((x) => !x.seen).length, 2);
    await page.screenshot({ path: ".local/v524-mobile.png" });
    console.log("Chrome 桌面与 390px 复发、处理、刷新和标记验证通过");
  } finally {
    await browser.close();
  }
}
