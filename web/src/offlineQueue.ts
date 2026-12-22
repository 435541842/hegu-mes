import { db, request, ApiError, type Row } from "./api";
import { acknowledge, stopGrant } from "./offlineLedger";

export async function readQueue() {
  return (await db).getAll("queue");
}

export async function syncQueue(
  queue: Row[],
  context: {
    user: () => string;
    device: () => string;
    stopped: () => string[];
    error: string;
  },
) {
  const blocked = new Set<string>();
  for (const ev of [...queue].sort(
    (a, b) =>
      Number(b.action === "hold") - Number(a.action === "hold") ||
      a.occurred.localeCompare(b.occurred),
  )) {
    if (ev.user !== context.user() || ev.device !== context.device()) continue;
    if (ev.action !== "hold" && context.stopped().includes(ev.grant)) {
      blocked.add(ev.batch);
      context.error = "已执行现场停用，请主管核账";
      continue;
    }
    if (ev.action !== "hold" && blocked.has(ev.batch)) continue;
    try {
      const r = await request("actions/" + (ev.action || "sync"), ev);
      if (!r.ok || r.id !== ev.id) throw Error("缺少有效回执");
      if (r.reversed)
        context.error =
          ev.batch + " · " + ev.lot + " 的离线扫码已撤销，请核实原设备线边实物";
      await acknowledge(ev, r);
    } catch (e) {
      if (!(e instanceof ApiError) || ![409, 422].includes(e.status)) throw e;
      if (!ev.action) await stopGrant(ev.grant);
      blocked.add(ev.batch);
      context.error = ev.batch + " 补传待复核 · " + e.message;
    }
  }
}
