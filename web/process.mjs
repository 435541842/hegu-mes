import { chromium } from "./browser.mjs";
import { readFileSync } from "node:fs";
import assert from "node:assert/strict";
const base = process.env.BASE;
assert.equal(base, "http://127.0.0.1:5281");
const { batch, next } = JSON.parse(readFileSync(".local/process-fixture.json"));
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
  await p.getByLabel("批次号", { exact: true }).fill(batch);
  await button("查询批次").click();
  await p.getByText("工序履历 · 11").waitFor();
  await p.getByText("温度 20.000001 ℃", { exact: false }).first().waitFor();
  await p.getByRole("button", { name: new RegExp(next) }).click();
  const move = async (label, note) => {
    await p.getByLabel("操作说明", { exact: true }).fill(note);
    await button(label).click();
  };
  await move("开始工序", "清场后开始混合");
  await p.getByLabel("温度实测值").fill("21");
  await move("登记参数", "记录实测温度");
  await p.getByText(/存在超限参数/).waitFor();
  assert.equal(await button("完成工序").count(), 0);
  assert((await p.locator('.route-detail').boundingBox()).width > 500);
  await p.screenshot({ path: ".local/process.png" });
  await p.setViewportSize({ width: 390, height: 844 });
  const fits = async () =>
    assert(
      await p.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth,
      ),
    );
  await fits();
  await p.getByLabel("温度实测值").fill("15");
  await move("提交复测", "调整后参数合格");
  await p.getByText(/复测已合格/).waitFor();
  assert.equal(await button("复核通过").count(), 0);
  await button("路线管理").click();
  await p.getByRole("combobox", { name: "产线",exact: true }).selectOption("12");
  await p.getByRole("combobox", { name: "产品",exact: true }).selectOption("R78");
  await p.getByLabel("路线名称").fill("新版试点路线");
  await button("+ 添加工序").click();
  assert.equal(await button("移除工序").count(), 3);
  await button("移除工序").last().click();
  await fits();
  await p.getByLabel("变更或审批说明").fill("发起新版验证");
  await button("提交新版本").click();
  await button("撤销申请").waitFor();
  await fits();
  assert.deepEqual(errors, []);
  console.log("工艺路线桌面与手持验收通过");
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
