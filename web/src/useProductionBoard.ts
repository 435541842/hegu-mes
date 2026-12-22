import { computed, onBeforeUnmount, ref, watch } from "vue";
import { request, type Row } from "./api";

export function useProductionBoard(props: {
  clock?: string;
  offline: boolean;
}) {
  const data = ref<Row>(),
    error = ref(""),
    loading = ref(false);
  const tick = ref(Date.now()),
    received = ref(0);
  // A factory LAN may reach MES even if the browser reports no Internet.
  const offline = computed(() => props.offline);
  const stale = computed(
    () =>
      offline.value ||
      !!error.value ||
      (!!data.value && tick.value - received.value >= 30000),
  );
  const time = computed(() =>
    data.value
      ? Date.parse(data.value.now) + Math.max(0, tick.value - received.value)
      : 0,
  );
  let dirty = false,
    disposed = false,
    scheduled = 0,
    lastStart = 0,
    epoch = 0;
  function schedule(force = false) {
    if (disposed || document.hidden || offline.value) return;
    if (loading.value) {
      dirty = true;
      return;
    }
    if (scheduled && !force) return;
    clearTimeout(scheduled);
    scheduled = window.setTimeout(
      refresh,
      force ? 0 : Math.max(0, 2000 - (performance.now() - lastStart)),
    );
  }
  async function refresh() {
    scheduled = 0;
    if (disposed || offline.value || document.hidden) return;
    lastStart = performance.now();
    loading.value = true;
    const generation = epoch;
    try {
      const next = await request("production-board");
      if (disposed || generation !== epoch || offline.value) return;
      if (!Array.isArray(next.lines) || !Number.isFinite(Date.parse(next.now)))
        throw Error("看板快照不完整");
      data.value = next;
      tick.value = received.value = Date.now();
      error.value = "";
    } catch (e: any) {
      if (disposed) return;
      if ([401, 403].includes(e.status)) data.value = undefined;
      error.value = e.message || "获取数据失败";
    } finally {
      loading.value = false;
      if (dirty) {
        dirty = false;
        schedule();
      }
    }
  }
  watch(
    () => props.clock,
    () => schedule(),
  );
  watch(
    offline,
    (v) => {
      if (v) {
        ++epoch;
        error.value = "连接中断";
      } else schedule(true);
    },
    { immediate: true },
  );
  function resume() {
    if (document.hidden) return;
    tick.value = Date.now();
    schedule(true);
  }
  document.addEventListener("visibilitychange", resume);
  const interval = window.setInterval(() => {
    tick.value = Date.now();
    if (performance.now() - lastStart >= 15000 && !loading.value) schedule();
  }, 1000);
  onBeforeUnmount(() => {
    disposed = true;
    clearInterval(interval);
    clearTimeout(scheduled);
    document.removeEventListener("visibilitychange", resume);
  });
  const lines = computed<Row[]>(() =>
    (data.value?.lines || []).map((l: Row) => {
      const risks = Object.entries(l.risks).map(
        ([name, n]) => name + (Number(n) > 1 ? " ×" + n : ""),
      );
      const alerts = [...risks, ...l.reminders];
      if (l.andon)
        alerts.unshift(
          "安灯 · " +
            l.andon.kinds.join("、") +
            " " +
            l.andon.total +
            " 单" +
            (l.andon.late ? " · 超时 " + l.andon.late : ""),
        );

      const confirmed = l.day + l.night;
      const remaining = l.stop ? Date.parse(l.stop.due) - time.value : 0;
      const priority = l.stop
        ? remaining <= 0
          ? 0
          : l.stop.pending
            ? 1
            : 2
        : l.andon?.late
          ? 2.5
          : risks.length || l.andon
            ? 3
            : alerts.length
              ? 4
              : 5;
      return {
        ...l,
        risks,
        alerts,
        confirmed,
        current: data.value?.shift === "白班" ? l.day : l.night,
        remaining,
        priority,
        progress: l.plan ? Math.round((100 * confirmed) / l.plan) : null,
        status: l.stop
          ? l.stop.pending
            ? "待复产审批"
            : "已停线"
          : l.batch
            ? "生产中"
            : l.plan
              ? "有计划"
              : "空闲",
      };
    }),
  );
  return { data, error, loading, stale, time, lines, schedule };
}
