import { chromium } from "./browser.mjs";
import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
const base = process.env.BASE;
assert(["http://127.0.0.1:5281", "http://127.0.0.1:5381"].includes(base));
const browser = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
});
const page = await browser.newPage({ viewport: { width: 1560, height: 1080 } });
page.setDefaultTimeout(7500);
const errors = [];
page.on("pageerror", (e) => errors.push(e.message));
page.on("dialog", (d) => d.accept());
const api = async (path, data) => {
  const r = await page.request.post(base + "/api/v1/" + path, {
    headers: { "X-Mes": "1" },
    data,
  });
  assert.equal(r.status(), 200, await r.text());
  return r.json();
};
const root = page.locator(".ext"),
  btn = (el, name) => el.getByRole("button", { name, exact: true }),
  click = (name) => btn(root, name).click();
async function confirm(label) {
  await click(label);
  await root.getByLabel("操作说明").fill("现场联动验收");
  const done = page.waitForResponse((r) =>
    r.url().endsWith("/extensions/design"),
  );
  await click("确认" + label);
  const r = await done;
  assert.equal(r.status(), 200, await r.text());
  await root.locator(".shell:not([inert])").waitFor();
}
async function shot(name) {
  await page.evaluate(() => window.scrollTo(0, 0));
  await page.waitForTimeout(240);
  assert(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth + 1,
    ),
    "overflow " + name,
  );
  await page.screenshot({ path: ".local/v48-" + name + ".png" });
}
try {
  await api("login", { login: "admin" });
  const code = "STATIONS48",
    note = "设备巡检配置";
  const design = {
    title: "工位档案",
    menu: "工位档案",
    section: "生产管理",
    sort: 2,
    columns: 2,
    prefix: "GW",
    cycle: "连续",
    digits: 4,
    link: "无",
    roles: ["leader"],
    share: false,
    fields: [{ key: "name", label: "工位名称", kind: "文本", required: true }],
    rules: [],
  };
  await api("extensions/design", {
    code,
    op: "save",
    revision: 0,
    design,
    note,
  });
  await api("extensions/design", { code, op: "publish", revision: 1, note });
  const record = await api("extensions/submit", {
    code,
    version: 1,
    id: randomUUID(),
    values: { name: "一号线 · 自动封箱工位" },
  });
  await page.goto(base + "/#extensions");
  await root.locator(".canvas").waitFor();
  await click("巡检示例");
  await root.getByLabel("表单编码").fill("VISUAL48");
  await click("应用页面");
  await click("启用应用页面");
  await click("卡片");
  await click("添加分组");
  await root.getByLabel("分组标题").fill("巡检结果");
  await root.getByRole("checkbox", { name: /检查结果/ }).check();
  await root.getByRole("checkbox", { name: /异常说明/ }).check();
  await root.getByLabel("来源对象").selectOption(code);
  await click("添加映射");
  await root.getByLabel("取自").selectOption("name");
  await root.getByLabel("填入").selectOption("station");
  await root.getByRole("checkbox", { name: "质检", exact: true }).uncheck();
  await shot("designer");
  await confirm("保存草稿");
  await confirm("发布版本");
  await click("查找来源");
  await root.getByRole("button", { name: new RegExp(record.number) }).click();
  assert.equal(
    await root.getByLabel("巡检工位").inputValue(),
    "一号线 · 自动封箱工位",
  );
  assert(await root.getByLabel("巡检工位").evaluate((el) => el.readOnly));
  await root.getByLabel("检查日期").fill("2026-12-18");
  await root.getByLabel("温度").fill("22");
  await root.getByLabel("检查结果").selectOption("正常");
  await shot("linked");
  await click("提交单据");
  const card = root.locator(".cards48 button").first();
  await click("应用中心");
  await root.getByPlaceholder("搜索应用、编码或分组").fill("VISUAL48");
  await root.locator(".appGrid48 button").click();
  await card.click();
  await root.getByRole("heading", { name: "巡检结果" }).waitFor();
  await shot("detail");
  await click("关闭详情");
  await page.setViewportSize({ width: 390, height: 844 });
  await card.waitFor();
  await shot("mobile");
  await page.setViewportSize({ width: 1560, height: 1080 });
  await page.goto(base + "/#automation");
  const desk = page.locator(".auto-desk");
  const act = (name) => btn(desk, name).click();
  await act("新建流程");
  await desk.getByLabel("流程编码").fill("RULE48");
  await desk.getByLabel("流程名称").fill("工位巡检分级处理");
  await desk.getByLabel("触发方式").selectOption("表单");
  await desk.getByLabel("绑定表单").selectOption("VISUAL48");
  await act("添加条件分支");
  const field = (k, op) => desk.getByLabel(k).selectOption(op);
  await field("判断字段", "result");
  await field("比较值", "异常");
  await act("添加并列条件");
  await field("匹配方式", "任一");
  await field("附加字段", "temperature");
  await field("附加比较", "大于");
  await desk.getByLabel("附加值").fill("25");
  await desk.locator(".nest48").first().click();
  await field("判断字段", "temperature");
  await field("比较方式", "大于");
  await desk.getByLabel("比较值").fill("30");
  await desk.locator(".route47").first().locator(".node47").last().click();
  await desk.getByLabel("站内消息").fill("请立即复核工位情况");
  await shot("nested");
  await act("返回上层");
  await shot("conditions");
  await act("模拟运行");
  await desk.getByLabel("巡检工位").fill("一号线");
  await desk.getByLabel("检查日期").fill("2026-12-18");
  await desk.getByLabel("检查结果").selectOption("正常");
  await desk.getByLabel("温度").fill("26");
  await act("验证路径");
  await desk.getByText(/主分支 → 否则分支/).waitFor();
  assert.deepEqual(errors, []);
  console.log(
    "Business UI passed: layout, links, field lock, grouped detail, 390px, multiple conditions, nested preview",
  );
} catch (e) {
  console.log(errors);
  await page.screenshot({ path: ".local/v48-error.png" });
  throw e;
} finally {
  await browser.close();
}
