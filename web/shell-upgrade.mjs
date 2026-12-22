// One disposable browser origin, real old and new workers, same isolated test API.
import { createServer, request } from "node:http";
import { readFileSync } from "node:fs";
import { join } from "node:path";
import assert from "node:assert/strict";

export async function upgradeSite(oldRoot) {
  assert(
    ["http://127.0.0.1:5386", "http://127.0.0.1:5391"].includes(
      process.env.BASE,
    ),
  );
  const prior = readFileSync(join(oldRoot, "sw.js"), "utf8").match(
    /hegu-shell-[a-f0-9]{12}/,
  )[0];
  const current = readFileSync("src/Hegu.MES.Api/wwwroot/sw.js", "utf8").match(
    /hegu-shell-[a-f0-9]{12}/,
  )[0];
  assert.notEqual(prior, current);
  let updated = false;

  const server = createServer((req, res) => {
    const path = new URL(req.url, "http://127.0.0.1").pathname;
    if (
      !updated &&
      (/^\/(sw\.js|manifest\.webmanifest|logo\.svg)?$/.test(path) ||
        /^\/assets\/[a-zA-Z0-9_.-]+$/.test(path))
    ) {
      res.setHeader(
        "Content-Type",
        {
          "/": "text/html",
          svg: "image/svg+xml",
          css: "text/css",
          js: "application/javascript",
          webmanifest: "application/manifest+json",
        }[path.split(".").at(-1)] || "application/octet-stream",
      );
      res.setHeader("Cache-Control", "no-store");
      return res.end(
        readFileSync(join(oldRoot, path === "/" ? "index.html" : path)),
      );
    }
    const upstream = request(
      {
        hostname: "127.0.0.1",
        port: Number(new URL(process.env.BASE).port),
        method: req.method,
        path: req.url,
        headers: req.headers,
      },
      (r) => {
        res.writeHead(r.statusCode, r.headers);
        r.pipe(res);
      },
    );
    // Cancel long-poll/SSE requests when the test tab disconnects.
    res.once("close", () => upstream.destroy());
    upstream.on("error", () => {
      if (res.destroyed || res.headersSent) return;
      res.writeHead(502);
      res.end();
    });
    req.pipe(upstream);
  });
  await new Promise((resolve) => server.listen(0, "127.0.0.1", resolve));
  const base = "http://127.0.0.1:" + server.address().port;
  return {
    base,
    async stage(page) {
      await page.waitForFunction(() => !!navigator.serviceWorker.controller);
      assert((await page.evaluate(() => caches.keys())).includes(prior));
      updated = true;
      await page.evaluate(async () => {
        await (await navigator.serviceWorker.ready).update();
      });
      // Recent shells wait until the old clients close. Only the pre-marker
      // worker needs the immediate activation path, to avoid a mixed release.
      const result = await page.evaluate(
        async ({ prior, current }) => {
          const r = await navigator.serviceWorker.ready;
          const activated = "/.hegu-shell-activated";
          for (let i = 0; i < 180; i++) {
            const cacheKeys = await caches.keys();
            if (
              cacheKeys.includes(current) &&
              (await caches.match("/", { cacheName: current }))
            ) {
              if (await caches.match(activated, { cacheName: current }))
                return "active";
              if (
                r.waiting?.state === "installed" &&
                (await caches.match(activated, { cacheName: prior }))
              )
                return "waiting";
            }
            await new Promise((resolve) => setTimeout(resolve, 80));
          }
          throw Error(
            JSON.stringify([
              prior,
              current,
              r.installing?.state,
              r.waiting?.state,
              r.active?.state,
              await caches.keys(),
            ]),
          );
        },
        { prior, current },
      );
      console.log("Staged offline assets", current, result);
    },
    async reopen(context, page) {
      const pending = (p) =>
        p.evaluate(
          () =>
            new Promise((resolve) => {
              const db = indexedDB.open("hegu-v1");
              db.onsuccess = () => {
                const all = db.result
                  .transaction("queue")
                  .objectStore("queue")
                  .getAll();
                all.onsuccess = () => {
                  db.result.close();
                  resolve(all.result);
                };
              };
            }),
        );
      const records = await pending(page);
      assert.equal(records.length, 1);
      await page.close();
      const fresh = await context.newPage();
      fresh.setDefaultTimeout(12000);
      await fresh.goto(base + "/#feed");
      await fresh.locator(".signal.bad").waitFor();
      assert(
        await fresh.evaluate(async (key) => {
          const cached = await caches.match("/", { cacheName: key });
          return (
            !!(await caches.match("/.hegu-shell-activated", {
              cacheName: key,
            })) &&
            !!cached &&
            (await cached.text()).includes(
              new URL(document.scripts[0].src).pathname,
            )
          );
        }, current),
      );
      assert.deepEqual(await pending(fresh), records);
      const priorEntry = readFileSync(
        join(oldRoot, "index.html"),
        "utf8",
      ).match(/src="(\/assets\/index-[^"]+.js)"/)[1];
      assert(
        await fresh.evaluate(async (url) => (await fetch(url)).ok, priorEntry),
      );
      console.log(
        "Old tabs closed, new shell opened offline with one original pending scan",
        prior,
        current,
      );
      return fresh;
    },
    close() {
      server.closeAllConnections();
      server.close();
    },
  };
}
