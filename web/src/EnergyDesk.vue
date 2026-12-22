<script setup lang="ts">
import { ref, computed, watch, nextTick, onBeforeUnmount } from 'vue';
import {
  Zap,
  Droplets,
  Flame,
  Wind,
  RefreshCw,
  Download,
  Plus,
  X,
  AlertTriangle,
} from 'lucide-vue-next';
import { actions, request, terminal, type Row } from './api';
import { download } from './excel';
const props = defineProps<{
  session: Row;
  device: string;
  onsite: boolean;
  offline: boolean;
}>();
const emit = defineEmits(['reload', 'toast']);
const types = [
  { name: '电', unit: 'kWh', icon: Zap, color: '#087e71' },
  { name: '水', unit: 'm³', icon: Droplets, color: '#3685c1' },
  { name: '燃气', unit: 'm³', icon: Flame, color: '#cf703a' },
  { name: '蒸汽', unit: 't', icon: Wind, color: '#7866b3' },
];
const labels = ['用能分析', '表计与预警', '费率与入账', '抄表记录'];
const tab = ref(0),
  month = ref(''),
  kind = ref('电'),
  group = ref(''),
  line = ref(0),
  machine = ref(''),
  sub = ref(false);
const data = ref<Row>(),
  loading = ref(false),
  error = ref(''),
  meter = ref(''),
  page = ref(0),
  day = ref(0);
const op = ref(''),
  dialog = ref<HTMLDialogElement>(),
  form = ref<Row>({}),
  retry = ref<Row>(),
  busy = ref(false),
  failure = ref(''),
  secret = ref(''),
  ack = ref(false);
const state = computed<Row>(() => data.value?.state || {});
const rows = computed<Row[]>(() => data.value?.rows || []);
const current = computed(() =>
  rows.value.find((r) => r.config.meter === meter.value),
);
const unit = (k: string) => types.find((t) => t.name === k)?.unit;
const fmt = (n?: number | null, d = 3) =>
  n == null ? '—' : n.toLocaleString('zh-CN', { maximumFractionDigits: d });
const cash = (n?: number | null) =>
  n == null
    ? '—'
    : n.toLocaleString('zh-CN', { style: 'currency', currency: 'CNY' });
const when = (s: string) =>
  new Date(s).toLocaleString('zh-CN', {
    timeZone: 'Asia/Shanghai',
    hour12: false,
  });
