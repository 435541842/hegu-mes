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
  const page = await staff("admin", "plm"),
    desk = page.locator(".development"),
    dlg = desk.locator("dialog");
  const tab = async (name) => button(desk.locator(".switcher"), name).click();
  const type = (key, value, n = 0) => dlg.getByLabel(key).nth(n).fill(value);
  const submit = async (key) => {
    await type("操作说明", "研发验证");
    return save(page, key, "确认提交");
  };
  const card = desk.locator("article").filter({ hasText: "RD270" });
  await tab("原料与包材");
  const wheat = desk.locator("article").filter({ hasText: "FO27" });
  await button(wheat, "维护营养与过敏原").click();
  await type("资料依据", "QA-27-001");
  await submit("plmFacts");
  await wheat.getByText(/QA-27-001/).waitFor();
  await button(desk, "新建配方").click();
  for (const [k, v] of Object.entries({
    产品编码: "RD270",
    产品名称: "原麦脆片",
    包装版号: "P-2026A",
    每箱件数: "10",
    单件净重: "100",
    保质期: "120",
    每箱加工费: "1.2",
    工艺要求: "混合、烘烤、分装",
    物料编码: "FO27",
    每箱用量: "1",
  }))
    await type(k, v);
  await button(dlg, "添加物料").click();
  await type("物料编码", "PK27", 1);
  await type("每箱用量", "10", 1);
  const created = await submit("plmCreate");
  assert.equal(created.estimate.totalCost, 10.2);
  assert.deepEqual([...created.estimate.allergens].sort(), ["乳", "小麦"]);
  await card
    .getByText(created.estimate.allergens.join("、"), { exact: true })
    .waitFor();
  await button(card, "登记试制").click();
  await type("试制批号", "RD-T270");
  await type("投入", "12");
  await type("产出", "10");
  await dlg.getByLabel("试制结果").selectOption("通过");
  await submit("plmTrial");
  await button(card, "提交审批").click();
  await submit("plmSubmit");
  await button(card, "质量审批").waitFor();
  const qc = await staff("qc", "plm");
  const quality = qc.locator(".development");
  await button(
    quality.locator("article").filter({ hasText: "RD270" }),
    "质量审批",
  ).click();
  await quality.getByText(/最近试制/).waitFor();
  await quality.getByLabel("审批结论").selectOption("通过");
  await quality.getByLabel("操作说明").fill("核对试制样品");
  await save(qc, "plmReview", "确认提交");
  await button(desk, "刷新").click();
  await button(card, "确认转产").click();
  await dlg.getByText(/最近试制/).waitFor();
  await dlg.getByRole("checkbox").check();
  await submit("plmRelease");
  await button(card, "复制建版").click();
  await type("包装版号", "P-2026B");
  await type("物料编码", "FR27");
  await dlg.getByLabel("替代原编码").first().selectOption("FO27");
  await type("物料编码", "PT27", 1);
  await dlg.getByLabel("替代原编码").nth(1).selectOption("PK27");
  await submit("plmCreate");
  await card.getByText(/燕麦/).first().waitFor();
  await card.locator("summary").click();
  await card.getByText("替代 FO27").waitFor();
  await page.getByText(/新建研发版本成功/).waitFor({ state: "hidden" });
  await page.screenshot({ path: ".local/v27-design.png" });
  await button(card, "变更影响").click();
  await dlg.getByText(/替代 FO27/).waitFor();
  await dlg.getByText(/已知过敏原.*小麦.*燕麦/).waitFor();
  await page.screenshot({ path: ".local/v27-impact.png" });
  await button(dlg, "关闭窗口").click();
  await tab("生产批次");
  await desk.locator("article").first().waitFor();
  await tab("产品档案");
  await button(card, "查看版本").click();
  await card.nth(1).waitFor();
  await page.setViewportSize({ width: 390, height: 844 });
  await tab("研发项目");
  await button(card, "登记试制").waitFor();
  assert(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth,
    ),
  );
  await page.screenshot({ path: ".local/v27-mobile.png" });
  await button(card, "登记试制").click();
  assert(await dlg.evaluate((el) => el.scrollWidth <= el.clientWidth));
  await button(dlg, "取消").click();
  const viewer = await staff("viewer", "plm");
  await viewer.locator(".development article").first().waitFor();
  assert.equal(await button(viewer, "新建配方").count(), 0);
  assert.equal(await button(viewer, "登记试制").count(), 0);
  assert.deepEqual(errors, []);
  console.log(
    "PLM browser passed: materials, design, trial, independent review, release, substitution, impact, 390px and read-only",
  );
} finally {
  await browser.close();
}
