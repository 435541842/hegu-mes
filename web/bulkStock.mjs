import { chromium } from "./browser.mjs";

import assert from "node:assert/strict";
const base = process.env.BASE;
assert.equal(base, "http://127.0.0.1:5281");
const browser = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
});
const p = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
try {
  p.setDefaultTimeout(12000);
  const errors = [];
  p.on("pageerror", (error) => errors.push(error.message));
  assert.equal(
    (
      await p.request.post(base + "/api/v1/login", {
        headers: { "X-Mes": "1" },
        data: { login: "admin" },
      })
    ).status(),
    200,
  );
  const button = (name) => p.getByRole("button", { name, exact: true });
  await p.goto(base + "/#process");
  await button("路线管理").waitFor();
  const fits = async () =>
    assert(
      await p.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth,
      ),
    );
  await button("料体库存").click();
  await p.getByLabel("查询料体").fill("DRUM-81");
  await button("查询").click();
  const record = p.locator(".stock81 .record").filter({ hasText: "V80" });
  await record.click();
  const box = await record.boundingBox();
  assert(box && box.x > 0 && box.width > 100);
  assert.notEqual(
    await p.locator(".sources81").evaluate((e) => getComputedStyle(e).position),
    "fixed",
  );
  await p.getByText("平衡差额", { exact: true }).waitFor();
  assert.match(await p.locator(".detail81").innerText(), /批准延期/);
  await fits();
  await p.screenshot({ path: ".local/bulk-stock.png" });
  await p.setViewportSize({ width: 390, height: 844 });
  await fits();
  await button("查询").click();
  await record.click();
  await p.getByText("平衡差额", { exact: true }).waitFor();
  await fits();
  assert.match(await p.locator(".detail81").innerText(), /批准延期/);
  await p.screenshot({ path: ".local/bulk-stock-mobile.png" });
  assert.deepEqual(errors, []);
  console.log("料体容器查询、平衡差额和延期记录在电脑与手持尺寸下通过");
} catch (e) {
  console.log(
    await p
      .locator(".process")
      .innerText({ timeout: 1000 })
      .catch(() => p.locator("body").innerText()),
  );
  throw e;
} finally {
  await browser.close();
}
