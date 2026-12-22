import { chromium } from "./browser.mjs";
import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
import { readFileSync } from "node:fs";
import { execFileSync } from "node:child_process";
import { setTimeout as pause } from "node:timers/promises";

const base = process.env.BASE;
assert.equal(base, "http://127.0.0.1:5387");
const log = process.argv[2];
assert(log.startsWith(process.cwd() + "/.local/evidence-"));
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
  staff = client(admin.terminal);
await admin.login("admin");
const save = async (kind, body, status = 200) =>
  admin.api("security", { kind, note: "5.2.2 专项验证", ...body }, status);
const read = async () => (await admin.api("security")).data;
const unitCfg = { name: "一车间", lines: [15], zones: ["原料库"] };
const unit = (await save("unit", unitCfg)).id;
const post = (await save("post", { name: "车间生产主管", supervisor: true }))
  .id;
const cfg = {
  name: "一车间核账",
  enabled: true,
  template: "leader",
  menus: ["orders", "feed"],
  actions: ["feed", "reserve", "reconcile", "confirm"],
};
const role = (await save("role", cfg)).id;
const login = "supervisor.demo";
const member = {
  unit,
  post,
  login,
  password: "Change!" + randomUUID(),
  fullName: "王明",
  enabled: true,
  emergency: true,
  assignments: [{ role }],
};
await save("member", member);
await staff.login(login, member.password);
const note = "实物复核";
const state = () => admin.state();
await admin.act("product", {
  code: "TS",
  name: "测试配方",
  bom: "RM01",
  rates: "0.1",
  mode: "数量",
  limit: 10,
  strict: true,
});
const line = 15;
await admin.act("configure", {
  line,
  minutes: 30,
  report: "线长确认",
  allocation: "指定设备",
  interval: 30,
  printing: "报工打印",
  printer: "包装区 01",
  backup: "包装区 02",
  failure: "暂停装箱",
  stations: "投料=D01,D02",
});
const { wo } = await admin.act("order", { line, product: "TS", qty: 15 });
const { batch } = await admin.act("start", { wo });
import { photo } from "../tests/inspection-photo.mjs";
import { createHash } from "node:crypto";
const jpg = Buffer.from(photo, "base64");
const progressive = readFileSync("tests/fixtures/progressive.jpg");
const fake = Buffer.from([255, 216, 255, ...Array(164).fill(0), 255, 217]);
const cut = Buffer.concat([
  jpg.subarray(0, jpg.length - 80),
  Buffer.from([255, 217]),
]);
const high = Buffer.from(jpg);
const frame = high.indexOf(Buffer.from([255, 192]));
assert(frame > 0);
high.writeUInt16BE(5000, frame + 5);
const large = Buffer.from(jpg);
large.writeUInt16BE(3000, frame + 5);
large.writeUInt16BE(3000, frame + 7);
const original = { batch, kind: "清场", passed: true };
const count = () =>
  sql("select count(*) from inspections where batch='" + batch + "'");
