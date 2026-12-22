import type { Row } from '../api';

// Superseded reads may be cancelled. This controller must never own a write request.
export class SnapshotReads {
  private active?: AbortController;
  begin() {
    this.cancel();
    this.active = new AbortController();
    return this.active.signal;
  }
  finish(signal: AbortSignal) {
    if (this.active?.signal === signal) this.active = undefined;
  }
  cancel() {
    this.active?.abort();
    this.active = undefined;
  }
}

export function mergeWorkspace(current: Row, patch: Row): Row | null {
  const { delta, baseCursor, ...data } = patch;
  if (!patch.partial) return data;
  if (!current.cursor || ((delta || baseCursor !== undefined) && baseCursor !== current.cursor)) return null;
  const next = { ...current, ...data };
  for (const key of Object.keys(delta || {})) {
    const old = current[key] ?? [];
    if (!Array.isArray(old) || !Array.isArray(delta[key])) return null;
    const rows: Row[] = [];
    for (const part of delta[key]) {
      if (!Array.isArray(part)) {
        if (!part || typeof part !== "object") return null;
        rows.push(part);
        continue;
      }
      const [offset, count] = part;
      if (
        part.length !== 2 ||
        !Number.isSafeInteger(offset) ||
        !Number.isSafeInteger(count) ||
        offset < 0 ||
        count < 1 ||
        offset + count > old.length
      )
        return null;
      for (let i = offset; i < offset + count; i++) rows.push(old[i]);
    }
    next[key] = rows;
  }
  return next;
}
