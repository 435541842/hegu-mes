import { chromium } from "./browser.mjs";
import assert from "node:assert/strict";
const base = process.env.BASE;
assert.equal(base, "http://127.0.0.1:5381");
const b = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
});
try {
  const p = await b.newPage({ viewport: { width: 1480, height: 980 } });
  const errors = [];
  p.on("pageerror", (e) => errors.push(e.message));
  p.setDefaultTimeout(12000);
  async function login(login) {
    const response = await p.request.post(base + "/api/v1/login", {
      data: { login },
      headers: { "X-Mes": "1" },
    });
    assert.equal(response.status(), 200);
  }
  await login("viewer");
  const denied = await p.request.get(
    base + "/api/v1/operations?probe=must_not_appear",
  );
  assert.equal(denied.status(), 403);
  const trace = denied.headers()["x-trace-id"];
  await login("admin");
  await p.goto(base + "/#config");
  const btn = (name) => p.getByRole("button", { name, exact: true });
  await btn("运行状态").click();
  const capacity = p.getByRole("region", { name: "扫码与连接容量" });
  await capacity.getByText("扫码与连接容量", { exact:true }).waitFor();
  await capacity.locator("summary").click();
  assert.equal(await capacity.locator("tbody tr").count(), 5);
  const panel = p.locator(".request-health");
  await panel.getByText(/Worker 在线/).waitFor();
  assert.equal(await panel.locator(".bars i").count(), 10);
  await panel.locator("summary").click();
  const input = panel.getByLabel("筛选接口");
  await input.fill("GET /api/v1/operations");
  await panel
    .locator("td")
    .getByText("GET /api/v1/operations", { exact: true })
    .waitFor();
  async function snap(name) {
    await panel.evaluate((x) =>
      x.scrollIntoView({ block: "center", behavior: "instant" }),
    );
    await p.waitForTimeout(250);
    await p.screenshot({ path: ".local/v50-" + name + ".png" });
    assert(
      await p.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth + 1,
      ),
      name + " overflow",
    );
  }
  await input.clear();
  await snap("overview");
  await btn("异常记录").click();
  await input.fill(trace);
  await panel.getByText(trace, { exact: true }).waitFor();
  assert(!(await panel.innerText()).includes("must_not_appear"));
  await btn("刷新状态").click();
  await panel.getByText(trace, { exact: true }).waitFor();
  await snap("trace");
  await p.setViewportSize({ width: 390, height: 844 });
  await snap("mobile");
  assert(await capacity.evaluate(x => x.getBoundingClientRect().right <= window.innerWidth + 1));
  await p.route("**/api/v1/operations", async (route) => {
    const original = await route.fetch();
    const payload = await original.json();
    const data = payload.data ?? payload;
    data.worker = false;
    data.performance.total.errors = 1;
    await route.fulfill({ response: original, json: payload });
  });
  await btn("刷新状态").click();
  await panel.getByText(/Worker 异常/).waitFor();
  await panel.getByText(/出现服务端错误/).waitFor();
  assert.equal(await p.getByText("本次检查没有待处理告警").count(), 0);
  const shown = Number(
    (await p.locator(".alertlist h2").textContent()).split("·")[1],
  );
  assert.equal(
    shown,
    (await panel.locator(".alert").count()) +
      (await p.locator(".alertlist .alertitem").count()),
  );
  assert.deepEqual(errors, []);
  console.log(
    "Health UI: admin, blocked viewer trace, route search, refresh, desktop and mobile passed",
  );
} finally {
  await b.close();
}