const can = (k: string) => {
  if (
    props.offline ||
    (!props.onsite && ['energyMeter', 'energyRead'].includes(k))
  )
    return false;
  if (props.session.can)
    return (
      props.session.can(k) &&
      (k !== 'energyPost' || props.session.can('costPool'))
    );
  return (
    props.session.roleKey === 'admin' ||
    (props.session.roleKey === 'leader' && k !== 'energyPost')
  );
};
let token = 0;
async function read() {
  const n = ++token;
  error.value = '';
  if (props.offline) {
    data.value = undefined;
    loading.value = false;
    return;
  }
  loading.value = true;
  const query = new URLSearchParams();
  if (month.value) query.set('month', month.value);
  if (meter.value) {
    query.set('meter', meter.value);
    query.set('page', String(page.value));
  }
  try {
    const d = await request('energy?' + query);
    if (n !== token) return;
    data.value = d;
    month.value = d.month;
    if (!current.value) meter.value = '';
  } catch (e: any) {
    if (n === token) {
      error.value = e.message;
      data.value = undefined;
    }
  } finally {
    if (n === token) loading.value = false;
  }
}
watch(() => props.offline, read, { immediate: true });
onBeforeUnmount(() => ++token);
function change() {
  group.value = '';
  line.value = 0;
  machine.value = '';
  meter.value = '';
  page.value = 0;
  day.value = 0;
  data.value = undefined;
  read();
}
function history(code: string, p = 0) {
  meter.value = code;
  tab.value = 3;
  page.value = p;
  read();
}
const workshops = computed(() => [
  ...new Set(rows.value.map((r) => r.config.workshop)),
]);
const filtered = computed(() =>
  rows.value.filter(
    ({ config: c }) =>
      (!group.value || group.value === c.workshop) &&
      (!line.value || line.value === c.line) &&
      (!machine.value || machine.value === c.machine),
  ),
);
const cards = computed(() =>
  types.map((t) => {
    const list = filtered.value.filter(
      (r) => r.config.kind === t.name && r.config.billing !== sub.value,
    );
    const sum = (key: string) => list.reduce((n, r) => n + r.current[key], 0);
    return {
      ...t,
      list,
      usage: list.length ? sum('usage') : null,
      fee:
        list.length && list.every((r) => r.current.priced) ? sum('fee') : null,
    };
  }),
);
const selected = computed(
  () => cards.value.find((t) => t.name === kind.value)!,
);
const series = computed(() => {
  const list = selected.value.list;
  return (list[0]?.current.days || []).map((_: Row, i: number) => {
    const sum = (k: string) =>
      list.reduce((n, r) => n + r.current.days[i][k], 0);
    return {
      i: i + 1,
      total: sum('usage'),
      peak: sum('peak'),
      normal: sum('normal'),
      valley: sum('valley'),
      seconds: sum('seconds'),
      fee: selected.value.fee == null ? null : sum('charge'),
    };
  }) as Row[];
});
const max = computed(() =>
  Math.max(0.000001, ...series.value.map((d) => d.total)),
);
const focus = computed(() => series.value[day.value] || series.value[0]);
const productivity = computed(() => {
  const list = selected.value.list;
  const output: Row[] = state.value.outputs || [];
  const matched = output.filter((o) =>
    list.some((r) => r.config.line === o.line),
  );
  const total = (prior: boolean) =>
    matched.filter((o) => o.prior === prior).reduce((n, o) => n + o.qty, 0);
  const qty = total(false),
    previous = total(true);
  const per = qty ? (selected.value.usage || 0) / qty : null;
  const comparable =
    qty &&
    previous &&
    data.value?.complete &&
    list.every((r) => r.previous != null && r.current.full);
  const base = comparable
    ? list.reduce((n, r) => n + r.previous, 0) / previous
    : null;
  const saving = base != null && per != null ? (base - per) * qty : null;
  const products: Row[] = matched
    .filter((o) => !o.prior)
    .map((o) => {
      const lineQty = matched
        .filter((x) => !x.prior && x.line === o.line)
        .reduce((n, x) => n + x.qty, 0);
      const usage = list
        .filter((r) => r.config.line === o.line)
        .reduce((n, r) => n + r.current.usage, 0);
      return { ...o, per: usage / lineQty };
    });
  return { qty, per, base, saving, products };
});
function alerts(r: Row) {
  const a = [],
    c = r.current,
    m = r.config;
  if (c.rollbacks) a.push('读数倒退 ' + c.rollbacks + ' 段');
  if (c.gaps) a.push('超长间隔 ' + c.gaps + ' 段');
  if (c.faults) a.push('采集故障 ' + c.faults + ' 次');
  if (c.over) a.push('超限 ' + c.over + ' 段');
  if (c.nightFlow)
    a.push(
      (['水', '燃气'].includes(m.kind) ? '疑似泄漏' : '夜间超限') +
        ' ' +
        c.nightFlow +
        ' 段',
    );
  if (!c.priced) a.push('缺费率');
  if (!c.full && data.value?.complete) a.push('计量不完整');
  if (
    !data.value?.complete &&
    (!r.last || Date.now() - Date.parse(r.last.stamp) > m.gap * 3600000)
  )
    a.push('抄表超时');
  return a.join(' · ');
}
const alarms = computed(() => filtered.value.filter((r) => alerts(r)));
const rate = (k: string) => state.value.rates?.find((r: Row) => r.kind === k);
const booked = computed(
  () =>
    !!state.value.linked &&
    state.value.linked === data.value?.fingerprint &&
    rows.value.filter((r) => r.config.billing).every((r) => r.current.ready),
);
function open(k: string, item?: Row) {
  if (!can(k) || loading.value || busy.value) return;
  failure.value = '';
  secret.value = '';
  retry.value = undefined;
  ack.value = false;
  op.value = k;
  const common = {
    id: crypto.randomUUID(),
    device: props.device,
    terminal,
    note: '',
  };
  if (k === 'energyMeter')
    form.value = {
      ...common,
      ...(item
        ? { ...item, limit: item.high }
        : {
            revision: 0,
            meter: '',
            point: 'Energy.Total',
            workshop: group.value,
            line: line.value || state.value.lines?.[0]?.id,
            start: month.value,
            billing: true,
            gap: 2,
            kind: kind.value,
            limit: 0,
            night: 0,
          }),
      machine: item?.machine || '',
      end: item?.end || '',
      disconnect: false,
    };
  if (k === 'energyRate')
    form.value = {
      ...common,
      month: month.value,
      normal: 0,
      peak: 0,
      valley: 0,
      hours: '平'.repeat(24),
      revision: 0,
      ...rate(item!.name),
      kind: item!.name,
    };
  if (k === 'energyRead')
    form.value = {
      ...common,
      meter: meter.value,
      value: item?.value ?? '',
      replace: item?.id,
      observed:
        item?.observed ||
        new Date(Date.now() + 28800000).toISOString().slice(0, 19),
    };
  if (k === 'energyPost')
    form.value = {
      ...common,
      month: month.value,
      revision: state.value.revision,
      fingerprint: data.value!.fingerprint,
    };
  nextTick(() => dialog.value?.showModal());
}
function close() {
  if (busy.value) return;
  dialog.value?.close();
  op.value = '';
  secret.value = '';
  retry.value = undefined;
}
const hex = (bytes: Uint8Array) =>
  Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('');
