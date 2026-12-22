import { chromium } from "./browser.mjs";
import assert from "node:assert/strict";
import { upgradeSite } from "./shell-upgrade.mjs";
assert(["http://127.0.0.1:5386","http://127.0.0.1:5391"].includes(process.env.BASE));
const upgrade = process.env.PREVIOUS_WEB
  ? await upgradeSite(process.env.PREVIOUS_WEB)
  : undefined;
const base = upgrade?.base ?? process.env.BASE;
const browser = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
  headless: true,
  args: [
    "--disable-background-timer-throttling",
    "--disable-renderer-backgrounding",
    "--disable-backgrounding-occluded-windows",
  ],
});
try {
  const context = await browser.newContext({
    viewport: { width: 1440, height: 960 },
  });
  let page = await context.newPage();
  page.setDefaultTimeout(12000);
  await page.goto(base);
  await page.waitForSelector("nav");
  const menu = (name) => page.locator("nav button").filter({ hasText: name });
  await menu("扫码投料").click();
  await page.locator("select.wide").selectOption("B-1");
  await menu("食安质检").click();
  const card = page.locator('[data-batch="B-1"]');
  const dialog = page.locator(".dialog");
  const submit = async () => {
    await dialog.locator(".primary").click();
    await dialog
      .waitFor({ state: "hidden", timeout: 4000 })
      .catch(async (e) => {
        console.log(await dialog.innerText());
        throw e;
      });
  };
  await card.getByText("登记检查").click();
  await dialog.locator("select").last().selectOption("true");
  // Use a small real browser-encoded JPEG to exercise the camera upload path.
  const jpg = await page.evaluate(() => {
    const c = document.createElement("canvas");
    const ctx = c.getContext("2d");
    ctx.fillStyle = "#fff";
    ctx.fillRect(0, 0, c.width, c.height);
    ctx.fillStyle = "#111";
    ctx.fillText("Inspection test B-1", 10, 20);
    return c.toDataURL("image/jpeg").split(",")[1];
  });
  await dialog.locator("input[type=file]").setInputFiles({
    name: "check.jpg",
    mimeType: "image/jpeg",
    buffer: Buffer.from(jpg, "base64"),
  });
  await submit();
  await card.getByText("✓ 清场").waitFor();
  await menu("扫码投料").click();
  await page.locator("select.wide").selectOption("B-1");
  await page
    .locator("tr")
    .filter({ hasText: "L-RM01" })
    .getByText("离线预留")
    .click();
  await page.locator("button").filter({ hasText: "确认预留额度" }).click();
  await page.getByText("本机离线授权").waitFor();
  await page.locator(".dialog").waitFor({ state: "hidden" });
  const other = await context.newPage();
  other.setDefaultTimeout(12000);
  await other.goto(base);
  await other.waitForSelector("nav");
  await other.locator("nav button").filter({ hasText: "扫码投料" }).click();
  await other.locator("select.wide").selectOption("B-1");
  await other.getByText("本机离线授权").waitFor();
  await upgrade?.stage(page);
  await page.context().setOffline(true);
  await page.locator(".signal.bad").waitFor();
  async function scan(page) {
    await page.locator(".scanform input").fill("L-RM01");
    // Barcode readers terminate input with Enter, even in a background tab.
    await page.locator(".scanform input").press("Enter");
    await page.waitForFunction(() => document.querySelector('.scanform input')?.value === '');
    await page.locator(".scanresult").filter({ hasText: /已暂存|离线额度已用尽/ }).waitFor();
    console.log("显示", await page.locator(".scanresult").innerText());
  }
  await other.locator(".signal.bad").waitFor();
  await Promise.all([scan(page), scan(other)]);
  const results = await Promise.all(
    [page, other].map((p) => p.locator(".scanresult").innerText()),
  );
  assert.equal(results.filter((t) => t.includes("已暂存")).length, 1);
  assert.equal(results.filter((t) => t.includes("离线额度已用尽")).length, 1);
  await other.close();
  if (upgrade) page = await upgrade.reopen(context, page);
  let lost;
  let block = false,
    syncs = 0;
  await page.route("**/api/v1/state*", (rt) =>
    block ? rt.abort() : rt.continue(),
  );
  await page.route("**/api/v1/actions/sync", async (rt) => {
    block = true;
    syncs++;
    const res = await rt.fetch();
    if (syncs === 1) {
      lost = (await res.json()).data;
      return rt.abort();
    }
    await rt.fulfill({ response: res });
  });
  const dropped = page.waitForEvent("requestfailed", (r) =>
    r.url().endsWith("/actions/sync"),
  );
  await context.setOffline(false);
  await dropped;
  await page.locator(".signal.bad").waitFor();
  await context.setOffline(true);
  await scan(page);
  assert.match(await page.locator(".scanresult").innerText(), /离线额度已用尽/);
  block = false;
  const wait = page.waitForResponse((r) => r.url().endsWith("/actions/sync"));
  await context.setOffline(false);
  const { data: receipt } = await (await wait).json();
  assert.equal(receipt.remaining, 0);
  assert.deepEqual(receipt, lost);
  await page.locator(".signal.bad").waitFor();
  const ledger = () =>
    page.evaluate(async (grant) => {
      const req = indexedDB.open("hegu-v1");
      const read = (r) =>
        new Promise((resolve, reject) => {
          r.onsuccess = () => resolve(r.result);
          r.onerror = () => reject(r.error);
        });
      const db = await read(req);
      const tx = db.transaction(["cache", "queue"]);
      const data = await Promise.all([
        read(tx.objectStore("queue").count()),
        read(tx.objectStore("cache").get("grant-balance:" + grant)),
        read(tx.objectStore("cache").get("last-sync:" + grant)),
      ]);
      db.close();
      return data;
    }, receipt.grant);
  await context.setOffline(true);
  assert.deepEqual(await ledger(), [0, 0, { id: receipt.id, remaining: 0 }]);
  await scan(page);
  assert.match(await page.locator(".scanresult").innerText(), /离线额度已用尽/);
  await page.screenshot({ path: ".local/v521-repeat.png" });
  await page.reload();
  await page.locator(".signal.bad").waitFor();
  await menu("扫码投料").click();
  await page.locator("select.wide").selectOption("B-1");
  await scan(page);
  assert.match(await page.locator(".scanresult").innerText(), /离线额度已用尽/);
  assert.equal((await ledger())[0], 0);
  block = false;
  await context.setOffline(false);
  await page.locator(".signal.bad").waitFor({ state: "hidden" });
  assert.equal(syncs, 2);
  console.log(
    "R02 双页并发、回执丢失重试、回执后状态失败、再次断网、离线重开和复网通过",
  );
} finally {
  await browser.close();
  upgrade?.close();
}
