import { chromium } from "./browser.mjs";
import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
const base = process.env.BASE;
assert.equal(base, "http://127.0.0.1:5281");
const browser = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
});
const errors = [];
const page = await browser.newPage({ viewport: { width: 1512, height: 1040 } }),
  leader = await browser.newPage({ viewport: { width: 1280, height: 960 } });
for (const p of [page, leader]) {
  p.setDefaultTimeout(7000);
  p.on("pageerror", (e) => errors.push(e.message));
  p.on("dialog", (d) => d.accept());
}
const api = async (p, path, data) => {
  const r = await p.request.fetch(base + "/api/v1/" + path, {
    method: data ? "POST" : "GET",
    headers: { "X-Mes": "1" },
    data,
  });
  assert.equal(r.status(), 200, await r.text());
  return r.json();
};
const root = page.locator(".auto-desk"),
  btn = (el, name) => el.getByRole("button", { name, exact: true }),
  act = (name) => btn(root, name).click();
const snap = (label) =>
  page.screenshot({ path: ".local/v47-" + label + ".png" });
try {
  await api(page, "login", { login: "admin" });
  await api(leader, "login", { login: "leader" });
  const code = "QA47",
    note = "浏览器自动化验收";
  const design = {
    title: "冷库温度巡检",
    menu: "冷库巡检",
    section: "生产管理",
    sort: 5,
    columns: 1,
    prefix: "LK",
    cycle: "连续",
    digits: 4,
    roles: ["leader"],
    link: "无",
    share: false,
    fields: [{ key: "temp", label: "冷库温度", kind: "数字", required: true }],
    rules: [],
  };
  await api(page, "extensions/design", {
    code,
    op: "save",
    revision: 0,
    design,
    note,
  });
  await api(page, "extensions/design", {
    code,
    op: "publish",
    revision: 1,
    note,
  });
  await api(page, "workflow", {
    id: randomUUID(),
    action: "publish",
    kind: "内部申请",
    note,
    enabled: true,
    revision: 0,
    branches: [
      {
        minimum: 0,
        steps: [
          { name: "主管复核", mode: "会签", minutes: 5, people: ["admin"] },
        ],
      },
    ],
  });
  await page.goto(base + "/#automation");
  await root.getByLabel("流程编码").fill("COLD47");
  await root.getByLabel("流程名称").fill("冷库温度异常跟进");
  await root.getByLabel("触发方式").selectOption("表单");
  await root.getByLabel("绑定表单").selectOption(code);
  await act("添加条件分支");
  await root.getByLabel("比较方式").selectOption("大于");
  await root.getByLabel("比较值").fill("-12");
  const yes = root.locator(".route47").first();
  await yes.locator(".approval47").click();
  await root.getByLabel("审批模板").selectOption("内部申请");
  await root.getByRole("checkbox", { name: "冷库温度" }).check();
  await yes.locator(".node47").last().click();
  await root.getByLabel("站内消息").fill("温度异常已复核，请跟进整改");
  await root.locator(".route47").last().locator(".node47").last().click();
  await root.getByLabel("站内消息").fill("本次温度已登记");
  await yes.locator(".approval47").click();
  assert((await root.locator(".graph47").boundingBox()).width > 460);
  await snap("designer");
  await act("模拟运行");
  await root.getByLabel("冷库温度").fill("-10");
  await act("验证路径");
  await root.getByText(/主分支 · 内部申请/).waitFor();
  await snap("test");
  await act("流程设计");
  await act("发布流程");
  await root.getByLabel("操作说明").fill(note);
  await act("确认发布流程");
  await root.getByText(/发布成功/).waitFor();
  const record = await api(leader, "extensions/submit", {
    id: randomUUID(),
    version: 1,
    code,
    values: { temp: "-10" },
  });
  assert(record.ticket);
  await page.goto(base + "/#workflow");
  const workflow = page.locator(".flowdesk"),
    item = workflow.locator("article").filter({ hasText: record.number });
  await item.getByText(/冷库温度\s+-10/).waitFor();
  await snap("approval");
  await btn(item, "同意").click();
  const modal = workflow.locator("dialog:modal");
  await modal.getByLabel("办理说明").fill(note);
  await btn(modal, "确认同意").click();
  await modal.waitFor({ state: "hidden" });
  for (let i = 0; i < 40; i++) {
    if (
      (await api(leader, "messages?category=automation")).items.some(
        (x) => x.code === code + "/" + record.number,
      )
    )
      break;
    await page.waitForTimeout(250);
  }
  await leader.goto(base + "/#home");
  await btn(leader, "消息与待办").click();
  await leader.getByLabel("消息来源").selectOption("automation");
  const msg = leader
    .locator(".message-center article")
    .filter({ hasText: record.number })
    .filter({ hasText: "自动化通知" });
  await btn(msg, "查看单据").click();
  await leader
    .locator(".ext summary")
    .filter({ hasText: record.number })
    .waitFor();
  await page.goto(base + "/#automation");
  await act("执行日志");
  await root.locator("summary").filter({ hasText: record.number }).click();
  await root
    .getByText(/已通知发起人/)
    .first()
    .waitFor();
  await snap("run");
  await page.setViewportSize({ width: 390, height: 844 });
  await page.waitForTimeout(220);
  assert(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth + 1,
    ),
  );
  await snap("mobile");
  assert.deepEqual(errors, []);
  console.log(
    "Automation browser passed: branching, trial, template, approval, inbox navigation, ledger, log and 390px",
  );
} catch (e) {
  await snap("error");
  console.log(errors, (await page.locator("body").innerText()).slice(-700));
  throw e;
} finally {
  await browser.close();
}
