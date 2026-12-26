<script setup lang="ts">
import { computed, ref, watch, onUnmounted } from 'vue';
import { ArrowLeft, Download, Monitor, RefreshCw } from 'lucide-vue-next';
import { request, fmt, date, type Row } from './api';
import { download } from './excel';
import BatchUsage from './BatchUsage.vue';
import ShiftDesk from './ShiftDesk.vue';
const props = defineProps<{
  mode: string;
  state: Row;
  session: Row;
  device: string;
  paired?: Row;
  onsite: boolean;
  offline: boolean;
  orders: Row[];
  lots: Row[];
}>();
const emit = defineEmits(['go', 'reload', 'toast']);
const target = ref<Row>();
const day = ref(''),
  line = ref(0),
  detail = ref(''),
  data = ref<Row>(),
  error = ref(''),
  loading = ref(false);
const daily = computed(() => props.mode === 'daily');
const rows = (key: string): Row[] => props.state[key] || [];
let reading = false,
  rerun = false,
  disposed = false;
onUnmounted(() => {
  disposed = true;
});
async function refresh() {
  if (reading) {
    rerun = true;
    return;
  }
  reading = true;
  loading.value = true;
  do {
    rerun = false;
    const chosen = day.value;
    try {
      if (props.offline) throw Error('网络中断');
      if (!props.state.now) break;
      const next = await request(
        'production-day' + (chosen ? '?day=' + encodeURIComponent(chosen) : ''),
      );
      if (!next.slots) throw Error('日报响应不完整');
      if (chosen === day.value) {
        data.value = next;
        error.value = '';
      }
    } catch (e: any) {
      error.value = e.message;
    }
  } while (rerun && !disposed);
  reading = false;
  loading.value = false;
}
watch(day, () => {
  detail.value = '';
  data.value = undefined;
  refresh();
});
watch([() => props.state.now, () => props.offline], refresh, {
  immediate: true,
});
watch(line, () => {
  detail.value = '';
});
const stale = computed(() => props.offline || !!error.value);
const lines = computed(() =>
  rows('lines').map((l) => {
    const o = props.orders.find((x) => x.line === l.id && x.state === '生产中');
    const b =
      o && rows('batches').find((x) => x.wo === o.code && x.state === '生产中');
    const checks = b ? rows('checks').filter((x) => x.batch === b.code) : [];
    const allocations = b
      ? rows('allocations').filter((x) => x.batch === b.code)
      : [];
    const grants = rows('grants').filter((g) =>
      allocations.some((a) => a.id === g.allocation),
    );
    const alerts: string[] = [];
    const faults = rows('faults').filter((x) => x.line === l.id);
    if (faults.length)
      alerts.push(faults.map((x) => x.device).join('、') + ' 停用');
    if (b) {
      if (checks.some((x) => !x.passed && !x.recheck)) alerts.push('质检异常');
      if (
        allocations.some(
          (a) =>
            a.qty > 0 && props.lots.some((x) => x.code === a.lot && x.danger),
        )
      )
        alerts.push('冻结或过期');
      if (
        grants.some(
          (g) =>
            g.blocked || Date.parse(g.expires) <= Date.parse(props.state.now),
        )
      )
        alerts.push('授权待核账');
      if (b.industry && [b.industry.bulkPhase,b.industry.finalPhase].some(s=>['隔离','已拒绝'].includes(s)))
        alerts.push('专项质检异常');
      if (!b.industry?.cleared && !checks.some((x) => x.kind === '清场' && x.passed && x.photo))
        alerts.push('待清场');
      if (
        (b.due && Date.parse(b.due) <= Date.parse(props.state.now)) ||
        (b.rules.mode === '数量' && b.qty >= b.rules.limit)
      )
        alerts.push('已到分批条件');
      if (
        Date.parse(props.state.now) - Date.parse(b.last_report || b.started) >=
        (b.config.interval || 60) * 60000
      )
        alerts.push('报工到期');
    }
    const slots: Row[] =
      data.value?.slots.filter((x: Row) => x.line === l.id) || [];
    const sum = (shift: string) =>
      slots.find((x) => x.shift === shift)?.confirmed || 0;
    const plan=data.value?.plans?.find((x:Row)=>x.line===l.id)?.plan??0;
    const pending = slots.reduce((n, x) => n + x.pending, 0);
    return {
      ...l,
      id: l.id,
      name: l.name,
      order: o,
      batch: b?.code ?? null,
      product: rows('products').find((p) => p.code === b?.product)?.name,
      yield: rows('totals').find((t) => t.batch === b?.code)?.yield_pct,
      grants: grants.length,
      alerts,
      plan,
      pending,
      day: sum('白班'),
      night: sum('夜班'),
      confirmed: sum('白班') + sum('夜班'),
      current: sum(data.value?.shift),
    };
  }),
);
const selected = (id: number) => !line.value || id === line.value;
const visible = computed(() => lines.value.filter((x) => selected(x.id)));
const totals = computed(() =>
  visible.value.reduce(
    (s, l) => ({
      day: s.day + l.day,
      night: s.night + l.night,
      pending: s.pending + l.pending,
      plan: s.plan + l.plan,
    }),
    { day: 0, night: 0, pending: 0, plan: 0 },
  ),
);
const details = computed<Row[]>(
  () => data.value?.details.filter((r: Row) => selected(r.line)) || [],
);
const batches = computed(() => {
  const codes = new Set(details.value.map((x) => x.batch));
  return ((data.value?.totals || []) as Row[])
    .filter((x) => codes.has(x.batch))
    .map((t): Row & { usage: Row[] } => {
      const usage = ((data.value?.usage || []) as Row[]).filter((x) => x.batch === t.batch);
      const issues = [];
      if (t.yield_pct == null) issues.push('缺投料或净重');
      else if (t.yield_pct > 100) issues.push('出成率超 100%');
      if (usage.some((x) => x.variance > 0)) issues.push('用料超标');
      if (usage.some((x) => x.standard == null)) issues.push('标准未录');
      if (
        data.value?.issues?.includes(t.batch)
      )
        issues.push('质检异常');
      return { ...t, batch: t.batch, issues: issues.join(' · '), usage };
    });
});
const expanded = computed(() =>
  batches.value.find((x) => x.batch === detail.value),
);
const num = (v: number | null, unit = '') => (v == null ? '—' : fmt(v) + unit);
function exportDay() {
  if (!data.value || stale.value) return;
  const d = data.value.day;
  download('生产日报-' + d + (line.value ? '-' + line.value + '号线' : ''), [
    [
      '生产日',
      d,
      '上海时间 ' +
        data.value.morning +
        ' 至次日 ' +
        data.value.nextMorning +
        '，夜班 ' +
        data.value.evening +
        ' 开始',
      '生成时间',
      data.value.now,
    ],
    ['产线', '当日计划（箱）', '白班已确认', '夜班已确认', '合计', '待确认'],
    ...visible.value.map((l) => [
      l.name,
      l.plan,
      l.day,
      l.night,
      l.confirmed,
      l.pending,
    ]),
    [
      '合计',
      totals.value.plan,
      totals.value.day,
      totals.value.night,
      totals.value.day + totals.value.night,
      totals.value.pending,
    ],
    [],
    [
      '产线',
      '班次',
      '工单',
      '批次',
      '产品',
      '已确认（箱）',
      '待确认（箱）',
      '报废 kg',
      '散料 kg',
    ],
    ...details.value.map((r) => [
      r.line,
      r.shift,
      r.wo,
      r.batch,
      r.name,
      r.confirmed,
      r.pending,
      r.scrap,
      r.loose,
    ]),
    [],
    ['整批累计，跨日批次请勿重复相加'],
    ['批次', '状态', '原料实耗 kg', '成品净重 kg', '出成率 %', '核查项'],
    ...batches.value.map((b) => [
      b.batch,
      b.state,
      b.input_kg,
      b.output_kg,
      b.yield_pct,
      b.issues,
    ]),
    [],
    ['批次', '物料', '单位', '净耗', '标准', '差异', '包材损耗率 %'],
    ...batches.value.flatMap((b) =>
      b.usage.map((u) => [
        b.batch,
        u.name,
        u.unit,
        u.net,
        u.standard,
        u.variance,
        u.packaging_loss_pct,
      ]),
    ),
  ]);
}
</script>
<template>
  <div class="production">
    <div class="heading">
      <div>
        <h1>{{ daily ? '生产日报' : '交接班' }}</h1>
        <p v-if="data">
          上海时间 · 白班 {{ data.morning }}–{{ data.evening }} · 夜班
          {{ data.evening }}–次日 {{ data.nextMorning }}
        </p>
      </div>
      <div class="tools">
        <button class="btn" @click="emit('go', 'home')">
          <ArrowLeft :size="16" />总览
        </button>
        <button class="btn" @click="emit('go', daily ? 'shifts' : 'daily')">
          {{ daily ? '交接班' : '生产日报' }}
        </button>
        <button class="btn" @click="emit('go', 'screen')">
          <Monitor :size="16" />生产大屏
        </button>
      </div>
    </div>
    <div class="spread controls">
      <div class="row">
        <label
          >生产日
          <input
            type="date"
            aria-label="生产日"
            :value="day || data?.day"
            @change="day = ($event.target as HTMLInputElement).value"
        /></label>
        <button class="link" @click="day = ''">回到当日</button>
        <select v-if="daily" v-model="line" aria-label="按产线筛选">
          <option :value="0">全部产线</option>
          <option v-for="l in lines" :value="l.id">{{ l.name }}</option>
        </select>
      </div>
      <div class="row">
        <small v-if="data">数据时间 {{ date(data.now) }}</small
        ><button
          class="btn"
          :disabled="loading"
          @click="
            emit('reload');
            refresh();
          "
        >
          <RefreshCw :size="15" />刷新
        </button>
        <button
          v-if="daily"
          class="primary"
          :disabled="stale || !data || loading"
          @click="exportDay"
        >
          <Download :size="16" />导出日报
        </button>
      </div>
    </div>
    <div v-if="stale" class="warning fail">
      {{ error || '网络中断' }} · 数据未更新，操作已暂停
    </div>
    <p v-if="!data && !stale">正在读取班次数据…</p>
    <ShiftDesk
      v-if="data && !daily"
      :data="data"
      :target="target"
      :lines="lines"
      :writable="onsite && !stale"
      :paired="paired"
      :session="session"
      :device="device"
      @saved="
        emit('toast', $event);
        emit('reload');
        refresh();
      "
      @day="
        target = $event;
        day = $event.day;
      "
    />
    <template v-if="data && daily">
      <div class="numbers">
        <div
          class="card"
          v-for="[title, value] in [
            ['已确认合计', totals.day + totals.night],
            ['白班产量', totals.day],
            ['夜班产量', totals.night],
            ['待确认', totals.pending],
          ]"
        >
          <small>{{ title }}（箱）</small
          ><strong>{{ fmt(Number(value)) }}</strong>
        </div>
      </div>
      <section class="card">
        <div class="cardhead">
          <h2>产线产量 · 箱</h2>
          <p>按工单计划日列计划量，实际产量按报工发生时间统计，含跨日工单。</p>
        </div>
        <div class="scroll">
          <table>
            <thead>
              <tr>
                <th>产线</th>
                <th>计划</th>
                <th>白班</th>
                <th>夜班</th>
                <th>已确认合计</th>
                <th>待确认</th>
                <th>计划达成率</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="l in visible" :key="l.id">
                <td>{{ l.name }}</td>
                <td>{{ fmt(l.plan) }}</td>
                <td>{{ fmt(l.day) }}</td>
                <td>{{ fmt(l.night) }}</td>
                <td>
                  <b>{{ fmt(l.confirmed) }}</b>
                </td>
                <td :class="{ warntext: l.pending }">{{ fmt(l.pending) }}</td>
                <td>
                  {{
                    l.plan
                      ? ((100 * l.confirmed) / l.plan).toFixed(1) + '%'
                      : '—'
                  }}
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </section>
      <section class="card">
        <div class="cardhead">
          <h2>班次报工明细</h2>
          <p>报废和散料只汇总已确认报工。缺少记录时显示“—”。</p>
        </div>
        <div class="scroll">
          <table>
            <thead>
              <tr>
                <th>产线</th>
                <th>班次</th>
                <th>批次</th>
                <th>产品</th>
                <th>已确认 / 待确认（箱）</th>
                <th>报废 kg</th>
                <th>散料 kg</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="r in details">
                <td>{{ r.line }} 号线</td>
                <td>{{ r.shift }}</td>
                <td>{{ r.batch }}</td>
                <td>{{ r.name }}</td>
                <td>{{ fmt(r.confirmed) }} / {{ fmt(r.pending) }}</td>
                <td>{{ num(r.scrap) }}</td>
                <td>{{ num(r.loose) }}</td>
              </tr>
            </tbody>
          </table>
        </div>
        <div class="empty" v-if="!details.length">暂无报工记录</div>
      </section>
      <section v-if="batches.length" class="card">
        <div class="cardhead">
          <h2>用料损耗与异常核查</h2>
          <p>
            下表为当日有报工的整批累计值。在产批次为暂计，跨日批次请勿重复相加。
          </p>
        </div>
        <div class="scroll">
          <table>
            <thead>
              <tr>
                <th>批次</th>
                <th>状态</th>
                <th>原料实耗 kg</th>
                <th>成品净重 kg</th>
                <th>出成率</th>
                <th>核查项</th>
                <th></th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="b in batches">
                <td>{{ b.batch }}</td>
                <td>{{ b.state }}</td>
                <td>{{ num(b.input_kg) }}</td>
                <td>{{ num(b.output_kg) }}</td>
                <td>{{ num(b.yield_pct, '%') }}</td>
                <td class="warntext">{{ b.issues || '—' }}</td>
                <td>
                  <button
                    class="link"
                    @click="detail = detail === b.batch ? '' : b.batch"
                  >
                    {{ detail === b.batch ? '收起' : '用料明细' }}
                  </button>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </section>
      <BatchUsage v-if="expanded" :total="expanded" :usage="expanded.usage" />
    </template>
  </div>
</template>
<style scoped>
.controls {
  margin-bottom: 16px;
  flex-wrap: wrap;
}
.numbers {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: 14px;
}
.numbers .card {
  padding: 16px 20px;
}
.numbers strong {
  display: block;
  font-size: 26px;
}
.numbers .card:first-child strong {
  color: var(--green);
}
.production section {
  margin-top: 16px;
  overflow: hidden;
}
@media (max-width: 760px) {
  .numbers {
    grid-template-columns: 1fr 1fr;
    gap: 9px;
  }
  .numbers .card {
    padding: 12px;
  }
}
</style>
