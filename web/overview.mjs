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
async function login(login) {
  const page = await browser.newPage({
    viewport: { width: 1440, height: 980 },
  });
  page.setDefaultTimeout(9000);
  page.on("pageerror", (e) => errors.push(e.message));
  const res = await page.request.post(base + "/api/v1/login", {
    headers: { "X-Mes": "1" },
    data: { login },
  });
  assert.equal(res.status(), 200);
  await page.goto(base + "/#overview");
  await page.locator(".ov .metrics").waitFor();
  return page;
}
const btn = (area, name) => area.getByRole("button", { name, exact: true });
try {
  const p = await login("admin"),
    desk = p.locator(".ov"),
    dlg = desk.locator("dialog");
  const tab = (name) =>
    desk.locator(".switcher button").filter({ hasText: name }).click();
  const submit = async (decision) => {
    await dlg.getByLabel("操作说明").fill("复核产线数据");
    const res = p.waitForResponse((r) => r.url().includes("/actions/overview"));
    await btn(dlg, "确认" + decision).click();
    assert.equal((await res).status(), 200);
    await dlg.waitFor({ state: "hidden" });
  };
  assert.equal(await desk.locator(".metrics button").count(), 9);
  await desk.getByLabel("产线", { exact: true }).selectOption("1");
  await desk.locator(".metrics button").first().waitFor();
  await desk.locator(".metrics button").filter({ hasText: "设备停机" }).click();
  await desk.getByText("设备停机趋势", { exact: false }).waitFor();
  await desk.locator(".metrics button").first().click();
  await desk.locator(".bars button").nth(3).click();
  await desk.locator(".readout").getByText("1,320 箱").waitFor();
  await desk
    .locator(".metrics button")
    .filter({ hasText: "销售净额" })
    .getByText("19,200", { exact: false })
    .waitFor();
  await desk
    .locator(".metrics button")
    .filter({ hasText: "销售毛利" })
    .getByText("7,200", { exact: false })
    .waitFor();
  await desk
    .locator(".metrics button")
    .filter({ hasText: "毛利率" })
    .getByText("37.5", { exact: false })
    .waitFor();
  await p.screenshot({ path: ".local/v30-overview.png", fullPage: true });
  const file = p.waitForEvent("download");
  await btn(desk, "导出日报").click();
  await (await file).saveAs(".local/v30-overview.xlsx");
  await tab("预警跟进");
  const item = desk.locator("article").filter({ hasText: "设备停机" }).first();
  await btn(item, "认领").click();
  await submit("认领");
  await btn(item, "记录处理结果").waitFor();
  await p.screenshot({ path: ".local/v30-alert.png" });
  await btn(item, "记录处理结果").click();
  await submit("处理");
  await item.getByText("已处理").waitFor();
  await tab("预警规则");
  const rule = desk.locator("article").filter({ hasText: "确认产量" }).first();
  await btn(rule, "配置阈值").click();
  await dlg.getByLabel("预警阈值").fill("1200");
  await dlg.getByLabel("启用预警").check();
  await submit("配置");
  await rule.getByText("启用", { exact: true }).waitFor();
  await tab("操作记录");
  await desk.getByText("启用规则").first().waitFor();
  await p.setViewportSize({ width: 390, height: 844 });
  await tab("指标总览");
  await desk.locator(".metrics").waitFor();
  await desk.getByLabel("统计天数").selectOption("31");
  await desk.locator(".bars button").nth(30).waitFor();
  assert(
    await p.evaluate(() => document.documentElement.scrollWidth <= innerWidth),
  );
  await desk.getByLabel("统计天数").selectOption("7");
  await desk.locator(".metrics").waitFor();
  await p.screenshot({ path: ".local/v30-mobile.png", fullPage: true });
  await p.goto(base + "/#profit");
  await p.getByRole("link", { name: "查看产线趋势与预警" }).click();
  await desk.locator(".metrics").waitFor();
  const leader = await login("leader");
  assert.equal(await leader.locator(".ov .metrics button").count(), 6);
  const viewer = await login("viewer");
  await viewer.locator(".ov .switcher button").nth(2).click();
  await viewer.locator(".ov article").first().waitFor();
  assert.equal(await viewer.locator(".ov article button").count(), 0);
  assert.deepEqual(errors, []);
  console.log(
    "Overview UI passed: scope, trends, XLSX, claim, decision, rules, journal, 390px, financial visibility and viewer",
  );
} finally {
  await browser.close();
}