function key() {
  secret.value = hex(crypto.getRandomValues(new Uint8Array(32)));
  ack.value = false;
  form.value.disconnect = false;
}
async function submit() {
  const k = op.value;
  if (!can(k) || busy.value) return;
  const body: Row = retry.value || { ...form.value };
  busy.value = true;
  failure.value = '';
  try {
    if (!retry.value) {
      if (k === 'energyMeter' && secret.value)
        body.digest = hex(
          new Uint8Array(
            await crypto.subtle.digest(
              'SHA-256',
              new TextEncoder().encode(secret.value),
            ),
          ),
        );
      if (k === 'energyRead' && !body.replace) body.observed += '+08:00';
      if (k === 'energyRate' && body.kind !== '电')
        body.peak = body.valley = body.normal;
    }
    const result = await request('actions/' + k, body);
    if (!result.ok || result.id !== body.id) throw Error();
    busy.value = false;
    close();
    emit('toast', actions[k] + '成功');
    emit('reload');
    if (k === 'energyMeter') tab.value = 1;
    if (k === 'energyRead') page.value = 0;
    await read();
  } catch (e: any) {
    if (!e.status || e.status >= 500) {
      retry.value = body;
      failure.value = '回执未确认，请用原操作号重试。';
    } else {
      retry.value = undefined;
      failure.value = e.message;
    }
  } finally {
    busy.value = false;
  }
}
function exportRows() {
  download('能源月报_' + month.value, [
    [
      '月份',
      '车间',
      '产线',
      '设备',
      '表号',
      '用途',
      '能源',
      '单位',
      '用量',
      '峰',
      '平',
      '谷',
      '费用（元）',
      '提示',
    ],
    ...filtered.value.map(({ config: m, current: c, ...r }) => [
      month.value,
      m.workshop,
      m.line,
      m.machine || '',
      m.meter,
      m.billing ? '计费' : '分表',
      m.kind,
      unit(m.kind) || '',
      c.usage,
      c.priced ? c.peak : '',
      c.priced ? c.normal : '',
      c.priced ? c.valley : '',
      c.fee ?? '',
      alerts({ config: m, current: c, ...r }),
    ]),
  ]);
}
</script>
<template>
  <section class="fin ems">
    <div class="spreadline">
      <h1>能源管理</h1>
      <div class="inlineops">
        <input
          type="month"
          aria-label="用能月份"
          v-model="month"
          :max="data?.today"
          min="2000-01"
          @change="change"
        />
        <button class="btn" @click="read" :disabled="loading || offline">
          <RefreshCw :size="15" /> 刷新
        </button>
        <button
          class="btn"
          @click="exportRows"
          :disabled="loading || !filtered.length"
        >
          <Download :size="15" /> 导出月报
        </button>
        <button
          v-if="data && can('energyMeter')"
          class="primary"
          @click="open('energyMeter')"
        >
          <Plus :size="16" /> 新增表计
        </button>
      </div>
    </div>
    <p v-if="offline || error" class="warn">
      {{ error || '网络断开，请联网后查看用能和抄表。' }}
    </p>
    <p v-else-if="loading">正在核对计量区间…</p>
    <template v-if="data">
      <div class="switcher">
        <button
          v-for="(label, i) in labels"
          :key="label"
          :class="{ chosen: tab === i }"
          @click="tab = i"
        >
          {{ label }}
        </button>
      </div>
      <div v-if="tab < 2" class="inlineops scope">
        <select v-model="group" aria-label="车间">
          <option value="">全部车间</option>
          <option v-for="g in workshops" :key="g">{{ g }}</option>
        </select>
        <select v-model="line" aria-label="产线" @change="machine = ''">
          <option :value="0">全部产线</option>
          <option v-for="l in state.lines" :key="l.id" :value="l.id">
            {{ l.name }}
          </option>
        </select>
        <select v-model="machine" aria-label="设备">
          <option value="">全部设备</option>
          <option
            v-for="m in state.machines"
            :key="m.code"
            :value="m.code"
            v-show="!line || line === m.line"
          >
            {{ m.code }} · {{ m.name }}
          </option>
        </select>
        <select v-if="!tab" v-model="sub" aria-label="计量口径">
          <option :value="false">仅计费表</option>
          <option :value="true">仅分析分表</option>
        </select>
        <button class="link" @click="tab = 1">
          <AlertTriangle :size="15" />{{ alarms.length }} 台待核查
        </button>
      </div>
      <template v-if="tab === 0">
        <div class="tiles">
          <button
            v-for="t in cards"
            :key="t.name"
            :class="{ picked: kind === t.name }"
            :style="{ '--accent': t.color }"
            @click="
              kind = t.name;
              day = 0;
            "
          >
            <span class="spreadline"
              ><b><component :is="t.icon" :size="17" /> {{ t.name }}</b
              ><small>{{ t.list.length }} 台</small></span
            >
            <strong
              >{{ fmt(t.usage) }} <small>{{ t.unit }}</small></strong
            >
            <span>{{
              t.list.length && t.fee == null ? '待配置费率' : cash(t.fee)
            }}</span>
          </button>
        </div>
        <article v-if="!selected.list.length">
          <h2>暂无匹配的{{ kind }}表</h2>
          <p>
            按表计启用月和归属筛选。请在厂内登记表计，指定用途并配置当月费率。
          </p>
        </article>
        <template v-else>
          <article>
            <div class="spreadline">
              <h2>每日用量 · {{ selected.unit }}</h2>
              <div class="legend" v-if="kind === '电' && selected.fee != null">
                <span>峰</span><span>平</span><span>谷</span>
              </div>
              <small v-else
                >{{ kind }} ·
                {{ selected.fee == null ? '未定价' : '单一费率' }}</small
              >
            </div>
            <div class="chart">
              <button
                v-for="d in series"
                :key="d.i"
                :class="{ active: focus.i === d.i }"
                :title="d.i + ' 日 · ' + fmt(d.total) + ' ' + selected.unit"
                @click="day = d.i - 1"
                @focus="day = d.i - 1"
                @mouseenter="day = d.i - 1"
              >
                <i
                  v-for="k in ['peak', 'normal', 'valley']"
                  :key="k"
                  :class="k"
                  :style="{ height: (100 * d[k]) / max + '%' }"
                ></i>
                <small v-if="d.i === 1 || d.i % 5 === 0">{{ d.i }}</small>
              </button>
            </div>
            <div class="detail" v-if="focus">
              {{ focus.i }} 日　<b>{{
                focus.seconds
                  ? fmt(focus.total) + ' ' + selected.unit
                  : '无有效区间'
              }}</b
              >　
              <template v-if="focus.seconds && selected.fee != null"
                ><span v-if="kind === '电'"
                  >峰 {{ fmt(focus.peak) }}　平 {{ fmt(focus.normal) }}　谷
                  {{ fmt(focus.valley) }}　</span
                >{{ cash(focus.fee) }}</template
              >
            </div>
            <p>
              按读数间隔均匀拆分。{{
                sub
                  ? '分表只用于分析，请勿叠加上下级表。'
                  : '计费表按月逐表取整到分。'
              }}{{
                selected.list.some((r) => !r.current.full)
                  ? '当前仅汇总有效区间，用量和金额为暂估。'
                  : ''
              }}
            </p>
          </article>
          <article>
            <h2>单位产品能耗与节能量</h2>
            <div class="figures">
              <div>
                确认报工（箱）<b>{{ fmt(productivity.qty) }}</b>
              </div>
              <div>
                本月 {{ selected.unit }} / 箱<b>{{
                  fmt(productivity.per, 6)
                }}</b>
              </div>
              <div>
                上月 {{ selected.unit }} / 箱<b>{{
                  fmt(productivity.base, 6)
                }}</b>
              </div>
              <div>
                估算节能量（{{ selected.unit }}）<b>{{
                  fmt(productivity.saving)
                }}</b>
              </div>
            </div>
            <div
              class="spreadline use"
              v-for="o in productivity.products"
              :key="o.line + o.product"
            >
              <b>{{ o.name }} · {{ o.product }}</b
              ><span
                >{{ o.line }} 线　{{ fmt(o.qty) }} 箱　{{ fmt(o.per, 6) }}
                {{ selected.unit }} / 箱</span
              >
            </div>
            <p>
              同产线多产品按已确认成品报工箱数分配，单耗为估算值。两月计量完整且有产量时，按上月单耗折算本月节能量，负值代表多耗。
            </p>
          </article>
        </template>
      </template>
      <template v-if="tab === 1">
        <p>
          本月 {{ filtered.length }} 台表计 ·
          预警仅用于提示现场复核。更正异常读数后刷新，无需手动清除。
        </p>
        <article v-for="r in filtered" :key="r.config.meter">
          <div class="spreadline">
            <h2>{{ r.config.meter }} · {{ r.config.kind }}</h2>
            <b
              >{{ r.config.billing ? '计费表' : '分析分表' }} ·
              {{ r.config.connected ? '已绑定采集' : '人工抄表' }}</b
            >
          </div>
          <p>
            {{ r.config.workshop }} / {{ r.config.line }} 线 /
            {{ r.config.machine || '整线' }} · {{ r.config.point }} ·
            {{ r.config.start }} 至 {{ r.config.end || '长期' }}
          </p>
          <div class="figures">
            <div>
              用量（{{ unit(r.config.kind) }}）<b>{{ fmt(r.current.usage) }}</b>
            </div>
            <div>
              费用<b>{{ cash(r.current.fee) }}</b>
            </div>
            <div>
              最大小时用量<b>{{ fmt(r.current.maxRate) }}</b>
            </div>
            <div>
              有效覆盖<b
                >{{
                  fmt(
                    r.current.days.reduce(
                      (a: number, d: Row) => a + d.seconds,
                      0,
                    ) / 3600,
                    1,
                  )
                }}
                h</b
              >
            </div>
          </div>
          <div class="spreadline">
            <div>
              <strong :class="{ warn: alerts(r) }">{{
                alerts(r) || '未发现异常'
              }}</strong>
              <p>
                {{
                  r.last
                    ? '最近有效读数 ' +
                      fmt(r.last.value, 6) +
                      ' · ' +
                      when(r.last.stamp)
                    : '暂无有效读数'
                }}
              </p>
            </div>
            <div class="inlineops">
              <button
                v-if="can('energyMeter')"
                class="btn"
                @click="open('energyMeter', r.config)"
              >
                设置</button
              ><button class="btn" @click="history(r.config.meter)">
                查看记录
              </button>
            </div>
          </div>
        </article>
      </template>
      <template v-if="tab === 2">
        <article>
          <div class="spreadline">
            <h2>全厂费用 · {{ month }}</h2>
            <strong>{{
              state.locked
                ? '已结转'
                : booked
                  ? '已关联成本'
                  : state.linked
                    ? '需重新确认'
                    : '待确认'
            }}</strong>
          </div>
          <p>
            仅计费表参与。需自然月结束、所有计费表完整覆盖、无倒退和超长间隔且已定价，每项不超过
            1 亿元。
          </p>
          <div v-for="t in types" :key="t.name" class="spreadline use">
            <div>
              <b>{{ t.name }} · 元 / {{ t.unit }}</b>
              <p v-if="rate(t.name)">
                {{
                  t.name === '电'
                    ? '峰 ' +
                      rate(t.name).peak +
                      '　平 ' +
                      rate(t.name).normal +
                      '　谷 ' +
                      rate(t.name).valley
                    : rate(t.name).normal
                }}
                · 第 {{ rate(t.name).revision }} 版
              </p>
              <p v-else>未配置</p>
            </div>
            <div class="inlineops">
              <b>{{ rate(t.name) ? cash(data.fees[t.name]) : '—' }}</b
              ><button
                class="btn"
                v-if="can('energyRate') && !state.locked"
                @click="open('energyRate', t)"
              >
                设置{{ t.name }}费率
              </button>
            </div>
            <div class="hours" v-if="t.name === '电' && rate('电')">
              <span
                v-for="(h, i) in rate('电').hours.split('')"
                :key="i"
                :class="h === '峰' ? 'peak' : h === '谷' ? 'valley' : 'normal'"
                >{{ i }}<br />{{ h }}</span
              >
            </div>
          </div>
          <div class="use spreadline">
            <span
              >公共费用版本 {{ state.revision }} ·
              {{
                data.ready ? '可确认' : booked ? '已同步' : '请核对条件'
              }}</span
            >
            <button
              v-if="can('energyPost')"
              class="primary"
              :disabled="!data.ready || loading"
              @click="open('energyPost')"
            >
              确认关联成本
            </button>
          </div>
          <p v-if="state.booked">
            已关联金额　<span v-for="(fee, k) in state.booked" :key="k"
              >{{ k }} {{ cash(fee) }}　</span
            >
          </p>
          <p v-if="state.locked && !booked && state.linked" class="warn">
            当前计量和原结转不一致，原凭证保持不变。请交财务复核。
          </p>
          <p
            v-for="r in rows.filter(
              (x) => x.config.billing && !x.current.ready,
            )"
            :key="r.config.meter"
            class="warn"
          >
            {{ r.config.meter }} · {{ alerts(r) || '等待完整月份' }}
          </p>
        </article>
      </template>
      <template v-if="tab === 3">
        <div class="spreadline">
          <select
            aria-label="选择表计"
            :value="meter"
            @change="history(($event.target as HTMLSelectElement).value)"
          >
            <option value="">选择表计</option>
            <option
              v-for="r in rows"
              :key="r.config.meter"
              :value="r.config.meter"
            >
              {{ r.config.meter }} · {{ r.config.kind }}
            </option>
          </select>
          <button
            v-if="current && can('energyRead')"
            class="primary"
            @click="open('energyRead')"
          >
            登记读数
          </button>
        </div>
        <article v-if="current && !loading">
          <p>
            上海时间，包含次月零点。更正以最新版本为准，原读数保留。已结转凭证不会被改写。
          </p>
          <div
            v-for="s in state.samples.slice(0, 40)"
            :key="s.id"
            class="spreadline use"
          >
            <div>
              <b>{{ when(s.observed) }}</b>
              <p>
                {{ s.actor || '联网' }} · 第 {{ s.version }} 版　{{ s.note }}
              </p>
            </div>
            <b>{{
              s.fault || fmt(s.value, 6) + ' ' + unit(current.config.kind)
            }}</b>
            <button
              v-if="can('energyRead')"
              class="btn"
              @click="open('energyRead', s)"
            >
              更正
            </button>
          </div>
          <p v-if="!state.samples.length">本月暂无抄表记录</p>
          <div class="inlineops use">
            <button
              class="btn"
              :disabled="!page"
              @click="history(meter, page - 1)"
            >
              上一页</button
            >{{ page + 1
            }}<button
              class="btn"
              :disabled="state.samples.length <= 40"
              @click="history(meter, page + 1)"
            >
              下一页
            </button>
          </div>
        </article>
      </template>
    </template>
    <dialog ref="dialog" @cancel.prevent="close">
      <form v-if="op" @submit.prevent="submit">
        <div class="spreadline">
          <h2>{{ actions[op] }}</h2>
          <button class="btn" type="button" aria-label="关闭" @click="close">
            <X :size="16" />
          </button>
        </div>
        <fieldset :disabled="busy || !!retry">
          <template v-if="op === 'energyMeter'">
            <fieldset class="pair" :disabled="!!form.revision">
              <label
                >表号<input v-model.trim="form.meter" required maxlength="48"
              /></label>
              <label
                >能源<select v-model="form.kind">
                  <option v-for="t in types" :key="t.name">{{ t.name }}</option>
                </select></label
              >
              <label
                >车间<input
                  v-model.trim="form.workshop"
                  required
                  maxlength="48"
              /></label>
              <label
                >产线<select v-model="form.line" @change="form.machine = ''">
                  <option v-for="l in state.lines" :key="l.id" :value="l.id">
                    {{ l.name }}
                  </option>
                </select></label
              >
              <label
                >设备<select v-model="form.machine">
                  <option value="">整线</option>
                  <option
                    v-for="m in state.machines"
                    :key="m.code"
                    v-show="m.line === form.line"
                    :value="m.code"
                  >
                    {{ m.code }}
                  </option>
                </select></label
              >
              <label
                >点位<input v-model.trim="form.point" required maxlength="48"
              /></label>
              <label
                >用途<select v-model="form.billing">
                  <option :value="true">计费表</option>
                  <option :value="false">分析分表</option>
                </select></label
              >
              <label
                >最大间隔（小时）<input
                  type="number"
                  min="1"
                  max="48"
                  required
                  v-model.number="form.gap"
              /></label>
              <label
                >启用月<input
                  type="month"
                  :max="data?.today"
                  v-model="form.start"
                  required
              /></label>
            </fieldset>
            <label
              >末月（含，留空长期）<input
                type="month"
                :min="form.start"
                :max="data?.today"
                v-model="form.end"
            /></label>
            <div class="pair">
              <label
                >小时用量上限<input
                  type="number"
                  step="any"
                  min="0"
                  required
                  v-model.number="form.limit"
              /></label>
              <label
                >夜间小时上限<input
                  type="number"
                  step="any"
                  min="0"
                  required
                  v-model.number="form.night"
              /></label>
            </div>
            <p>
              上限填 0 关闭对应预警。夜间按 00 至 05
              时计算。计量范围保存后固定，避免重复登记上下级计费表。
            </p>
            <button type="button" class="btn" @click="key">
              {{ form.connected ? '轮换' : '生成' }}采集密钥
            </button>
            <label v-if="form.connected && !secret" class="check"
              ><input
                type="checkbox"
                v-model="form.disconnect"
              />停用原密钥</label
            >
            <template v-if="secret"
              ><code>{{ secret }}</code
              ><label class="check"
                ><input
                  required
                  type="checkbox"
                  v-model="ack"
                />已安全保存密钥，关闭后无法再次查看</label
              ></template
            >
          </template>
          <template v-if="op === 'energyRate'">
            <b>{{ month }} · {{ form.kind }}（元 / {{ unit(form.kind) }}）</b>
            <label
              >{{ form.kind === '电' ? '平段单价' : '单价'
              }}<input
                v-model.number="form.normal"
                type="number"
                required
                step="0.0001"
                min="0"
            /></label>
            <template v-if="form.kind === '电'"
              ><div class="pair">
                <label
                  >峰段单价<input
                    v-model.number="form.peak"
                    type="number"
                    required
                    step="0.0001"
                    min="0" /></label
                ><label
                  >谷段单价<input
                    v-model.number="form.valley"
                    type="number"
                    required
                    step="0.0001"
                    min="0"
                /></label>
              </div>
              <p>点击切换每小时费率，按上海时间整点起算。</p>
              <div class="hours edit">
                <button
                  type="button"
                  v-for="(h, i) in form.hours.split('')"
                  :key="i"
                  :class="
                    h === '峰' ? 'peak' : h === '谷' ? 'valley' : 'normal'
                  "
                  @click="
                    form.hours =
                      form.hours.slice(0, i) +
                      (h === '平' ? '峰' : h === '峰' ? '谷' : '平') +
                      form.hours.slice(Number(i) + 1)
                  "
                >
                  {{ i }}<br />{{ h }}
                </button>
              </div></template
            >
          </template>
          <template v-if="op === 'energyRead'"
            ><b>{{ meter }} · {{ unit(current?.config.kind) }}</b>
            <p v-if="form.replace">{{ when(form.observed) }} · 更正原读数</p>
            <label v-else
              >抄表时间（上海）<input
                v-model="form.observed"
                type="datetime-local"
                step="1"
                required
            /></label>
            <label
              >累计读数<input
                v-model.number="form.value"
                type="number"
                min="0"
                step="0.000001"
                required
            /></label>
          </template>
          <template v-if="op === 'energyPost'"
            ><b>{{ month }} · 全厂计费表</b>
            <div v-for="(fee, k) in data?.fees" :key="k" class="spreadline">
              {{ k }}<b>{{ cash(fee) }}</b>
            </div>
            <p class="warn">
              以上费用将替换同类公共费用。移出计费范围的已关联项目会清零，其他手工项目保留。无分摊记录时默认按产量。确认后请到生产成本重新核算。
            </p>
            <label class="check"
              ><input
                required
                type="checkbox"
                v-model="ack"
              />已核实表计归属、费率与费用未重复</label
            >
          </template>
          <label
            >操作说明<input required v-model.trim="form.note" maxlength="200"
          /></label>
        </fieldset>
        <p class="warn" role="alert" v-if="failure">{{ failure }}</p>
        <div class="inlineops use">
          <button class="primary" :disabled="busy || !can(op)">
            {{ retry ? '原单重试' : '确认保存' }}</button
          ><button type="button" class="btn" @click="close">取消</button>
        </div>
      </form>
    </dialog>
  </section>
