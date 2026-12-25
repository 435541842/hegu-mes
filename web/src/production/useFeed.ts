import { scanDenial } from './offlinePolicy';
import { computed, ref, nextTick, watch, type Ref } from 'vue';
import { ApiError, db, request, terminal, type Row } from '../api';
import { enqueueScan } from '../offlineLedger';

interface Context {
  session: Ref<Row>;
  device: Ref<string>;
  selected: Ref<string>;
  offline: Ref<boolean>;
  onsite: Readonly<Ref<boolean>>;
  error: Ref<string>;
  rows: (kind: string) => Row[];
  reload: () => Promise<boolean | undefined>;
  s: Ref<Row>;
  page: Ref<string>;
  busy: Ref<boolean>;
  wrongLine: Readonly<Ref<boolean>>;
  deviceFault: Readonly<Ref<Row | undefined>>;
  qualityWarning: Readonly<Ref<string>>;
  active: Readonly<Ref<Row | undefined>>;
  myGrants: Readonly<Ref<Row[]>>;
  stopped: Ref<string[]>;
  queue: Ref<Row[]>;
  refreshQueue: () => Promise<void>;
  allowed: (code: string) => boolean;
  lot: (code: string) => Row | undefined;
  material: (code: string) => string;
}

export function useFeed({
  session,
  device,
  selected,
  offline,
  onsite,
  error,
  rows,
  reload,
  s,
  page,
  busy,
  wrongLine,
  deviceFault,
  qualityWarning,
  active,
  myGrants,
  stopped,
  queue,
  refreshQueue,
  allowed,
  lot,
  material,
}: Context) {
  const barcode = ref('');
  const scan = ref<HTMLInputElement>();
  const feedMsg = ref('');
  const failed = ref(false);
  const largeScan = ref(localStorage.getItem('largeScan') === '1');
  function toggleLarge() {
    largeScan.value = !largeScan.value;
    localStorage.setItem('largeScan', largeScan.value ? '1' : '0');
    nextTick(() => scan.value?.focus());
  }
  const scanClock = ref(Date.now());
  function grantTime(g: Row) {
    const seconds = Math.ceil((Date.parse(g.expires) - scanClock.value) / 1000);
    return seconds > 0
      ? '余 ' +
          Math.floor(seconds / 60) +
          ':' +
          String(seconds % 60).padStart(2, '0')
      : '已过期';
  }
  watch(device, (v) => {
    localStorage.setItem('device', v);
    barcode.value = '';
    feedMsg.value = '';
  });
  watch(selected, (v) => {
    localStorage.setItem('currentBatch', v);
    barcode.value = '';
    feedMsg.value = '';
  });
  const uncertain = ref<Row>();
  const scanRecords = ref<Row[]>([]);
  const recentScans = computed(() =>
    scanRecords.value
      .filter((r) => r.batch === selected.value && r.device === device.value)
      .slice(0, 4),
  );
  const gunMode = ref(localStorage.getItem('gunMode') === '1');
  function toggleGun() {
    gunMode.value = !gunMode.value;
    localStorage.setItem('gunMode', gunMode.value ? '1' : '0');
    scan.value?.blur();
    nextTick(() => scan.value?.focus());
  }
  function showScan(ev: Row, status: string) {
    scanRecords.value = [
      {
        ...ev,
        status,
        failed: failed.value,
        time: new Date().toLocaleTimeString('zh-CN', { hour12: false }),
      },
      ...scanRecords.value.filter((x) => x.id !== ev.id),
    ].slice(0, 12);
    if (navigator.vibrate)
      navigator.vibrate(failed.value ? [140, 60, 140] : 45);
  }
  function remaining(g: Row) {
    return Math.max(
      0,
      Math.min(g.qty, g.offlineCap ?? 0) -
        queue.value.filter((q) => !q.action && q.grant === g.id).length,
    );
  }
  async function rememberScan(ev: Row) {
    const tx = (await db).transaction('cache', 'readwrite');
    const pending = await tx.store.get('scan-pending');
    if (pending) {
      uncertain.value = pending;
      throw new ApiError('请先核对上一笔扫码回执');
    }
    const original = { user: session.value.user, ev };
    await tx.store.add(original, 'scan-pending');
    await tx.done;
    uncertain.value = original;
  }
  async function forgetScan(id: string) {
    const tx = (await db).transaction('cache', 'readwrite');
    const pending = await tx.store.get('scan-pending');
    if (pending?.ev.id === id) await tx.store.delete('scan-pending');
    await tx.done;
    uncertain.value = await (await db).get('cache', 'scan-pending');
  }
  async function verifyScan() {
    if (!uncertain.value || busy.value) return;
    const { user, ev } = uncertain.value;
    if (user !== session.value.user) {
      error.value = '请切换至原账号 ' + user + ' 核对';
      return;
    }
    busy.value = true;
    try {
      const r = await request('actions/checkfeed', ev);
      if (r.id !== ev.id || typeof r.recorded !== 'boolean')
        throw Error('核对回执无效');
      await forgetScan(ev.id);
      await reload();
      failed.value = !r.recorded;
      feedMsg.value =
        ev.batch +
        ' · ' +
        ev.lot +
        (r.reversed
          ? ' 该笔已由主管或管理员撤销，物料已回补，请勿重扫'
          : r.recorded
            ? ' 已扣库存，请勿重扫'
            : ' 未扣库存，原操作号已失效。请核实实物后重新扫码');
      showScan(ev, r.reversed ? '已撤销' : r.recorded ? '已入账' : '未入账');
      if (page.value !== 'feed' || selected.value !== ev.batch)
        error.value = feedMsg.value;
    } catch (e: any) {
      error.value = '回执仍未确认 · ' + e.message;
    } finally {
      busy.value = false;
    }
  }
  async function feed(measurement?: {
    reading: Row;
    quantity: number;
    stockUnit: string;
    batch: string;
    lot: string;
    device: string;
  }) {
    if (!allowed('feed')) return;
    if (!onsite.value) return;
    const code = barcode.value.trim();
    if (
      !code ||
      busy.value ||
      !selected.value ||
      uncertain.value ||
      wrongLine.value ||
      deviceFault.value ||
      qualityWarning.value
    )
      return;
    if (
      measurement &&
      (offline.value ||
        measurement.batch !== selected.value ||
        measurement.lot !== code ||
        measurement.device !== device.value)
    )
      return;
    const ev = {
      terminal,
      id: crypto.randomUUID(),
      device: device.value,
      lot: code,
      qty: measurement?.quantity ?? 1,
      ...(measurement ? { weighing: measurement.reading } : {}),
      batch: selected.value,
    };
    busy.value = true;
    failed.value = false;
    try {
      if (offline.value) {
        const g = myGrants.value.find(
          (g) =>
            g.a.lot === code && !g.blocked && !stopped.value.includes(g.id),
        );
        const denial = scanDenial(
          g,
          active.value,
          lot(code),
          s.value.now,
          Date.now(),
        );
        if (!g || denial) throw new ApiError(denial);
        await enqueueScan(
          {
            ...ev,
            grant: g.id,
            occurred: new Date().toISOString(),
            user: session.value.user,
          },
          g,
        );
        await refreshQueue();
        feedMsg.value = code + ' · 已暂存 1 件 · 待上传 · 余量 ' + remaining(g);
        showScan(ev, '已暂存');
      } else {
        if (
          myGrants.value.some(
            (g) =>
              g.a.lot === code && (stopped.value.includes(g.id) || g.blocked),
          )
        )
          throw new ApiError('现场已停用，请主管核账');
        await rememberScan(ev);
        try {
          const receipt = await request('actions/feed', ev);
          if (receipt.id !== ev.id || !receipt.ok) throw Error('缺少有效回执');
          if (receipt.reversed)
            throw new ApiError('该笔已撤销，请核实实物，勿重新投料', 409);
        } catch (e) {
          if (e instanceof ApiError && [409, 422].includes(e.status))
            await forgetScan(ev.id);
          throw e;
        }
        await forgetScan(ev.id);
        feedMsg.value =
          code +
          ' · ' +
          material(lot(code)?.material) +
          (measurement
            ? ' · 称量入账 ' +
              measurement.quantity +
              ' ' +
              measurement.stockUnit
            : ' · 成功投料 1 ' +
              (rows('materials').find((m) => m.code === lot(code)?.material)
                ?.unit || '包'));
        showScan(ev, '已入账');
        await reload();
      }
    } catch (e: any) {
      failed.value = true;
      feedMsg.value =
        e instanceof ApiError ? e.message : '结果未知，请先核对流水';
      showScan(ev, uncertain.value ? '待核对' : '已拦截');
      if ('speechSynthesis' in window)
        speechSynthesis.speak(new SpeechSynthesisUtterance(feedMsg.value));
    } finally {
      busy.value = false;
      barcode.value = '';
      nextTick(() => scan.value?.focus());
    }
  }
  return {
    barcode,
    scan,
    feedMsg,
    failed,
    largeScan,
    toggleLarge,
    scanClock,
    grantTime,
    uncertain,
    recentScans,
    gunMode,
    toggleGun,
    remaining,
    verifyScan,
    feed,
  };
}