assert.match(batch, /^[A-Za-z0-9-]+$/);
for (const file of [
  fake,
  jpg.subarray(0, -1),
  cut,
  high,
  large,
  Buffer.concat([jpg, jpg]),
  Buffer.alloc(2_250_001),
]) {
  await admin.act(
    "inspect",
    { ...original, photo: file.toString("base64") },
    422,
  );
}
await admin.act("inspect", { ...original, photo: "notbase64" }, 422);
assert.equal(count(), "0");
await admin.act(
  "inspect",
  { ...original, kind: "首袋喷码", photo: fake.toString("base64") },
  422,
);
await admin.act(
  "inspect",
  { ...original, kind: "终检", photo: fake.toString("base64") },
  422,
);
const issue = (
  await admin.act("inspect", {
    ...original,
    passed: false,
    photo,
    note: "清场异常",
  })
).id;
await admin.act("remedy", { batch, issue, note: "重新清场" });
const recheck = {
  ...original,
  issue,
  photo: cut.toString("base64"),
  id: randomUUID(),
};
await admin.act("recheck", recheck, 422);
assert.equal(count(), "1");
const verified = { ...recheck, photo: progressive.toString("base64") };
const ok = await admin.act("recheck", verified);
assert.deepEqual(await admin.act("recheck", verified), ok);
const label = (
  await admin.act("inspect", { ...original, kind: "首袋喷码", photo })
).id;
assert.equal(count(), "3");
for (const [id, file] of [
  [ok.id, progressive],
  [label, jpg],
]) {
  const row = (await admin.state()).checks.find((c) => c.id === id);
  assert.deepEqual(row.details.photoEvidence, {
    width: 128,
    height: 96,
    bytes: file.length,
    sha256: createHash("sha256").update(file).digest("hex"),
  });
  const res = await fetch(base + "/api/v1/photos/" + id, {
    headers: { Cookie: [...admin.cookies.values()].join("; ") },
  });
  assert.equal(res.status, 200);
  assert.deepEqual(Buffer.from(await res.arrayBuffer()), file);
}
for (const text of [
  "update inspections set photo=null where id='" + label + "'",
  "delete from inspections where id='" + label + "'",
])
  assert.throws(() => sql(text));
console.log(
  "R05 标准和渐进 JPEG、异常复验、损坏及超限拒绝、证据回读和防改通过",
);
const lot = "FIX08",
  item = { batch, lot, qty: 1 },
  target = "D01";
await admin.act("receive", {
  material: "RM01",
  lot,
  qty: 9,
  made: (await state()).today,
  supplier: "纠错验证",
});
await admin.act("issue", { ...item, qty: 1, target });
const grant = (await admin.act("reserve", item)).id;
const see = async (user) =>
  (await user.state()).grants?.find((g) => g.id === grant);
assert.equal((await see(staff)).qty, 1);
const windowPath = "state?compact=1&rows=1&batchQ=NOARCHIVE";
const baseWindow = await staff.api(windowPath);
assert.equal(baseWindow.batchPage.count, 0);
assert(baseWindow.batches.some((b) => b.code === batch));
assert(baseWindow.grants.some((g) => g.id === grant));
const sinceWindow = { "X-Mes-Since": baseWindow.cursor };
const idleWindow = await staff.api(windowPath, undefined, 200, sinceWindow);
assert(idleWindow.partial && idleWindow.cursor === baseWindow.cursor);

await pause(35);
await admin.act("sync", { ...item, grant, occurred: new Date().toISOString() });
assert.equal((await see(staff)).qty, 0);
const exhausted = await staff.api(windowPath, undefined, 200, sinceWindow);
assert(
  exhausted.partial &&
    exhausted.delta.grants.some((g) => g.id === grant && g.qty === 0),
);
await admin.act("hold", { batch, grant, occurred: new Date().toISOString() });
assert.equal((await see(staff)).blocked, true);
assert.equal((await see(admin)).blocked, true);
const review = { batch, grant, qty: 0, note };
const local = {
  batch,
  lot,
  device: "D01",
  user: "admin",
  grant,
  terminal: admin.terminal,
  qty: 1,
  id: randomUUID(),
  occurred: new Date().toISOString(),
};
const closed = (user, expected = 200, data = [local]) =>
  user.api("offline/closed", { records: data }, expected);
