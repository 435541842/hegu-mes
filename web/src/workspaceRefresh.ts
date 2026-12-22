import { mergeWorkspace } from './workspace/snapshot';
import { request, type Row } from "./api";

export type HistoryPage = { search: string; status: string; anchors: string[] };
export const firstPage = (): HistoryPage => ({
  search: "",
  status: "",
  anchors: [],
});

export async function readWorkspace(
  current: Row,
  page: HistoryPage,
  dashboard: boolean,
  signal?: AbortSignal,
) {
  const query = new URLSearchParams({ compact: "1", rows: "1" });
  if (dashboard) query.set("dashboard", "1");
  if (page.search) query.set("batchQ", page.search);
  if (page.status) query.set("batchState", page.status);
  if (page.anchors.length) query.set("batchBefore", page.anchors.at(-1)!);
  const path = "state?" + query;
  const patch = await request(path, undefined, current.cursor, signal);
  const merged = mergeWorkspace(current, patch);
  if (merged) return merged;
  // Never apply a range against a different snapshot, including after failover.
  const full = await request(path, undefined, undefined, signal);
  if (full.partial) throw Error("工作台快照不完整");
  return full;
}

// Archive pages, personnel and audit trails aren't required for on-site scanning.
export function offlineState(data: Row, session: Row) {
  const pending = new Set((data.grants || []).map((g: Row) => g.allocation));
  const codes = new Set(
    data.batches
      .filter((b: Row) => b.state === "生产中")
      .map((b: Row) => b.code),
  );
  for (const a of data.allocations) if (pending.has(a.id)) codes.add(a.batch);
  const batches = data.batches.filter((b: Row) => codes.has(b.code));
  const orders = new Set(batches.map((b: Row) => b.wo));
  const local: Row = {
    ...data,
    batches,
    orders: data.orders.filter((o: Row) => orders.has(o.code)),
    owner: session.user,
    roleKey: session.roleKey,
    people: null,
    events: data.events || [],
    jobs: [],
    shipments: [],
    counts: [],
    partners: [],
    batchPage: undefined,
    cursor: undefined,
  };
  for (const k of [
    "allocations",
    "checks",
    "reports",
    "totals",
    "usage",
    "inputs",
  ])
    local[k] = (data[k] || []).filter((r: Row) => codes.has(r.batch));
  return local;
}
