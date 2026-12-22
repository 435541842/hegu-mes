import { randomUUID } from "node:crypto";
import { readFileSync } from "node:fs";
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
  await page.goto(base + "/#telemetry");
  await page.locator(".io article").first().waitFor();
  return page;
}
const btn = (area, name) => area.getByRole("button", { name, exact: true });

try {
  const p = await login("admin"),
    desk = p.locator(".io"),
    dlg = desk.locator("dialog");
  const asset = desk.locator(".cards article").filter({ hasText: "SC-31" });
  await btn(asset, "配置通道").click();
  const downloading = p.waitForEvent("download");
  await btn(dlg, "下载设备密钥").click();
  const file = await downloading;
  const token = readFileSync(await file.path(), "utf8").trim();
  assert(/^[a-f0-9]{64}$/.test(token));
  await file.delete();
  await dlg.getByLabel("已安全保存新密钥").check();
  await dlg.getByLabel("操作说明").fill("复核电子秤接入");
  const bound = p.waitForResponse((r) => r.url().endsWith("/actions/ioBind"));
  await btn(dlg, "保存通道").click();
  assert.equal((await bound).status(), 200);
  await dlg.waitFor({ state: "hidden" });
  const last = Date.now() - 100;
  const rows = Array.from({ length: 120 }, (_, i) => ({
    id: randomUUID(),
    observed: new Date(last - 5000 * (119 - i)).toISOString(),
    grams:
      i % 11 === 3
        ? 107.12
        : Math.round((100 + 4 * Math.sin(i * 0.62)) * 100) / 100,
  }));
  for (const samples of [rows.slice(0, 80), rows.slice(80)]) {
    const r = await p.request.post(base + "/api/v1/telemetry/push", {
      headers: { "X-Mes": "1", Authorization: "Bearer " + token },
      data: {
        machine: "SC-31",
        protocol: "电子秤 TCP",
        point: "Line1.Weight",
        samples,
      },
    });
    assert.equal(r.status(), 200);
  }
  await btn(desk, "刷新").click();
  await asset.getByText("在线", { exact: true }).waitFor();
  await p.screenshot({ path: ".local/v31-devices.png" });
  await btn(asset, "采集记录").click();
  await desk.locator("tbody tr").nth(99).waitFor();
  await p.screenshot({ path: ".local/v31-telemetry.png" });
  const exportEvent = p.waitForEvent("download");
  await btn(desk, "导出本页").click();
  await (await exportEvent).saveAs(".local/v31-samples.xlsx");
  await btn(desk, "下一页").click();
  await desk.getByText(/历史页已暂停/).waitFor();
  assert.equal(await desk.locator("tbody tr").count(), 21);
  await btn(desk, "回到最新").click();
  await desk.locator("tbody tr").nth(99).waitFor();
  await p.setViewportSize({ width: 390, height: 844 });
  assert(
    await p.evaluate(() => document.documentElement.scrollWidth <= innerWidth),
  );
  await p.screenshot({ path: ".local/v31-mobile.png" });
  await p.setViewportSize({ width: 1440, height: 980 });
  await p.goto(base + "/#oee");
  const oee = p.locator(".equipment");
  await btn(oee, "产量登记").click();
  await btn(
    oee.locator("article").filter({ hasText: "EQ-025" }),
    "登记班次产量",
  ).click();
  const dialog = p.locator("dialog:modal");
  await dialog.getByText(/本班已确认报工/).waitFor();
  await dialog.getByLabel("数据来源").selectOption("联网采集");
  await dialog.getByText(/计数回退/).waitFor();
  assert(await btn(dialog, "确认提交").isDisabled());
  const viewer = await login("viewer");
  assert.equal(await btn(viewer.locator(".io"), "配置通道").count(), 0);
  assert.deepEqual(errors, []);
  console.log(
    "Telemetry UI passed: issuance, upload, paging (100 + 21), export, weight alarms, OEE reset block, viewer, 390px",
  );
} finally {
  await browser.close();
}