assert.deepEqual((await closed(staff)).closed, []);
const others = [];
for (const [suffix, lines, zones, supervisor, emergency] of [
  ["line", [14], ["原料库"], true, true],
  ["zone", [15], ["冷库"], true, true],
  ["ordinary", [15], ["原料库"], false, false],
  ["disabled", [15], ["原料库"], true, false],
]) {
  const u = (await save("unit", { name: "组" + suffix, lines, zones })).id;
  const position = supervisor
    ? post
    : (await save("post", { name: "普通生产员", supervisor: false })).id;
  const name = "user." + suffix;
  await save("member", {
    ...member,
    login: name,
    fullName: "成员" + suffix,
    emergency,
    post: position,
    unit: u,
  });
  const user = client(admin.terminal);
  await user.login(name, member.password);
  assert(!(await see(user)));
  const limited = await user.api(windowPath, undefined, 200, sinceWindow);
  assert(!limited.partial && !limited.grants?.some((g) => g.id === grant));
  if (suffix === "line")
    assert(!limited.batches?.some((b) => b.code === batch));
  await user.act("reconcile", { ...review, lot: "L-RM01" }, 403);
  others.push({ user, emergency });
}
const delegate = client();
await delegate.login(login, member.password);
let browser;
try {
  if (process.env.BROWSER_TEST === "1") {
    browser = await chromium.launch({
      executablePath:
        process.env.CHROME ||
        "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
    });
    const page = await browser.newPage({
      viewport: { width: 1366, height: 870 },
    });
    page.setDefaultTimeout(12000);
    const errors = [];
    page.on("pageerror", (err) => errors.push(err.message));
    assert.equal(
      (
        await page.request.post(base + "/api/v1/login", {
          headers: { "X-Mes": "1" },
          data: { login, password: member.password },
        })
      ).status(),
      200,
    );
    await page.addInitScript(
      (id) => localStorage.setItem("terminal", id),
      admin.terminal,
    );
    await page.goto(base + "/#feed");
    const panel = page.locator(".grant-review");
    await panel.getByText("未结 0 件").waitFor();
    assert.match(await panel.innerText(), /D01.*FIX08/);
    assert.match(await panel.innerText(), /已停用/);
    await page.screenshot({ path: ".local/v522-supervisor.png" });
    await page.setViewportSize({ width: 390, height: 844 });
    await panel.scrollIntoViewIfNeeded();
    assert(
      await page.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth + 1,
      ),
    );
    await panel.getByRole("button", { name: "离线核账" }).click();
    const dialog = page.locator(".dialog");
    await dialog.locator("[name=note]").fill(note);
    await dialog.locator(".primary").click();
    await dialog.waitFor({ state: "hidden" });
    await panel.waitFor({ state: "hidden" });
    const invalid = { ...local, id: randomUUID(), grant: randomUUID() };
    const queue = async (entries) =>
      page.evaluate(async (entries) => {
        const request = (r) =>
          new Promise((resolve, reject) => {
            r.onsuccess = () => resolve(r.result);
            r.onerror = () => reject(r.error);
          });
        const db = await request(indexedDB.open("hegu-v1"));
        const tx = db.transaction("queue", "readwrite");
        const store = tx.objectStore("queue");
        for (const e of entries) await request(store.put(e));
        const result = await request(store.getAllKeys());
        db.close();
        return result;
      }, entries);
    await queue([local, invalid]);
    await page.reload();
    const clear = page.getByRole("button", { name: "清理已核账记录" });
    page.once("dialog", (d) => d.accept());
    const saved = page.waitForEvent("download");
    await clear.click();
    await saved;
    await page
      .getByText(/1 笔本地记录/)
      .first()
      .waitFor();
    assert.deepEqual(await queue([]), [invalid.id]);
    assert.deepEqual(errors, []);
    console.log("R04 桌面及手机可见、核账、导出和选择性清理通过");
  } else await staff.act("reconcile", review);
} finally {
  await browser?.close();
}
assert(!(await see(admin)));
assert.deepEqual(
  (
    await closed(staff, 200, [
      local,
      { ...local, lot: "OTHER" },
      { ...local, grant: randomUUID() },
    ])
  ).closed,
  [0],
);
assert.deepEqual((await closed(delegate)).closed, []);
for (const { user, emergency } of others) {
  if (emergency) assert.deepEqual((await closed(user)).closed, []);
  else await closed(user, 403);
}
await save("role", {
  ...cfg,
  id: role,
  revision: 1,
  actions: ["feed", "reserve", "confirm"],
});
await closed(staff, 401);
await staff.login(login, member.password);
await closed(staff, 403);
assert(!(await staff.state()).access.actions.includes("reconcile"));
console.log(
  "R04 授权、跨线跨仓、非主管、无应急权、异机、撤权和核账验证通过，合计 HTTP 检查",
  checks,
);
