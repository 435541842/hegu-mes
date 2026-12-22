import { db, ApiError, type Row } from "./api";

// A reservation ID is never refilled. New stock requires a new reservation.
// Taking the minimum fences delayed snapshots and out-of-order retry receipts.
const key = (id: string) => "grant-balance:" + id;
const units = (n: unknown): number =>
  typeof n === "number" && Number.isSafeInteger(n) && n >= 0 ? n : 0;

export async function rememberGrants(grants: Row[]) {
  const local = grants.filter((g) => g.local);
  if (!local.length) return;
  const tx = (await db).transaction("cache", "readwrite");
  for (const g of local) {
    const old = await tx.store.get(key(g.id));
    const qty = g.blocked || g.cutoff ? 0 : units(g.qty);
    const next = old === undefined ? qty : Math.min(units(old), qty);
    if (old !== next) await tx.store.put(next, key(g.id));
    g.offlineCap = next;
    if (g.blocked) {
      const last = await tx.store.get("last-sync:" + g.id);
      // A restored grant can predate a receipt already acknowledged on this terminal.
      // Keep the reservation locked for physical review. Never replay a deleted queue item.
      if (last && typeof last.remaining === "number" && last.remaining < units(g.qty)) {
        g.receiptGap = units(g.qty) - last.remaining;
      }
    }
  }
  await tx.done;
}

export async function acknowledge(ev: Row, receipt: Row) {
  const tx = (await db).transaction(["cache", "queue"], "readwrite");
  const cache = tx.objectStore("cache");
  if (!ev.action || ev.action === "hold") {
    const old = await cache.get(key(ev.grant));
    // Receipts from pre-upgrade clients may not include a balance. Fail closed.
    const qty =
      receipt.grant === ev.grant && !receipt.reversed
        ? units(receipt.remaining)
        : 0;
    await cache.put({ id: ev.id, remaining: qty }, "last-sync:" + ev.grant);
    await cache.put(Math.min(units(old), qty), key(ev.grant));
  }
  await tx.objectStore("queue").delete(ev.id);
  await tx.done;
}

// A tab with a stale snapshot must also see zero before it can enqueue another scan.
export async function holdLocal(records: Row[]) {
  const tx = (await db).transaction(["cache", "queue"], "readwrite");
  for (const ev of records) {
    await tx.objectStore("cache").put(0, key(ev.grant));
    await tx.objectStore("queue").add(ev);
  }
  await tx.done;
}

export async function stopGrant(id: string) {
  await (await db).put("cache", 0, key(id));
}

export async function removeReviewed(records: Row[]) {
  const tx = (await db).transaction(["cache", "queue"], "readwrite");
  for (const ev of records) {
    await tx.objectStore("cache").put(0, key(ev.grant));
    await tx.objectStore("queue").delete(ev.id);
  }
  await tx.done;
}

export async function capGrants(grants: Row[]) {
  const local = grants.filter((g) => g.local);
  if (!local.length) return;
  const tx = (await db).transaction("cache");
  for (const g of local) {
    g.offlineCap = Math.min(units(g.qty), units(await tx.store.get(key(g.id))));
  }
  await tx.done;
}

export async function enqueueScan(ev: Row, grant: Row) {
  const tx = (await db).transaction(["cache", "queue"], "readwrite");
  const queue = tx.objectStore("queue");
  const cap = await tx.objectStore("cache").get(key(grant.id));
  const pending = (await queue.getAll()).filter(
    (q) => !q.action && q.grant === grant.id,
  );
  const available = Math.min(units(cap), units(grant.qty)) - pending.length;
  if (available <= 0 || grant.blocked || grant.cutoff) {
    await tx.done;
    throw new ApiError("离线额度已用尽或已停用，请联网核对");
  }
  if (Date.now() >= Date.parse(grant.expires))
    throw new ApiError("离线授权已过期");
  await queue.add(ev);
  await tx.done;
}
