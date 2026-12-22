// Runs the built service worker on a disposable loopback origin. No production database.
import { chromium } from "./browser.mjs";
import assert from "node:assert/strict";
import { createServer } from "node:http";
import { readFileSync } from "node:fs";
import { createHash } from "node:crypto";

const root = new URL("../src/Hegu.MES.Api/wwwroot/", import.meta.url);
const script = readFileSync(new URL("sw.js", root), "utf8");
const original = script.match(/hegu-shell-[a-f0-9]{12}/)[0];
const manifest = JSON.parse(script.match(/const manifest = (\{.*\})/)[1]);
assert(
  manifest["/"] && manifest["/logo.svg"] && Object.keys(manifest).length > 10,
);
for (const [path, digest] of Object.entries(manifest)) {
  const bytes = readFileSync(
    new URL(path === "/" ? "index.html" : path.slice(1), root),
  );
  assert.equal(
    digest,
    "sha256-" + createHash("sha256").update(bytes).digest("base64"),
  );
}
const next = "hegu-shell-abcabcabcabc",
  bad = "hegu-shell-defdefdefdef",
  third = "hegu-shell-012301230123";
let version = original,
  requests = 0;
const server = createServer((req, res) => {
  const path = req.url.split("?")[0];
  res.setHeader("Cache-Control", "no-store");
  if (path === "/sw.js") {
    res.setHeader("Content-Type", "application/javascript");
    return res.end(script.replace(original, version));
  }
  if (path.startsWith("/api/")) {
    requests++;
    res.setHeader("Content-Type", "application/json");
    return res.end(JSON.stringify({ ok: true, data: {}, requests }));
  }
  if (!Object.hasOwn(manifest, path)) {
    res.writeHead(404);
    return res.end();
  }
  const ext = path.split(".").at(-1);
  res.setHeader(
    "Content-Type",
    {
      "/": "text/html",
      js: "application/javascript",
      css: "text/css",
      svg: "image/svg+xml",
      webmanifest: "application/manifest+json",
    }[ext] || "application/octet-stream",
  );
  if (version === bad && path === "/logo.svg") return res.end("wrong release");
  res.end(
    readFileSync(new URL(path === "/" ? "index.html" : path.slice(1), root)),
  );
});
await new Promise((resolve) => server.listen(0, "127.0.0.1", resolve));
const base = "http://127.0.0.1:" + server.address().port;
let browser;
try {
  browser = await chromium.launch({
    headless: true,
    executablePath:
      process.env.CHROME ||
      "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
  });
  const ctx = await browser.newContext();
  const open = async () => {
    const p = await ctx.newPage();
    p.setDefaultTimeout(12000);
    await p.goto(base);
    await p.getByText("登录工作台", { exact: true }).waitFor();
    await p.waitForFunction(() => !!navigator.serviceWorker.controller);
    return p;
  };
  const first = await open(),
    second = await open();
  const keys = (p) => p.evaluate(() => caches.keys());
  const ledger = (p, seed) =>
    p.evaluate(async (seed) => {
      const read = (r) =>
        new Promise((resolve, reject) => {
          r.onsuccess = () => resolve(r.result);
          r.onerror = () => reject(r.error);
        });
      const db = await read(indexedDB.open("hegu-v1"));
      const tx = db.transaction(["queue", "cache"], "readwrite");
      const q = tx.objectStore("queue"),
        c = tx.objectStore("cache");
      if (seed) {
        await read(q.put({ id: "pending", grant: "offline", qty: 1 }));
        await read(c.put(0, "grant-balance:offline"));
        await read(c.put({ remaining: 0 }, "last-sync:offline"));
        await read(c.put({ id: "pending" }, "scan-pending"));
      }
      const values = await Promise.all([
        read(q.getAll()),
        read(c.get("grant-balance:offline")),
        read(c.get("last-sync:offline")),
        read(c.get("scan-pending")),
      ]);
      db.close();
      return values;
    }, seed);
  const before = await ledger(first, true);
  const foreign = ["hegu-shell-not-a-version", "other-app-v1"];
  const obsolete = ["hegu-shell-000000000001", "hegu-shell-000000000002"];
  await first.evaluate(
    async (names) => {
      for (const name of names)
        await (await caches.open(name)).put("/", new Response("older"));
    },
    [...foreign, ...obsolete],
  );
  const check = async (page, expected) => {
    assert.deepEqual((await keys(page)).sort(), expected.sort());
    assert.deepEqual(await ledger(page, false), before);
  };
  const update = async (page) =>
    page.evaluate(async () => {
      const r = await navigator.serviceWorker.ready;
      await r.update();
      const w = r.installing || r.waiting;
      if (!w) return "none";
      if (w.state === "installing")
        await new Promise((resolve) =>
          w.addEventListener("statechange", resolve, { once: true }),
        );
      return w.state;
    });
  version = bad;
  assert(["redundant", "none"].includes(await update(first)));
  await check(first, [original, ...foreign, ...obsolete]);
  version = next;
  assert.equal(await update(first), "installed");
  await first.close();
  assert(
    await second.evaluate(
      async () => !!(await navigator.serviceWorker.ready).waiting,
    ),
  );
  await check(second, [original, next, ...foreign, ...obsolete]);
  await second.close();
  const waitActivation = async (page, expected) => {
    await page.evaluate(async (key) => {
      const r = await navigator.serviceWorker.ready;
      for (let i = 0; i < 100; i++) {
        if (
          !r.waiting &&
          (await caches.match("/.hegu-shell-activated", { cacheName: key }))
        )
          return;
        await new Promise((resolve) => setTimeout(resolve, 80));
      }
      throw Error("未完成激活");
    }, expected);
  };
  let p = await open();
  await waitActivation(p, next);
  await check(p, [original, next, ...foreign]);
  version = third;
  assert.equal(await update(p), "installed");
  await p.close();
  p = await open();
  await waitActivation(p, third);
  await check(p, [next, third, ...foreign]);
  const count = requests;
  await p.evaluate(() => fetch("/api/v1/ping").then((r) => r.text()));
  assert(requests > count);
  const urls = await p.evaluate(
    async (key) =>
      (await (await caches.open(key)).keys()).map(
        (r) => new URL(r.url).pathname,
      ),
    third,
  );
  assert.deepEqual(
    urls.sort(),
    [...Object.keys(manifest), "/.hegu-shell-activated"].sort(),
  );
  await ctx.setOffline(true);
  await p.reload();
  await p.getByText("登录工作台", { exact: true }).waitFor();
  assert(
    await p.evaluate(() =>
      fetch("/api/v1/ping").then(
        () => false,
        () => true,
      ),
    ),
  );
  await check(p, [next, third, ...foreign]);
  console.log(
    "SW manifest",
    Object.keys(manifest).length,
    "hashes, rejected mixed install, two live tabs, three releases, two shells, foreign caches, offline reload, API exclusion, queue and receipts passed",
  );
} finally {
  await browser?.close();
  server.closeAllConnections();
  server.close();
}
