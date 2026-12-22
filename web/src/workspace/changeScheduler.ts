// Keep at most one scheduled read and one trailing refresh during a burst.
export function changeScheduler(read: () => Promise<unknown>, delay = 200) {
  let timer: ReturnType<typeof setTimeout> | undefined;
  let closed = false;
  let running = false;
  let dirty = false;

  function changed() {
    if (closed) return;
    dirty = true;
    if (timer !== undefined || running) return;
    timer = setTimeout(async () => {
      timer = undefined;
      running = true;
      dirty = false;
      try {
        await read();
      } finally {
        running = false;
        if (dirty) changed();
      }
    }, delay);
  }
  function dispose() {
    closed = true;
    clearTimeout(timer);
  }
  return { changed, dispose };
}
