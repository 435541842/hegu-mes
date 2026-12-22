<script setup lang="ts">
import { ref, computed, watch, onBeforeUnmount, nextTick } from 'vue';
import {
  RefreshCw,
  ScanLine,
  Plus,
  X,
  Boxes,
  MapPin,
  ClipboardCheck,
  Truck,
  BellRing,
} from 'lucide-vue-next';
import { actions, request, terminal, fmt, date, type Row } from './api';
const props = defineProps<{
  shortcut?: Row;
  session: Row;
  device: string;
  onsite: boolean;
  offline: boolean;
}>();
const emit = defineEmits(['reload', 'toast', 'label']);
const tabs: Row = {
  staging: '暂存与上架',
  map: '库位地图',
  supply: '智能补货',
  tasks: '仓储任务',
  pallets: '托盘库存',
  picking: '拣货路径',
  cycle: '循环盘点',
  bins: '库位管理',
  capacity: '容量分析',
  turnover: '物料周转',
  history: '作业流水',
};
const tips: Row = {
  map: '按仓库、仓区、区域和货架排列，点击库位查看托盘。每页显示 40 个库位。',
  contents: '仅显示当前库位的托盘。',
  supply:
    '可用量不含冻结、过期、待复核及任务占用。低于或等于下限时从同仓同仓区推荐一整托，补后可能超过目标量。',
  tasks:
    '网关回报不改变库存。AGV 移库和电子标签拣货均须复扫确认。异常时请先停止现场作业、核对实物。',
  staging:
    '暂存量为仓内余额减已上架量。优先推荐同批库位，其次按路径和空位选择。',
  picking:
    '按品种和发料策略排序，同批按仓库及路径顺序拣货。下架后继续办理发料或出货。',
  cycle:
    '按下次盘点日期排序，可随时提前盘点物料。差异请另一位有权人员在批次库存复核。',
  turnover:
    '最近 30 个自然日，含今天。周转次数按净发料量除以日均仓存计算，零均存不计算。',
  bins: '库位码全厂唯一。路径号越小越靠前。停用前请清空托盘。',
  capacity: '按已启用库位统计。一个托盘占一个托位，暂存区不占托位。',
  history: '查询托盘的上下架、调拨、盘点与复核记录。',
  pallets: '每个托盘对应一个批号。移库限同一仓区，可跨仓库调拨。',
};
const tab = ref<string>(props.shortcut?.tab || 'staging'),
  data = ref<Row>({}),
  q = ref<string>(props.shortcut?.scan || ''),
  page = ref(0),
  loading = ref(false),
  error = ref('');
const op = ref(''),
  form = ref<Row>({}),
  target = ref<Row>({}),
  dialog = ref<HTMLDialogElement>(),
  failure = ref(''),
  busy = ref(false),
  retry = ref<Row>();
const rows = computed<Row[]>(() => data.value.rows || []);
const search = computed(() =>
  tab.value === 'tasks'
    ? '任务号、状态、托盘或通道'
    : tab.value === 'supply'
      ? '物料、仓库或拣货位'
      : ['map', 'bins'].includes(tab.value)
        ? '扫描库位码或输入仓库名'
        : tab.value === 'capacity'
          ? '仓库或仓区'
          : tab.value === 'turnover'
            ? '物料编码或名称'
            : tab.value === 'staging'
              ? '扫描批号或输入品名'
              : '扫描托盘、库位或批号',
);
function may(k: string) {
  if (!props.onsite && !['wmsRule', 'wmsBin'].includes(k)) return false;
  if (props.session.can) return props.session.can(k);
  return (
    props.session.roleKey === 'admin' ||
    props.session.roleKey ===
      (['wmsBin', 'wmsRule', 'wmsCancel'].includes(k) ? 'leader' : 'warehouse')
  );
}
const racks = computed(() => {
  const groups = new Map<string, Row[]>();
  for (const row of rows.value) {
    const name = [row.warehouse, row.zone, row.area, row.rack].join(' / ');
    if (!groups.has(name)) groups.set(name, []);
    groups.get(name)!.push(row);
  }
  return Array.from(groups);
});
const tile = (b: Row) =>
  !b.enabled
    ? '停用'
    : b.blocked_count
      ? '受限'
      : b.held
        ? '预留'
        : !b.available
          ? '满位'
          : b.used
            ? '在用'
            : '空闲';
