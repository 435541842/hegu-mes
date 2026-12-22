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
  const page = await staff("admin", "aps"),
    desk = page.locator(".aps"),
    dlg = desk.locator("dialog");
  const tab = (name) => button(desk.locator(".switcher"), name).click();
  await desk.getByText("产线甘特图").waitFor();
  await desk.locator(".options button").nth(2).click();
  const select = desk.getByLabel("紧急插单");
  await select.selectOption({ index: 1 });
  await desk.getByText("产线甘特图").waitFor();
  await desk.locator(".options button").nth(1).click();
  await desk.locator(".track button").first().click();
  await desk.locator(".entry.active").first().waitFor();
  assert.equal(await desk.locator(".track").count(), 2);
  assert.ok(
    await desk
      .locator(".track i")
      .first()
      .evaluate((el) => el.offsetHeight > 0 && el.offsetWidth > 0),
  );
  await page.screenshot({ path: ".local/v28-chart.png" });
  await page.setViewportSize({ width: 390, height: 844 });
  assert(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth,
    ),
  );
  await page.screenshot({ path: ".local/v28-mobile.png" });
  await button(desk, "发布排程").click();
  await dlg.getByRole("checkbox").check();
  await dlg.getByLabel("操作原因").fill("紧急插单");
  await save(page, "apsPublish", "确认发布");
  await button(desk, "回看方案").first().click();
  await desk.getByText(/已发布 V3/).waitFor();
  await button(desk, "返回模拟").click();
  await desk.getByText("产线甘特图").waitFor();
  await tab("产线资源");
  await button(
    desk.locator("article").filter({ hasText: "11 号线" }),
    "配置资源",
  ).click();
  await dlg.getByLabel("最低人数").fill("4");
  await dlg.getByLabel("操作原因").fill("调整班组配置");
  assert(await dlg.evaluate((el) => el.scrollWidth <= el.clientWidth));
  await page.setViewportSize({ width: 1440, height: 940 });
  await page.screenshot({ path: ".local/v28-resources.png" });
  await save(page, "apsLine", "保存资源");
  await desk.getByText(/需 4 人/).waitFor();
  const viewer = await staff("viewer", "aps");
  await viewer.getByText("产线甘特图").waitFor();
  assert.equal(await button(viewer, "发布排程").count(), 0);
  assert.deepEqual(errors, []);
  console.log(
    "APS UI passed: 3 scenarios, rush, Gantt, publish, history, crew, viewer, 390px",
  );
} finally {
  await browser.close();
}
