import { computed, ref, onScopeDispose, type Ref } from 'vue';
import { ApiError, request, terminal, type Row } from '../api';
import { readQueue, syncQueue } from '../offlineQueue';
import { capGrants, holdLocal, removeReviewed } from '../offlineLedger';
import { download } from '../excel';

interface Context {
  session: Ref<Row>;
  device: Ref<string>;
  selected: Ref<string>;
  offline: Ref<boolean>;
  onsite: Readonly<Ref<boolean>>;
  error: Ref<string>;
  rows: (kind: string) => Row[];
  reload: () => Promise<boolean | undefined>;
  logged: Ref<boolean>;
  activeLine: Readonly<Ref<number | undefined>>;
  canCleanQueue: Readonly<Ref<boolean>>;
  batch: (code: string) => Row | undefined;
  orderOf: (batch: Row) => Row | undefined;
  toast: (message: string) => void;
}

export function useOfflineProduction({
  session,
  device,
  selected,
  offline,
  onsite,
  error,
  rows,
  reload,
  logged,
  activeLine,
  canCleanQueue,
  batch,
  orderOf,
  toast,
}: Context) {
  const queue = ref<Row[]>([]);
  const pending = ref(false);
  const allGrants = computed<Row[]>(() =>
    rows('grants')
      .map((g) => ({
        ...g,
        a: rows('allocations').find(
          (a) => a.batch === selected.value && a.id === g.allocation,
        ),
      }))
      .filter((g) => g.a),
  );
  const myGrants = computed(() =>
    allGrants.value.filter(
      (g) =>
        g.a.device === device.value &&
        g.local &&
        g.owner_login === session.value.user,
    ),
  );
  const stopped = ref<string[]>(
    JSON.parse(localStorage.getItem('stopped') || '[]'),
  );
  function syncStops(ev: StorageEvent) {
    if (ev.key === 'stopped') stopped.value = JSON.parse(ev.newValue || '[]');
  }
  window.addEventListener('storage', syncStops);
  onScopeDispose(() => window.removeEventListener('storage', syncStops));
  async function stopLot(g: Row) {
    if (!confirm('收到现场冻结通知？确认后本机立即停用此批物料，需主管核账。'))
      return;
    await holdMatching((a) => a.lot === g.a.lot);
  }
  async function stopLocalLine() {
    const line = activeLine.value;
    if (
      !line ||
      !confirm(
        '确认本机停止该线所有离线投料？请立即停工并电话通知主管，复网后核账。',
      )
    )
      return;
    await holdMatching((a) => {
      const b = batch(a.batch);
      return !!b && orderOf(b)?.line === line;
    });
  }
  async function holdMatching(matches: (a: Row) => boolean) {
    const holds = rows('grants')
      .filter(
        (x) =>
          x.local &&
          x.owner_login === session.value.user &&
          !stopped.value.includes(x.id),
      )
      .map(
        (x): Row => ({
          ...x,
          a: rows('allocations').find((a) => a.id === x.allocation),
        }),
      )
      .filter((x) => x.a && matches(x.a));
    if (!holds.length) return;
    stopped.value = [...new Set([...stopped.value, ...holds.map((x) => x.id)])];
    try {
      localStorage.setItem('stopped', JSON.stringify(stopped.value));
    } catch {
      error.value = '浏览器存储不可用，请立即停投并联系主管';
    }
    try {
      await holdLocal(
        holds.map((g) => ({
          action: 'hold',
          id: crypto.randomUUID(),
          grant: g.id,
          terminal,
          user: session.value.user,
          device: g.a.device,
          batch: g.a.batch,
          lot: g.a.lot,
          occurred: new Date().toISOString(),
        })),
      );
      await refreshQueue();
      toast('本机已停用 ' + holds.length + ' 项授权，请现场核账');
      if (!offline.value) await flush();
    } catch {
      error.value = '本机已停用，停用通知未能保存，请联系现场主管核账';
    }
  }
  const cleaning = ref(false);
  async function closedRecords(records: Row[]) {
    const result: Row[] = [];
    for (let i = 0; i < records.length; i += 200) {
      const slice = records.slice(i, i + 200);
      const { closed } = await request('offline/closed', {
        records: slice.map(({ grant, batch, device, lot, user, action }) => ({
          grant,
          batch,
          device,
          lot,
          user,
          action,
        })),
      });
      result.push(...slice.filter((_, index) => closed.includes(index)));
    }
    return result;
  }
  async function clearReviewed() {
    if (cleaning.value) return;
    cleaning.value = true;
    try {
      await exportReviewed();
    } catch (e: any) {
      error.value = e.message || '核实授权失败，本机记录未清理';
    } finally {
      cleaning.value = false;
    }
  }
  async function exportReviewed() {
    if (offline.value || !canCleanQueue.value) {
      error.value = '需管理员或授权主管联网核对';
      return;
    }
    if (
      !(await reload()) ||
      offline.value ||
      !logged.value ||
      !canCleanQueue.value
    )
      return;
    await refreshQueue();
    const reviewed = await closedRecords(
      queue.value.filter((ev) => ev.grant && ev.terminal === terminal),
    );
    if (!reviewed.length) {
      error.value = '请先完成异常授权核账';
      return;
    }
    download('现场复核原始记录', [
      ['操作号', '批次', '时间', '设备', '类型', '物料', '数量', '授权号'],
      ...reviewed.map((e) => [
        e.id,
        e.batch,
        e.occurred,
        e.device,
        e.action || 'sync',
        e.lot,
        e.qty,
        e.grant,
      ]),
    ]);
    if (
      !confirm(
        '请确认原始记录已下载并核对主管处置流水，必要时人工补报。确认清理 ' +
          reviewed.length +
          ' 条已关闭授权的本机记录？',
      )
    )
      return;
    // Recheck the session and scope after the operator has reviewed the export.
    const verified = await closedRecords(reviewed);
    if (
      verified.length !== reviewed.length ||
      !canCleanQueue.value ||
      offline.value
    )
      throw new ApiError('授权范围已变化，请重新核实');
    await removeReviewed(verified);
    await refreshQueue();
  }
  async function refreshQueue() {
    queue.value = await readQueue();
  }
  async function flush() {
    if (!onsite.value || pending.value || offline.value || !logged.value)
      return;
    pending.value = true;
    try {
      await refreshQueue();
      await syncQueue(queue.value, {
        user: () => session.value.user,
        device: () => device.value,
        stopped: () => stopped.value,
        set error(value: string) {
          error.value = value;
        },
      });
    } catch (e: any) {
      error.value = '补传待复核 · ' + e.message;
    } finally {
      try {
        await refreshQueue();
        await capGrants(rows('grants'));
        await reload();
      } catch (e: any) {
        error.value = '补传后刷新失败，请核对本机记录 · ' + e.message;
      } finally {
        pending.value = false;
      }
    }
  }
  return {
    queue,
    pending,
    stopped,
    allGrants,
    myGrants,
    cleaning,
    clearReviewed,
    stopLocalLine,
    stopLot,
    refreshQueue,
    flush,
  };
}
