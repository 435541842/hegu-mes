import { chromium } from "./browser.mjs";
import assert from "node:assert/strict";
const base = process.env.BASE;
assert.equal(base, "http://127.0.0.1:5281");
const browser = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
});
const errors = [];
async function staff(login, path) {
  const page = await browser.newPage({
    viewport: { width: 1440, height: 940 },
  });
  page.setDefaultTimeout(7000);
  page.on("pageerror", (e) => errors.push(e.message));
  const res = await page.request.post(base + "/api/v1/login", {
    headers: { "X-Mes": "1" },
    data: { login },
  });
  assert.equal(res.status(), 200);
  // Direct links can mount before the workspace has received its factory date.
  await page.route("**/api/v1/state*", async (route) => {
    await new Promise((resolve) => setTimeout(resolve, 250));
    await route.continue();
  }, { times: 1 });
  await page.goto(base + "/#" + path);
  return page;
}
const button = (page, name) => page.getByRole("button", { name, exact: true });
async function save(page, action, name) {
  const dlg = page.locator("dialog:modal");
  const response = page.waitForResponse((r) =>
    r.url().endsWith("/actions/" + action),
  );
  await button(dlg, name).click();
  const r = await response;
  assert.equal(r.status(), 200, (await r.text()).slice(0, 150));
  await dlg.waitFor({ state: "hidden" });
  return (await r.json()).data;
}

try {
  const page = await staff("admin", "hr"),
    desk = page.locator(".workforce"),
    dlg = desk.locator("dialog");
  const tab = (name) => button(desk.locator(".switcher"), name).click();
  const roster = page.waitForResponse((r) => r.url().includes("/hr?section=roster"));
  await tab("排班考勤");
  const initial = await roster;
  assert.equal(initial.status(), 200);
  assert.match(initial.url(), /from=\d{4}-\d{2}-\d{2}&to=\d{4}-\d{2}-\d{2}/);
  await tab("员工档案");
  const { today } = await (
    await page.request.get(base + "/api/v1/hr?section=people", {
      headers: { "X-Mes": "1" },
    })
  ).json();
  const day = (n) =>
    new Date(Date.parse(today) + n * 86400000).toISOString().slice(0, 10);
  const period = async (n, action = "查询") => {
    await desk.getByLabel("开始日").fill(day(n));
    await desk.getByLabel("结束日").fill(day(n));
    await button(desk, action).click();
  };
  const submit = async (k) => {
    await dlg.getByLabel("操作原因").fill("测试复核");
    await save(page, k, "确认提交");
  };
  await button(desk, "新增员工").click();
  await dlg.getByLabel("员工工号").fill("E31");
  await dlg.getByLabel("员工姓名").fill("方小米");
  await dlg.getByLabel("所属部门").selectOption({ label: "烘焙一部" });
  await dlg.getByLabel("岗位名称").fill("包装员");
  await dlg.getByLabel("入职日期").fill(day(-30));
  await submit("hrEmployee");
  const card = desk.locator("article").filter({ hasText: "方小米" });
  await button(card, "认定技能").click();
  await dlg.getByLabel("产线").selectOption("11");
  await dlg.getByLabel("工位").selectOption("包装岗");
  await dlg.getByLabel("认定依据").fill("岗位培训 31");
  await dlg.getByLabel("有效期起").fill(day(-10));
  await dlg.getByLabel("有效期至").fill(day(120));
  await submit("hrSkill");
  await button(card, "安排班次").click();
  await dlg.getByLabel("生产日").fill(day(-5));
  await dlg.getByLabel("班组名称").fill("二组");
  await submit("hrRoster");
  await button(card, "登记考勤").click();
  await dlg.getByLabel("实际离岗").fill(day(-5) + "T17:00");
  await dlg.getByLabel("休息分钟").fill("60");
  await submit("hrTime");
  await card.getByText(/480 分钟/).waitFor();
  await tab("技能矩阵");
  await desk.getByText(/岗位培训 31/).waitFor();
  await page.locator(".toast").waitFor({ state: "hidden" });
  await page.screenshot({ path: ".local/v29-skills.png" });
  await page.goto(base + "/#performance");
  await period(-3);
  await desk.getByText("90%", { exact: true }).waitFor();
  await page.setViewportSize({ width: 390, height: 844 });
  assert(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth,
    ),
  );
  await page.locator(".toast").waitFor({ state: "hidden" });
  await page.screenshot({ path: ".local/v29-mobile.png" });
  await page.setViewportSize({ width: 1440, height: 940 });
  await page.goto(base + "/#payroll");
  await button(card, "设置单价").click();
  await dlg.getByLabel("生效日").fill(day(-10));
  await dlg.getByLabel("时薪").fill("23");
  await submit("hrRate");
  await card.getByText(/时薪 23/).waitFor();
  await tab("工资试算");
  await period(-5, "重新试算");
  await button(desk, "确认核算").click();
  await dlg.getByRole("checkbox").check();
  await submit("hrClose");
  await desk.getByText(/已确认 · V1/).waitFor();
  await tab("已确认工资单");
  await button(
    desk.locator("article").filter({ hasText: day(-3) }),
    "查看工资单",
  ).click();
  await desk.getByText("¥350.00", { exact: true }).waitFor();
  await page.locator(".toast").waitFor({ state: "hidden" });
  await page.screenshot({ path: ".local/v29-wages.png" });
  await button(desk, "导出工资单").click();
  await dlg.getByLabel("操作原因").fill("核对单价");
  const dl = page.waitForEvent("download");
  await save(page, "hrExport", "确认导出");
  await (await dl).saveAs(".local/v29-wages.xlsx");
  const leader = await staff("leader", "hr");
  await leader.locator(".workforce article").first().waitFor();
  assert.equal(await button(leader, "新增员工").count(), 0);
  assert.equal(
    await leader.locator("nav button").filter({ hasText: "工资核算" }).count(),
    0,
  );
  assert.deepEqual(errors, []);
  console.log(
    "HR UI passed: staff, skill, shift, time, KPI, calculation, confirmation, XLSX, restricted supervisor and mobile",
  );
} finally {
  await browser.close();
}