let token = 0,
  timer = 0;
async function read() {
  clearTimeout(timer);
  const id = ++token;
  if (props.offline) {
    loading.value = false;
    return;
  }
  loading.value = true;
  try {
    const result = await request(
      'wms?' +
        new URLSearchParams({
          section: tab.value,
          q: q.value,
          page: String(page.value),
        }),
    );
    if (token === id) {
      data.value = result;
      error.value = '';
    }
  } catch (e: any) {
    if (token === id) {
      data.value = {};
      error.value = e.message;
    }
  } finally {
    if (token === id) loading.value = false;
  }
}
function go(k: string, filter = '') {
  q.value = filter;
  tab.value = k;
  page.value = 0;
  data.value = {};
  read();
}
watch(
  q,
  () => {
    ++token;
    clearTimeout(timer);
    page.value = 0;
    timer = window.setTimeout(read, 200);
  },
  { flush: 'sync' },
);
watch(() => props.offline, read, { immediate: true });
const poll = window.setInterval(() => {
  if (
    ['tasks', 'supply', 'map'].includes(tab.value) &&
    !document.hidden &&
    !dialog.value?.open &&
    !loading.value &&
    !props.offline
  )
    read();
}, 10000);
onBeforeUnmount(() => {
  clearInterval(poll);
  ++token;
  clearTimeout(timer);
});
function open(k: string, r: Row = {}) {
  if (!may(k) || props.offline || busy.value) return;
  target.value = r;
  op.value = k;
  retry.value = undefined;
  failure.value = '';
  const record =
    k === 'wmsRule'
      ? {
          bin: r.code,
          material: r.material || '',
          minimum: r.minimum ?? 0,
          target: r.target ?? undefined,
          enabled: r.replenishing ?? true,
          revision: r.rule_revision || 0,
        }
      : k === 'wmsCancel'
        ? { task: r.task, verified: false }
        : k === 'wmsBin'
          ? {
              bin: r.code || '',
              warehouse: r.warehouse || '',
              zone: r.zone || '原料库',
              area: r.area || '',
              rack: r.rack || '',
              slots: r.slots ?? 4,
              route: r.route ?? 1,
              cycle: r.cycle ?? 30,
              enabled: r.enabled ?? true,
              revision: r.revision || 0,
            }
          : {
              lot: r.kind === '物料' ? r.source : undefined,
              batch: r.kind === '成品' ? r.source : undefined,
              revision: r.revision || 0,
              qty:
                k === 'wmsCount'
                  ? undefined
                  : k === 'wmsPut'
                    ? r.staging
                    : r.qty,
              task: r.task,
              channel:
                k === 'wmsTask' ? (r.suggested ? 'AGV' : 'RFID') : undefined,
              pallet: '',
            };
  form.value = {
    id: crypto.randomUUID(),
    terminal,
    device: props.device,
    note: '',
    ...record,
  };
  nextTick(() => {
    dialog.value?.showModal();
    dialog.value
      ?.querySelector<HTMLInputElement>('input:not(:disabled)')
      ?.focus();
  });
}
function advance(e: KeyboardEvent) {
  const fields = Array.from(
    dialog.value?.querySelectorAll<HTMLInputElement>('input:not(:disabled)') ||
      [],
  );
  fields[fields.indexOf(e.target as HTMLInputElement) + 1]?.focus();
}
function close() {
  if (!busy.value) {
    dialog.value?.close();
    op.value = '';
    retry.value = undefined;
  }
}
async function save() {
  const k = op.value,
    r = target.value,
    f = form.value;
  if (busy.value || props.offline || !may(k)) return;
  if (
    !['wmsRule', 'wmsBin', 'wmsCancel', 'wmsPut'].includes(k) &&
    (f.pallet !== r.code || f.origin !== r.bin)
  ) {
    failure.value = '托盘码或原库位与选中记录不符，请重新扫描';
    return;
  }
  if (
    (k === 'wmsMove' || f.channel === 'AGV') &&
    (r.destination || r.suggested) &&
    f.destination !== (r.destination || r.suggested)
  ) {
    failure.value = '请复扫建议或任务指定的目标库位';
    return;
  }
  const payload = retry.value || { ...f };
  busy.value = true;
  failure.value = '';
  try {
    const res = await request('actions/' + k, payload);
    if (!res.ok || res.id !== payload.id) throw Error('回执不匹配');
    busy.value = false;
    close();
    emit(
      'toast',
      actions[k] +
        ' · ' +
        (res.status || res.pallet || payload.bin || payload.task),
    );
    if (k === 'wmsBin') go('bins', payload.bin);
    else if (k === 'wmsRule')
      go(payload.enabled ? 'supply' : 'bins', payload.bin);
    else if (k === 'wmsTask' || payload.task)
      go('tasks', payload.task || res.task);
    else if (k === 'wmsPick' || k === 'wmsCount') go('history', payload.pallet);
    else go('pallets', payload.pallet);
    emit('reload');
  } catch (e: any) {
    if (!e.status || e.status >= 500) {
      retry.value = payload;
      failure.value = '回执未确认，请用原操作号重试。';
    } else {
      failure.value = e.message;
      retry.value = undefined;
    }
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <section class="fin storage">
    <div class="spreadline">
      <div>
        <h1>智能仓储</h1>
        <p>
          库位、托盘与拣货 ·
          {{ data.method === 'FIFO' ? '先进先出' : '近效期优先' }}
        </p>
      </div>
      <div class="inlineops">
        <button class="btn" @click="read" :disabled="offline || loading">
          <RefreshCw :size="15" />刷新
        </button>
        <button
          v-if="may('wmsBin')"
          class="primary"
          @click="open('wmsBin')"
          :disabled="offline"
        >
          <Plus :size="16" />新增库位
        </button>
      </div>
    </div>
    <div class="overview">
      <button @click="go('pallets')">
        <Boxes />在库托盘<b>{{ fmt(data.used) }}</b>
      </button>
      <button @click="go('capacity')">
        <MapPin />空闲托位<b
          >{{ fmt(data.slots - data.used - data.held) }}
          <small>/ {{ fmt(data.slots) }}</small></b
        >
      </button>
      <button @click="go('cycle')">
        <ClipboardCheck />到期盘点<b>{{ fmt(data.due) }}</b>
      </button>
      <button @click="go('supply')">
        <BellRing />低库存拣货位<b :class="{ warn: data.low }">{{
          fmt(data.low)
        }}</b>
      </button>
      <button @click="go('tasks')">
        <Truck />未结任务<b>{{ fmt(data.jobs) }}</b>
      </button>
    </div>
    <div class="switcher">
      <button
        v-for="(title, key) in tabs"
        :key="key"
        :class="{ chosen: key === tab }"
        @click="go(String(key))"
      >
        {{ title }}
      </button>
    </div>
    <div class="spreadline">
      <button v-if="tab === 'contents'" class="btn" @click="go('map')">
        返回地图 · {{ q }}
      </button>
      <label v-else class="filterbox"
        ><ScanLine :size="19" /><input
          v-model.trim="q"
          type="search"
          maxlength="120"
          :placeholder="search"
          @keydown.enter.prevent="read" /></label
      ><small>第 {{ page + 1 }} 页</small>
    </div>
    <p>{{ tips[tab] }}</p>
    <p v-if="error || offline" class="warning">
      {{ offline ? '仓储作业须联网，恢复后请重新核实实物。' : error }}
    </p>
    <div v-if="!rows.length && !error" class="blank">
      {{
        loading
          ? '正在读取库存…'
          : tab === 'supply'
            ? '暂无匹配规则，请在库位管理中设置物料拣货位。'
            : tab === 'map'
              ? '暂无匹配库位，请先在库位管理中登记。'
              : '暂无匹配记录'
      }}
    </div>
    <template v-if="tab === 'map' && rows.length">
      <div class="legend">
        <span
          v-for="s in ['空闲', '在用', '满位', '预留', '受限', '停用']"
          :key="s"
          :data-state="s"
          >{{ s }}</span
        >
      </div>
      <article class="rack" v-for="[title, bins] of racks" :key="title">
        <div class="spreadline">
          <b>{{ title }}</b
          ><small>本页 {{ bins.length }} 个库位</small>
        </div>
        <div class="tiles">
          <button
            v-for="b in bins"
            :key="b.code"
            :data-state="tile(b)"
            @click="go('contents', b.code)"
          >
            <b>{{ b.code }}</b
            ><span>{{ tile(b) }} · {{ b.used }} / {{ b.slots }}</span>
            <small>{{
              b.replenishing ? '拣货 · ' + b.material : '路径 ' + b.route
            }}</small>
            <small v-if="b.held">已预留 {{ b.held }} 托位</small>
          </button>
        </div>
      </article>
    </template>
    <article
      v-for="r in tab === 'map' ? [] : rows"
      :key="
        r.task ||
        r.operation ||
        r.code ||
        [r.kind, r.source, r.warehouse, r.zone].join('-')
      "
    >
      <template v-if="tab === 'supply'">
        <div class="spreadline">
          <b>{{ r.code }} · {{ r.name }} / {{ r.material }}</b>
          <strong :class="{ warn: r.low }"
            >{{ r.low ? '低库存' : '正常' }} · 可用 {{ fmt(r.balance) }}
            {{ r.unit }}</strong
          >
        </div>
        <p>
          {{ r.warehouse }} / {{ r.area }} / {{ r.rack }} · 下限
          {{ r.minimum }} · 目标 {{ r.target }} · 受限或占用
          {{ r.blocked_qty }} {{ r.unit }}
        </p>
        <div class="meter">
          <div
            :style="{
              width: Math.min(100, (100 * r.balance) / r.target) + '%',
            }"
          ></div>
        </div>
        <div class="path" v-if="r.low">
          <b>缺口 {{ fmt(r.gap) }} {{ r.unit }}</b>
          <template v-if="r.suggestion"
            ><span>{{ r.suggestion.bin }} → {{ r.code }}</span>
            <span
              >{{ r.suggestion.code }} · 整托 {{ r.suggestion.qty }}
              {{ r.unit }} · 有效至 {{ r.suggestion.expires }}</span
            ></template
          >
          <span v-else>{{
            r.held
              ? '已有在途任务'
              : !r.available
                ? '无空托位，请先整理拣货位'
                : '暂无可调托盘，请核查暂存或采购到货'
          }}</span>
        </div>
        <div class="inlineops ops">
          <button
            v-if="r.suggestion && may('wmsMove')"
            class="primary"
            :disabled="offline"
            @click="open('wmsMove', r.suggestion)"
          >
            扫码补货
          </button>
          <button
            v-if="r.suggestion && may('wmsTask')"
            class="btn"
            :disabled="offline"
            @click="open('wmsTask', r.suggestion)"
          >
            AGV 补货
          </button>
          <button
            class="link"
            v-if="may('wmsRule')"
            :disabled="offline"
            @click="open('wmsRule', r)"
          >
            修改规则
          </button>
          <button class="link" @click="go('contents', r.code)">
            查看拣货位
          </button>
        </div>
      </template>
      <template v-else-if="tab === 'tasks'">
        <div class="spreadline">
          <b>{{ r.channel }} · {{ r.code }}</b
          ><strong :class="{ warn: r.status === '执行异常' }">{{
            r.status
          }}</strong>
        </div>
        <p>
          {{ r.warehouse }} / {{ r.bin }}
          {{ r.destination ? ' → ' + r.destination : '' }} · {{ r.qty }}
          {{ r.unit }} · {{ r.source }} {{ r.blocked }}
        </p>
        <p>
          {{ r.actor }} · {{ date(r.created) }} · {{ r.note }} · {{ r.task }}
        </p>
        <p v-if="r.reported">
          回读 {{ r.observed || '—' }} · {{ date(r.reported) }} {{ r.detail }}
        </p>
        <p v-if="r.closed">{{ r.closer }} · {{ r.conclusion }}</p>
        <div class="inlineops ops" v-if="r.active">
          <button
            v-if="
              r.status === '待扫码确认' &&
              !r.blocked &&
              r.source &&
              may(r.channel === 'AGV' ? 'wmsMove' : 'wmsPick')
            "
            class="primary"
            :disabled="offline"
            @click="open(r.channel === 'AGV' ? 'wmsMove' : 'wmsPick', r)"
          >
            扫码确认
          </button>
          <button
            v-if="may('wmsCancel')"
            class="btn"
            :disabled="offline"
            @click="open('wmsCancel', r)"
          >
            撤销任务
          </button>
        </div>
      </template>
      <template v-else-if="tab === 'capacity' || tab === 'bins'">
        <div class="spreadline">
          <b>{{ tab === 'bins' ? r.code : r.warehouse }} · {{ r.zone }}</b
          ><strong>{{
            r.enabled === false ? '已停用' : r.used + ' / ' + r.slots + ' 托位'
          }}</strong>
        </div>
        <p>
          {{
            tab === 'bins'
              ? [
                  r.warehouse,
                  r.area,
                  r.rack,
                  '路径 ' + r.route,
                  r.cycle + ' 天一盘',
                ].join(' · ')
              : r.bins + ' 个库位 · 使用率 ' + r.rate + '%'
          }}
          · 空闲 {{ r.available ?? r.free }} · 预留 {{ r.held }}
          {{ r.replenishing ? '· 拣货位 ' + r.material : '' }}
        </p>
        <div class="meter">
          <div :style="{ width: (100 * r.used) / r.slots + '%' }"></div>
        </div>
        <div v-if="tab === 'bins'" class="inlineops">
          <button
            class="btn"
            v-if="may('wmsBin')"
            :disabled="offline"
            @click="open('wmsBin', r)"
          >
            编辑库位
          </button>
          <button
            class="btn"
            v-if="may('wmsRule') && r.enabled && r.zone !== '成品库'"
            :disabled="offline"
            @click="open('wmsRule', r)"
          >
            补货规则
          </button>
          <button class="link" @click="go('contents', r.code)">查看托盘</button>
          <button
            v-if="onsite && !offline"
            class="link"
            @click="
              emit(
                'label',
                r.code,
                '库位 · ' + r.warehouse + ' / ' + r.area + ' / ' + r.rack,
              )
            "
          >
            库位标签
          </button>
        </div>
      </template>
      <template v-else-if="tab === 'turnover'">
        <div class="spreadline">
          <b>{{ r.code }} · {{ r.name }}</b
          ><strong>{{ r.turns == null ? '暂无均存' : r.turns + ' 次' }}</strong>
        </div>
        <div class="figures">
          <div>
            当前仓存<b>{{ fmt(r.qty) }} {{ r.unit }}</b>
          </div>
          <div>
            日均仓存<b>{{ fmt(r.average) }}</b>
          </div>
          <div>
            净发料<b>{{ fmt(r.issued) }}</b>
          </div>
        </div>
      </template>
      <template v-else-if="tab === 'history'">
        <div class="spreadline">
          <b>{{ r.pallet }} · {{ actions[r.action] }}</b
          ><strong>{{ r.status || date(r.created) }}</strong>
        </div>
        <p>{{ r.lot || r.batch }} · {{ r.actor }} · {{ r.note }}</p>
        <p>
          托盘账面 {{ r.before_qty }} → {{ r.after_qty }}
          {{ r.counted != null ? ' · 实盘 ' + r.counted : '' }}
          {{ r.reviewer ? ' · ' + r.reviewer + ' ' + r.decision : '' }}
        </p>
      </template>
      <template v-else-if="tab === 'staging'">
        <div class="spreadline">
          <b>{{ r.name }} · {{ r.source }}</b
          ><strong>{{ fmt(r.staging) }} {{ r.unit }}待上架</strong>
        </div>
        <p>
          {{ r.zone }} · {{ r.sku }} · 总库存 {{ fmt(r.total) }} {{ r.unit }}
          {{ r.expires ? ' · 有效至 ' + r.expires : '' }}
        </p>
        <div class="spreadline ops">
          <span :class="{ warn: r.blocked }">{{
            r.blocked ||
            (r.suggested
              ? '建议 ' +
                r.suggested +
                ' · ' +
                r.warehouse +
                ' / ' +
                r.area +
                ' / ' +
                r.rack
              : '暂无可用库位')
          }}</span>
          <button
            class="primary"
            v-if="may('wmsPut') && !r.blocked && r.suggested"
            :disabled="offline"
            @click="open('wmsPut', r)"
          >
            扫码上架
          </button>
        </div>
      </template>
      <template v-else>
        <div class="spreadline">
          <b>{{ r.code }} · {{ r.name }}</b
          ><strong :class="{ warn: r.blocked }">{{
            r.blocked || fmt(r.qty) + ' ' + r.unit
          }}</strong>
        </div>
        <p>
          {{ r.sku }} · {{ r.source }} · {{ fmt(r.qty) }} {{ r.unit }}
          {{ r.expires ? ' · 有效至 ' + r.expires : '' }}
        </p>
        <div class="path">
          <span>{{ r.warehouse }} / {{ r.area }} / {{ r.rack }}</span
          ><b>{{ r.bin }}</b
          ><span>路径 {{ r.route }}</span>
        </div>
        <div v-if="r.lot" :class="{ warn: r.due <= data.today }">
          下次盘点 {{ r.due }}
        </div>
        <div class="inlineops ops">
          <button class="link" v-if="r.pending" @click="go('tasks', r.pending)">
            查看占用任务
          </button>
          <template v-else-if="!r.blocked">
            <button
              class="btn"
              v-if="may('wmsTask') && tab !== 'cycle'"
              :disabled="offline"
              @click="open('wmsTask', r)"
            >
              派发任务
            </button>
            <button
              class="primary"
              v-if="may('wmsPick') && tab !== 'cycle'"
              :disabled="offline"
              @click="open('wmsPick', r)"
            >
              拣货下架
            </button>
            <button
              class="btn"
              v-if="may('wmsMove') && ['pallets', 'contents'].includes(tab)"
              :disabled="offline"
              @click="open('wmsMove', r)"
            >
              整托移库
            </button>
            <button
              class="btn"
              v-if="may('wmsCount') && r.lot && tab !== 'picking'"
              :disabled="offline"
              @click="open('wmsCount', r)"
            >
              托盘盘点
            </button>
          </template>
          <button
            class="link"
            v-if="onsite && !offline"
            @click="
              emit('label', r.code, '托盘 · ' + r.source + ' · ' + r.name)
            "
          >
            托盘标签
          </button>
          <button class="link" @click="go('history', r.code)">流水</button>
        </div>
      </template>
    </article>
    <div class="inlineops">
      <button
        class="btn"
        :disabled="!page || loading || offline"
        @click="
          page--;
          read();
        "
      >
        上一页</button
      ><button
        class="btn"
        :disabled="!data.more || loading || offline"
        @click="
          page++;
          read();
        "
      >
        下一页
      </button>
    </div>
    <dialog ref="dialog" @cancel.prevent="close">
      <form @submit.prevent="save">
        <div class="spreadline">
          <h2>{{ actions[op] }}</h2>
          <button
            type="button"
            class="link"
            aria-label="关闭"
            @click="close"
            :disabled="busy"
          >
            <X :size="20" />
          </button>
        </div>
        <fieldset :disabled="busy || !!retry" @keydown.enter.prevent="advance">
          <template v-if="op === 'wmsRule'">
            <p>{{ target.warehouse }} / {{ form.bin }} · 启用后限存指定物料</p>
            <label
              >物料编码<input
                required
                v-model.trim="form.material"
                maxlength="64"
            /></label>
            <label
              >补货下限<input
                type="number"
                required
                min="0"
                step="0.001"
                v-model.number="form.minimum"
            /></label>
            <label
              >目标库存<input
                type="number"
                required
                min="0.001"
                step="0.001"
                v-model.number="form.target"
            /></label>
            <label
              >规则状态<select v-model="form.enabled">
                <option :value="true">启用</option>
                <option :value="false">停用</option>
              </select></label
            >
          </template>
          <template v-else-if="op === 'wmsCancel'">
            <p>
              {{ target.channel }} · {{ target.code }} · {{ target.status }}
            </p>
            <p class="warning">
              撤销只释放系统占用。请先在设备端停止任务，核实托盘仍在原位、数量无误。
            </p>
            <label
              ><input
                required
                style="width: auto"
                type="checkbox"
                v-model="form.verified"
              />
              已停机核实，实物与账面一致</label
            >
          </template>
          <template v-else-if="op === 'wmsBin'">
            <label
              >库位码<input
                required
                maxlength="64"
                v-model.trim="form.bin"
                :disabled="!!form.revision"
            /></label>
            <label
              >仓库名称<input
                required
                maxlength="64"
                v-model.trim="form.warehouse"
                :disabled="!!form.revision"
            /></label>
            <label
              >仓区<select v-model="form.zone" :disabled="!!form.revision">
                <option
                  v-for="z in ['原料库', '冷库', '包材库', '成品库']"
                  :key="z"
                >
                  {{ z }}
                </option>
              </select></label
            >
            <label
              >区域<input
                required
                maxlength="64"
                v-model.trim="form.area"
                :disabled="!!form.revision"
            /></label>
            <label
              >货架<input
                required
                maxlength="64"
                v-model.trim="form.rack"
                :disabled="!!form.revision"
            /></label>
            <label
              >托位数<input
                type="number"
                min="1"
                max="10000"
                v-model.number="form.slots"
                required
            /></label>
            <label
              >路径顺序<input
                type="number"
                min="1"
                max="999999"
                v-model.number="form.route"
                required
            /></label>
            <label
              >盘点周期（天）<input
                type="number"
                min="1"
                max="365"
                v-model.number="form.cycle"
                required
            /></label>
            <label
              >状态<select v-model="form.enabled">
                <option :value="true">启用</option>
                <option :value="false">停用</option>
              </select></label
            >
          </template>
          <template v-else>
            <p>{{ target.name }} · {{ target.source }} · {{ target.zone }}</p>
            <label v-if="op === 'wmsTask'"
              >自动化通道<select
                v-model="form.channel"
                :disabled="!!target.suggested"
                @change="
                  form.qty = target.qty;
                  form.destination = undefined;
                "
              >
                <option value="RFID">RFID 核验</option>
                <option value="电子标签">电子标签拣货</option>
                <option value="AGV">AGV 整托移库</option>
              </select></label
            >
            <p v-if="op === 'wmsTask'">
              派单会锁定托盘。请先确认对应网关已接入。
            </p>
            <p v-if="target.destination || target.suggested">
              目标库位 · {{ target.destination || target.suggested }}
            </p>
            <label
              >托盘码<input
                required
                maxlength="64"
                v-model.trim="form.pallet"
                :placeholder="
                  op === 'wmsPut' ? '扫描新托盘码' : '复扫 ' + target.code
                "
            /></label>
            <label v-if="op !== 'wmsPut'"
              >原库位<input
                required
                maxlength="64"
                v-model.trim="form.origin"
                :placeholder="'复扫 ' + target.bin"
            /></label>
            <label
              v-if="
                ['wmsMove', 'wmsPut'].includes(op) || form.channel === 'AGV'
              "
              >目标库位<input
                required
                maxlength="64"
                v-model.trim="form.destination"
                :placeholder="
                  target.suggested ? '建议 ' + target.suggested : '扫描目标库位'
                "
            /></label>
            <label
              >{{ op === 'wmsCount' ? '实盘数量' : '作业数量' }}（{{
                target.unit
              }}）<input
                type="number"
                required
                :step="target.kind === '成品' ? 1 : 0.001"
                :min="
                  op === 'wmsCount' ? 0 : target.kind === '成品' ? 1 : 0.001
                "
                :max="
                  op === 'wmsCount'
                    ? 10000000
                    : target.staging && op === 'wmsPut'
                      ? target.staging
                      : target.qty
                "
                :readonly="
                  op === 'wmsMove' ||
                  !!target.task ||
                  (op === 'wmsTask' && form.channel !== '电子标签')
                "
                v-model.number="form.qty"
            /></label>
          </template>
          <label
            >操作说明<input required maxlength="200" v-model.trim="form.note"
          /></label>
        </fieldset>
        <p v-if="failure" class="warning">{{ failure }}</p>
        <button
          class="primary confirm"
          type="submit"
          :disabled="busy || offline"
        >
          {{ retry ? '原单重试' : actions[op] }}
        </button>
      </form>
    </dialog>
  </section>
</template>
<style scoped src="./desk.css"></style>
<style scoped>
.overview {
  display: grid;
  grid-template-columns: repeat(5, minmax(0, 1fr));
  gap: 14px;
  margin-top: 20px;
}
.overview button {
  display: grid;
  grid-template-columns: 1fr auto;
  gap: 6px;
  text-align: left;
  background: white;
  border: 1px solid #dde6ed;
  border-radius: 12px;
  padding: 16px;
  color: #586c80;
  font-size: 14px;
}
.overview svg {
  grid-column: 2;
  grid-row: 1/3;
  align-self: center;
  color: #087666;
}
.overview b {
  font-size: 24px;
  color: #143450;
}
.overview small {
  font-size: 14px;
}
.overview button:first-child {
  background: #075d56;
  color: #caeee8;
}
.overview button:first-child :is(b, svg) {
  color: white;
}
.path {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 10px;
  background: #f1f8f6;
  border-radius: 8px;
  padding: 12px;
  margin: 12px 0;
  color: #086453;
}
.path b {
  font-size: 18px;
}
.meter {
  height: 7px;
  background: #e7eef4;
  border-radius: 6px;
  overflow: hidden;
  margin-top: 12px;
}
.meter div {
  background: #138573;
  height: 100%;
}
.ops,
.confirm {
  margin-top: 14px;
}
.confirm {
  width: 100%;
  min-height: 44px;
}
fieldset input,
fieldset select {
  width: 100%;
  min-width: 0;
}
[data-state] {
  --ink: #597185;
  --paper: #f2f6f9;
  color: var(--ink);
  background: var(--paper);
}
[data-state='在用'] {
  --ink: #066c5d;
  --paper: #dff6ef;
}
[data-state='满位'] {
  --ink: #265990;
  --paper: #e3effe;
}
[data-state='预留'] {
  --ink: #805216;
  --paper: #fff0cc;
}
[data-state='受限'] {
  --ink: #a53727;
  --paper: #ffebe4;
}
[data-state='停用'] {
  --ink: #606373;
  --paper: #e3e5eb;
  text-decoration: line-through;
}
.legend {
  display: flex;
  gap: 6px;
  flex-wrap: wrap;
  margin-top: 14px;
}
.legend span {
  border-radius: 5px;
  padding: 5px 10px;
  font-size: 12px;
}
.tiles {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(138px, 1fr));
  gap: 10px;
  margin-top: 16px;
}
.tiles button {
  min-width: 0;
  border: 1px solid transparent;
  border-left: 4px solid var(--ink);
  padding: 12px;
  text-align: left;
  display: grid;
  gap: 6px;
  border-radius: 8px;
  font-size: 13px;
  overflow-wrap: anywhere;
}
.tiles button:hover {
  border-color: var(--ink);
}
.tiles b {
  font-size: 17px;
}
.overview .warn {
  color: #ab4e13;
}
@media (max-width: 1040px) {
  .overview {
    grid-template-columns: repeat(3, minmax(0, 1fr));
  }
}
@media (max-width: 650px) {
  .rack {
    padding: 12px;
  }
  .tiles {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
  .tiles button {
    padding: 9px;
  }
  .overview {
    grid-template-columns: repeat(6, minmax(0, 1fr));
  }
  .overview button {
    grid-column: span 2;
  }
  .overview button:nth-child(n + 4) {
    grid-column: span 3;
  }
  .overview {
    gap: 6px;
  }
  .overview button {
    padding: 10px 6px;
    display: flex;
    flex-direction: column;
    align-items: center;
    font-size: 12px;
  }
  .overview b {
    font-size: 18px;
  }
  .overview svg {
    display: none;
  }
  .overview small {
    font-size: 11px;
  }
  .filterbox input {
    min-width: 0;
  }
}
</style>
