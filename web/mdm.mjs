import { chromium } from "./browser.mjs";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { zipSync, unzipSync, strFromU8, strToU8 } from "fflate";
const base = process.env.BASE;
assert(["http://127.0.0.1:5281", "http://127.0.0.1:5381"].includes(base));
const b = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
});
const errors = [];
let last;
async function account(login) {
  const p = await b.newPage({ viewport: { width: 1480, height: 980 } });
  last = p;
  p.on("pageerror", (e) => errors.push(e.message));
  p.setDefaultTimeout(9000);
  const r = await p.request.post(base + "/api/v1/login", {
    headers: { "X-Mes": "1" },
    data: { login },
  });
  assert.equal(r.status(), 200);
  await p.goto(base + "/#mdm");
  const root = p.locator(".master49");
  await root.locator("table").waitFor();
  return {
    p,
    root,
    act: (name) => root.getByRole("button", { name, exact: true }).click(),
  };
}
const snap = async (p, name) => {
  await p.waitForTimeout(140);
  assert(
    await p.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth + 1,
    ),
    "overflow " + name,
  );
  await p.screenshot({ path: ".local/v49-" + name + ".png" });
};
try {
  const { p, root, act } = await account("leader");
  const dl = p.waitForEvent("download");
  await act("下载模板");
  const downloaded = await dl;
  const path = ".local/v49-template.xlsx";
  await downloaded.saveAs(path);
  const files = unzipSync(readFileSync(path)),
    sheet = "xl/worksheets/sheet1.xml";
  const raw = strFromU8(files[sheet]);
  const put = (xml) => {
    files[sheet] = strToU8(xml);
    return root.locator("input[type=file]").setInputFiles({
      name: "清洗.xlsx",
      mimeType:
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
      buffer: Buffer.from(zipSync(files)),
    });
  };
  await put(raw.replace("示例原料", "示例原料<f>1</f>"));
  await root
    .getByRole("alert")
    .getByText(/纯值/)
    .or(root.getByRole("alert").filter({ hasText: "纯值" }))
    .first()
    .waitFor();
  await put(
    raw.replace("示例原料", "低筋　 小麦粉").replace("M-DEMO-01", "mat-ui49"),
  );
  await root.locator("dialog").getByText("MAT-UI49").waitFor();
  await root.getByLabel("处理依据").fill("仓库资料规范化");
  await snap(p, "preview");
  await act("提交变更");
  await root.getByRole("status").waitFor();
  assert.equal(
    await root.getByRole("button", { name: "审核", exact: true }).count(),
    0,
  );
  const a = await account("admin");
  await a.p.getByRole("button", { name: "消息与待办", exact: true }).click();
  await a.p.getByLabel("消息来源").selectOption("mdm");
  await a.p
    .locator(".message-center article")
    .filter({ hasText: "MAT-UI49" })
    .getByRole("button", { name: "查看单据" })
    .click();
  await a.root.getByRole("heading", { name: "变更审核" }).waitFor();
  await a.root.getByLabel("处理依据").fill("核对分类和历史档案");
  await snap(a.p, "approval");
  await a.act("批准发布");
  await a.root.getByRole("status").waitFor();
  await a.act("数据目录");
  await a.root.getByLabel("数据类别").selectOption("物料");
  await a.root.locator("tbody tr").first().waitFor();
  await snap(a.p, "catalog");
  await a.root.getByPlaceholder("搜索名称或编码").fill("RM01");
  // Hold the query so that an old row cannot accept a click during refresh.
  let resume;
  const gate = new Promise(resolve => { resume = resolve; });
  const pattern = /\/mdm\?.*q=RM01/;
  await a.p.route(pattern, async route => {
    await gate;
    await route.continue();
  }, { times: 1 });
  const searching = a.p.waitForRequest(pattern);
  await a.act("查询");
  await searching;
  const details = a.root.locator(".directory49").getByRole("button", { name: "详情" });
  try {
    assert(await details.first().isDisabled());
  } finally {
    resume();
  }
  const first = a.root.locator("tbody tr").filter({ hasText: "RM01" }).first();
  await first.getByRole("button", { name: "详情" }).click();
  await a.root.getByText(/影响范围/).waitFor();
  await snap(a.p, "lineage");
  await a.act("关闭主数据窗口");
  await a.act("集团分发");
  await a.root.getByText(/接收工厂/).waitFor();
  await snap(a.p, "distribution");
  await a.p.goto(base + "/#base");
  await a.p
    .locator("tr")
    .filter({ hasText: "RM01" })
    .getByRole("button", { name: "主数据", exact: true })
    .first()
    .click();
  await a.root
    .locator("dialog")
    .getByText(/影响范围/)
    .waitFor();
  await a.act("关闭主数据窗口");
  await a.p.setViewportSize({ width: 390, height: 844 });
  await a.act("数据目录");
  await a.root.locator(".directory49 tr").last().waitFor();
  assert(
    (await a.root.getByPlaceholder("搜索名称或编码").boundingBox()).width > 95,
  );
  await snap(a.p, "mobile");
  assert.deepEqual(errors, []);
  console.log(
    "MDM browser passed: real Excel roundtrip, formula rejection, clean preview, independent review, lineage, distribution and mobile",
  );
} catch (e) {
  console.log(errors);
  await last?.screenshot({ path: ".local/v49-error.png" });
  throw e;
} finally {
  await b.close();
}