</template>
<style scoped src="./desk.css"></style>
<style scoped>
.ems {
  max-width: 1260px;
}
.scope select {
  max-width: 100%;
}
.tiles {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 12px;
  margin: 18px 0;
}
.tiles button {
  display: block;
  text-align: left;
  border-radius: 12px;
  background: white;
  padding: 16px;
  border: 1px solid #dde5ec;
  color: #5e7186;
  line-height: 1.6;
}
.tiles .picked,
.tiles button:hover {
  border-color: var(--accent);
  background: color-mix(in srgb, var(--accent) 5%, white);
}
.tiles b {
  display: inline-flex;
  align-items: center;
  gap: 7px;
  color: var(--accent);
  font-size: 15px;
}
.tiles strong {
  display: block;
  color: #1b3447;
  font-size: clamp(17px, 1.5vw, 24px);
  margin: 8px 0 2px;
  overflow-wrap: anywhere;
}
small {
  font-size: 12px;
  font-weight: 400;
  color: #66798a;
}
.chart {
  padding: 0;
  display: flex;
  align-items: stretch;
  height: 170px;
  gap: 4px;
  margin: 20px 0 32px;
  background: repeating-linear-gradient(
    to top,
    #e3edf2 0px,
    #e3edf2 1px,
    transparent 1px,
    transparent 25%
  );
}
.chart button {
  gap: 0;
  flex: 1;
  display: flex;
  flex-direction: column;
  justify-content: flex-end;
  background: none;
  position: relative;
  min-width: 0;
  padding: 0;
  border: 0;
}
.chart button.active {
  background: #ebf1f5;
}
.chart small {
  white-space: nowrap;
  position: absolute;
  bottom: -21px;
  align-self: center;
}
.chart i {
  width: min(80%, 26px);
  margin: 0 auto;
}
.detail {
  padding: 11px 14px;
  background: #f3f7fa;
  border-radius: 8px;
  font-size: 13px;
  line-height: 1.8;
}
.legend {
  display: flex;
  gap: 16px;
  font-size: 13px;
}
.legend span:before {
  content: '';
  display: inline-block;
  width: 10px;
  height: 10px;
  border-radius: 3px;
  margin-right: 6px;
  background: #087e71;
}
.peak,
.legend span:first-child:before {
  background: #ce793d;
}
.normal {
  background: #087e71;
}
.valley,
.legend span:last-child:before {
  background: #548ccc;
}
.hours {
  width: 100%;
  display: grid;
  grid-template-columns: repeat(24, 1fr);
  gap: 2px;
  text-align: center;
  color: white;
  line-height: 1.55;
  font-size: 12px;
}
.hours button { display:block; }
.hours > * {
  border: 0;
  color: white;
  padding: 4px 0;
  border-radius: 3px;
}
.hours.edit {
  grid-template-columns: repeat(6, 1fr);
}
.pair {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 10px;
  margin: 0;
}
fieldset input,
fieldset select {
  min-width: 0;
  width: 100%;
}
label.check {
  display: flex;
  align-items: center;
}
.check input {
  width: auto;
}
code {
  word-break: break-all;
  color: #057564;
}
@media (max-width: 820px) {
  .tiles {
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 8px;
  }
  .tiles button {
    padding: 11px;
  }
  .hours {
    grid-template-columns: repeat(12, 1fr);
  }
  .chart {
    gap: 1px;
    height: 140px;
  }
  .scope {
    gap: 6px;
  }
}
</style>
