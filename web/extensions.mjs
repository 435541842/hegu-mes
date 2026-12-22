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
const page = await browser.newPage({ viewport: { width: 1512, height: 1070 } });
page.setDefaultTimeout(7000);
page.on("pageerror", (e) => errors.push(e.message));
page.on("dialog", (d) => d.accept());
const root = page.locator(".ext");
const button = (name) => root.getByRole("button", { name, exact: true });
const shot = (k) => page.screenshot({ path: ".local/v46-" + k + ".png" });
async function confirm(label, action = label) {
  await button(label).click();
  await root.getByLabel("操作说明").fill("现场试点验证");
  const done = page.waitForResponse((res) =>
    res.url().endsWith("/extensions/design"),
  );
  await button("确认" + action).click();
  const response = await done;
  assert.equal(response.status(), 200, await response.text());
  await root.locator(".shell:not([inert])").waitFor();
}
try {
  const res = await page.request.post(base + "/api/v1/login", {
    headers: { "X-Mes": "1" },
    data: { login: "admin" },
  });
  assert.equal(res.status(), 200);
  await page.goto(base + "/#extensions");
  await root.locator(".canvas").waitFor();
  await button("巡检示例").click();
  await root.getByLabel("表单编码").fill("DEMO46");
  await button("文本").click();
  await root.getByLabel("字段名称").fill("复核人员");
  await button("上移").click();
  await button("规则").click();
  assert((await root.locator(".extbar").first().boundingBox()).width > 900);
  assert((await root.locator(".canvas").boundingBox()).width > 400);
  assert((await root.locator(".inspector").boundingBox()).x > 900);
  await shot("studio");
  await button("试填").click();
  await root.getByLabel("巡检工位").fill("01");
  await root.getByLabel("检查日期").fill("2026-12-18");
  await root.getByLabel("检查结果").selectOption("正常");
  await button("验证规则").click();
  await root.getByText(/规则验证通过/).waitFor();
  await button("设计").click();
  await confirm("保存草稿");
  await confirm("发布版本");
  await root.getByLabel("巡检工位").fill("01 线 · 包装段");
  await root.getByLabel("检查日期").fill("2026-12-18");
  await root.getByLabel("检查结果").selectOption("异常");
  await button("提交单据").click();
  assert.match(await root.getByRole("alert").innerText(), /异常说明/);
  await root.getByLabel("异常说明").fill("发现包装偏移，已调整定位并复核");
  await root.getByLabel("温度").fill("22.6");
  await root.getByLabel("复核人员").fill("质检组");
  await button("提交单据").click();
  await root.locator("summary").first().click();
  await root.getByText("质检组", { exact: true }).waitFor();
  await shot("entries");
  await button("设计").click();
  await root.getByLabel("表单标题").fill("二次巡检记录");
  await confirm("保存草稿");
  await confirm("发布版本");
  await button("版本").click();
  await button("对比 V1").click();
  await root.getByText(/标题 · 产线巡检记录/).waitFor();
  await shot("versions");
  await confirm("恢复 V1", "回滚发布");
  await root.getByText("V3 · 使用中").waitFor();
  await page.setViewportSize({ width: 390, height: 844 });
  await root.getByLabel("检查结果").selectOption("异常");
  await page.waitForTimeout(200);
  assert(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth + 1,
    ),
  );
  await page.evaluate(() => window.scrollTo(0, 0));
  await page.waitForTimeout(200);
  await shot("mobile");
  assert.deepEqual(errors, []);
  console.log(
    "Extension UI passed: field layout, rule, publishing, entries, comparison, rollback, 390px",
  );
} catch (e) {
  await shot("error");
  console.log(
    errors,
    (await root.innerText({ timeout: 500 }).catch(() => "")).slice(0, 500),
  );
  throw e;
} finally {
  await browser.close();
}
