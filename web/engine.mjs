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
  await p.getByLabel("批次号", { exact: true }).fill("FIN80");
  await button("查询批次").click();
  await p.locator(".bulk .bad").getByText("隔离").waitFor();
  assert.match(await p.locator(".bulk").innerText(), /V80/);
  await fits();
  await p.setViewportSize({ width: 390, height: 844 });
  await fits();
  await button("路线管理").click();
  await p
    .getByRole("combobox", { name: "产线", exact: true })
    .selectOption("12");
  await p
    .getByRole("combobox", { name: "产品", exact: true })
    .selectOption("C80");
  await p.getByLabel("目标行业").selectOption("cosmetics");
  await p.getByLabel("行业审批说明").fill("重新启用演练");
  await button("提交行业方案").click();
  await button("撤销行业方案").waitFor();
  await fits();

  assert.deepEqual(errors, []);
  console.log("行业审批、手持查询与跟踪异常状态通过");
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
