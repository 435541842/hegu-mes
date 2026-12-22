<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import {
  Monitor,
  CalendarDays,
  UsersRound,
  Boxes,
  ChartNoAxesCombined,
  Factory,
  ClipboardList,
  ChevronRight,
  TriangleAlert,
  CircleAlert,
  ArrowUpRight,
  PackageCheck,
  ArrowUpDown,
  X,
  ClipboardCheck,
  ChartColumn,
  Percent,
} from 'lucide-vue-next';
import { fmt, type Row } from './api';
const props = defineProps<{
  widgets?: string[];
  canTransfer: boolean;
  canManage: boolean;
  rows: Row[];
  lines: Row[];
  alerts: Row[];
  checks: number;
  today: string;
  summary: Row[];
  alertCount?: number;
  paged?: boolean;
  pending: number;
  late: number;
}>();
const emit = defineEmits(['go', 'order']);
const day = ref('今日'),
  filter = ref('全部'),
  byRate = ref(false);
const selected = ref<number>(),
  hovered = ref<number>(),
  sortByRate = ref<boolean>(),
  page = ref(0);
const items = computed(() =>
  props.rows.filter(
    (o) =>
      day.value === '全部' || o.day === props.today || o.state === '生产中',
  ),
);
const grouped = computed(() =>
  props.summary.filter(
    (o) => day.value === '全部' || o.today || o.state === '生产中',
  ),
);
const count = computed(() => grouped.value.reduce((n, o) => n + o.n, 0));
const plan = computed(() => grouped.value.reduce((n, o) => n + o.plan, 0));
const output = computed(() => grouped.value[0]?.done != null ? grouped.value : items.value);
const actual = computed(() => output.value.reduce((n, o) => n + o.done, 0));
const lineBars = computed(() => {
  const map = new Map<
    number,
    { line: number; name: string; plan: number; done: number; running: boolean }
  >();
  for (const l of props.lines)
    map.set(l.id, {
      line: l.id,
      name: l.name,
      plan: 0,
      done: 0,
      running: false,
    });
  for (const o of grouped.value) {
    const l = map.get(o.line);
    if (l) {
      l.plan += o.plan;
      l.running ||= o.state === '生产中';
    }
  }
  for (const o of output.value) {
    const l = map.get(o.line);
    if (l) l.done += o.done;
  }
  return [...map.values()].map((l) => ({
    ...l,
    rate: l.plan ? Math.round((1000 * l.done) / l.plan) / 10 : 0,
  }));
});
const bars = computed(() =>
  lineBars.value.filter((b) => b.plan > 0 || b.done > 0),
);
const activeBar = computed(() =>
  bars.value.find((b) => b.line === (hovered.value ?? selected.value)),
);
const scale = computed(() => {
  const max = Math.max(
    byRate.value ? 100 : 1,
    ...bars.value.map((b) =>
      byRate.value ? b.rate : Math.max(b.plan, b.done),
    ),
  );
  const unit = Math.pow(10, Math.floor(Math.log10(max / 4)));
  return Math.ceil(max / 4 / unit) * unit * 4;
});
const rate = computed(() =>
  plan.value ? (actual.value * 100) / plan.value : 0,
);
const stats = computed(() => [
  {
    title: '计划产量',
    value: fmt(plan.value),
    unit: '箱',
    icon: ClipboardList,
    color: 'blue',
    sub: fmt(count.value) + ' 张生产工单',
    page: 'orders',
  },
  {
    title: '已报产量',
    value: fmt(actual.value),
    unit: '箱',
    icon: Boxes,
    color: 'green',
    sub: '已确认的报工数量',
    page: 'reports',
  },
  {
    title: '计划达成率',
    value: plan.value ? rate.value.toFixed(1) : '—',
    unit: '%',
    icon: ChartNoAxesCombined,
    color: 'violet',
    sub:
      (actual.value > plan.value ? '超出 ' : '剩余 ') +
      fmt(Math.abs(plan.value - actual.value)) +
      ' 箱',
    page: 'reports',
  },
  {
    title: '生产中产线',
    value: lineBars.value.filter((l) => l.running).length,
    unit: '/ ' + props.lines.length + ' 条',
    icon: Factory,
    color: 'orange',
    sub: '按在产工单统计',
    page: 'orders',
  },
]);
const mini = computed(() =>
  ['plan', 'done'].map((key) => {
    const values = lineBars.value.map((l) =>
      key === 'plan' ? l.plan : l.done,
    );
    const max = Math.max(1, ...values);
    return values.map((v) => 1 + (31 * v) / max);
  }),
);
const status = computed(() =>
  ['生产中', '待开工', '已完工'].map((label, i) => ({
    label,
    count: grouped.value
      .filter((x) => x.state === label)
      .reduce((n, o) => n + o.n, 0),
    color: ['#0aa68e', '#f4ac46', '#517eea'][i],
  })),
);
const ring = computed(() => {
  let last = 0;
  if (!count.value) return '#edf1f5';
  return (
    'conic-gradient(' +
    status.value
      .map((s) => {
        const start = last;
        last += (s.count / count.value) * 100;
        return s.color + ' ' + start + '% ' + last + '%';
      })
      .join(',') +
    ')'
  );
});
const ordered = computed(() =>
  items.value
    .filter(
      (o) =>
        (!selected.value || selected.value === o.line) &&
        (filter.value === '全部' || o.state === filter.value),
    )
    .sort((a, b) =>
      sortByRate.value !== undefined
        ? sortByRate.value
          ? b.percent - a.percent
          : a.percent - b.percent
        : Number(b.state === '生产中') - Number(a.state === '生产中') ||
          a.line - b.line,
    ),
);
const lastPage = computed(() =>
  Math.max(0, Math.ceil(ordered.value.length / 10) - 1),
);
watch([filter, selected, sortByRate, day], () => (page.value = 0));
watch(lastPage, (n) => (page.value = Math.min(n, page.value)));
watch(day, () => {
  selected.value = undefined;
  filter.value = '全部';
  hovered.value = undefined;
});
watch(bars, (b) => {
  if (!b.some((x) => x.line === selected.value)) selected.value = undefined;
});
const visible = computed(() =>
  ordered.value.slice(page.value * 10, page.value * 10 + 10),
);
const tasks = computed(
  () =>
    (props.alertCount ?? props.alerts.length) + props.checks + props.pending,
);
</script>
<template>
  <div class="homeboard">
    <div class="heading">
      <div>
        <h1>生产总览</h1>
        <p>
          生产日 {{ today }} ·
          {{ day === '今日' ? '含跨日生产中的工单' : '全部工单' }}
        </p>
      </div>
      <div class="tools dash-actions">
        <button v-if="canTransfer" class="btn" @click="emit('go', 'transfers')">
          任务中心
        </button>
        <button v-if="canManage" class="btn" @click="emit('go', 'management')">
          管理报表
        </button>
        <button class="btn" @click="emit('go', 'incidents')">异常处置</button>
        <button class="btn" @click="emit('go', 'shifts')">
          <UsersRound :size="16" />交接班
        </button>
        <button class="btn" @click="emit('go', 'daily')">
          <CalendarDays :size="16" />生产日报
        </button>
        <button class="primary" @click="emit('go', 'screen')">
          <Monitor :size="16" />生产大屏
        </button>
        <div class="switch">
          <button
            v-for="v in ['今日', '全部']"
            :class="{ active: day === v }"
            :aria-pressed="day === v"
            @click="day = v"
          >
            {{ v }}
          </button>
        </div>
      </div>
    </div>
    <div class="widget-order">
    <slot/>
    <div class="kpis" v-if="!widgets||widgets.includes('metrics')" :style="{order:widgets?.indexOf('metrics')??0}">
      <button
        class="card kpi"
        v-for="(item, i) in stats"
        :key="item.title"
        @click="emit('go', item.page)"
      >
        <div class="spread">
          <i :class="item.color"><component :is="item.icon" :size="18" /></i
          ><span>{{ item.title }}</span>
        </div>
        <div class="metric" :class="{ long: String(item.value).length > 8 }">
          {{ item.value }}<small>{{ item.unit }}</small>
        </div>
        <small>{{ item.sub }}</small>
        <svg v-if="i < 2" class="mini" viewBox="0 0 88 36" aria-hidden="true">
          <rect
            v-for="(h, j) in mini[i]"
            :key="j"
            :x="(88 * j) / lineBars.length"
            :width="64 / lineBars.length"
            rx="1"
            :y="35 - h"
            :height="h"
          />
        </svg>
        <svg
          v-if="i === 2"
          class="mini gauge"
          viewBox="0 0 64 40"
          aria-hidden="true"
        >
          <path d="M6 33 A26 26 0 0 1 58 33" stroke="#e7e8ff" />
          <path
            d="M6 33 A26 26 0 0 1 58 33"
            stroke="#7c69d7"
            pathLength="100"
            :stroke-dasharray="Math.min(100, rate) + ' 100'"
          />
        </svg>
        <div v-if="i === 3" class="mini dots" aria-hidden="true">
          <b v-for="l in lineBars" :key="l.line" :class="{ on: l.running }" />
        </div>
      </button>
    </div>
    <div class="dash-grid" v-if="!widgets||widgets.includes('charts')" :style="{order:widgets?.indexOf('charts')??1}">
      <section class="card line-chart">
        <div class="spread">
          <h2>各产线产量对比</h2>
          <div class="switch">
            <button
              :aria-pressed="!byRate"
              :class="{ active: !byRate }"
              @click="byRate = false"
            >
              <ChartColumn :size="14" />产量
            </button>
            <button
              :aria-pressed="byRate"
              :class="{ active: byRate }"
              @click="byRate = true"
            >
              <Percent :size="14" />达成率
            </button>
          </div>
        </div>
        <div class="chart-caption">
          <strong v-if="activeBar"
            >{{ activeBar.name }} · {{ fmt(activeBar.done) }} /
            {{ fmt(activeBar.plan) }} 箱 · {{ activeBar.rate }}%</strong
          >
          <template v-else-if="!byRate"
            ><i />计划产量<i />已报产量 <small>单位 · 箱</small></template
          >
          <template v-else
            >计划达成率 · % <small>虚线为 100% 目标</small></template
          >
        </div>
        <div v-if="bars.length" class="plot-scroll">
          <div
            class="line-plot"
            :style="{ minWidth: Math.max(bars.length * 40, 200) + 'px' }"
          >
            <div
              v-for="v in [4, 3, 2, 1, 0]"
              class="gridline"
              :style="{ bottom: v * 25 + '%' }"
            >
              <small>{{ fmt((v * scale) / 4) }}</small>
            </div>
            <div
              v-if="byRate"
              class="target"
              :style="{ bottom: 10000 / scale + '%' }"
            ></div>
            <button
              v-for="b in bars"
              :key="b.line"
              class="line-bar"
              :class="{ dim: selected && selected !== b.line }"
              :aria-pressed="selected === b.line"
              :aria-label="
                b.name +
                '，已报' +
                b.done +
                '箱，计划' +
                b.plan +
                '箱，达成率' +
                b.rate +
                '%'
              "
              @mouseenter="hovered = b.line"
              @mouseleave="hovered = undefined"
              @focus="hovered = b.line"
              @blur="hovered = undefined"
              @click="
                selected = selected === b.line ? undefined : b.line;
                hovered = undefined;
              "
            >
              <b
                v-if="!byRate"
                class="goal"
                :style="{ height: (100 * b.plan) / scale + '%' }"
              ></b>
              <b
                class="produced"
                :style="{
                  height: (100 * (byRate ? b.rate : b.done)) / scale + '%',
                }"
              ></b>
              <span>{{ String(b.line).padStart(2, '0') }}线</span>
            </button>
          </div>
        </div>
        <div v-else class="empty">暂无生产工单</div>
      </section>
      <section class="card status-chart">
        <div class="spread">
          <h2>工单状态</h2>
          <button class="link" @click="emit('go', 'orders')">
            工单管理<ChevronRight :size="14" />
          </button>
        </div>
        <div class="status-view">
          <button
            class="donut"
            :style="{ background: ring }"
            aria-label="显示全部工单状态"
            @click="filter = '全部'"
          >
            <div>
              <strong>{{ fmt(count) }}</strong
              ><small>工单总数</small>
            </div>
          </button>
          <div class="states">
            <button
              v-for="s in status"
              :key="s.label"
              @click="filter = filter === s.label ? '全部' : s.label"
              :aria-pressed="filter === s.label"
            >
              <i :style="{ background: s.color }" />{{ s.label
              }}<b>{{ fmt(s.count) }}</b
              ><small
                >{{ count ? Math.round((100 * s.count) / count) : 0 }}%</small
              >
            </button>
          </div>
        </div>
      </section>
    </div>
    <div class="dash-grid" v-if="!widgets||widgets.includes('progress')" :style="{order:widgets?.indexOf('progress')??2}">
      <section class="card tablecard">
        <div class="spread cardhead">
          <h2>实时生产进度</h2>
          <button
            v-if="selected"
            class="filter-tag"
            @click="selected = undefined"
          >
            {{ selected }} 号线 <X :size="14" />
          </button>
          <select v-model="filter" aria-label="工单状态">
            <option>全部</option>
            <option v-for="s in status">{{ s.label }}</option>
          </select>
        </div>
        <div class="scroll">
          <table>
            <thead>
              <tr>
                <th>产线</th>
                <th>生产产品</th>
                <th>已报 / 计划 (箱)</th>
                <th
                  :aria-sort="
                    sortByRate === undefined
                      ? 'none'
                      : sortByRate
                        ? 'descending'
                        : 'ascending'
                  "
                >
                  <button
                    @click="
                      sortByRate =
                        sortByRate === undefined
                          ? true
                          : sortByRate
                            ? false
                            : undefined
                    "
                  >
                    完成进度 <ArrowUpDown :size="13" />{{
                      sortByRate === undefined ? '' : sortByRate ? '↓' : '↑'
                    }}
                  </button>
                </th>
                <th>状态</th>
              </tr>
            </thead>
            <tbody>
              <tr
                class="click"
                v-for="o in visible"
                :key="o.code"
                tabindex="0"
                @keydown.enter="emit('order', o)"
                @click="emit('order', o)"
              >
                <td>
                  <strong>{{ String(o.line).padStart(2, '0') }} 线</strong>
                </td>
                <td>
                  {{ o.name }}<small class="wo">{{ o.code }}</small>
                </td>
                <td>
                  {{ fmt(o.done) }} <small>/ {{ fmt(o.plan) }}</small>
                </td>
                <td>
                  <div class="progress">
                    <i
                      ><b
                        :style="{ width: Math.min(100, o.percent) + '%' }" /></i
                    >{{ o.percent }}%
                  </div>
                </td>
                <td>
                  <span
                    class="pill"
                    :class="
                      o.state === '生产中'
                        ? 'ok'
                        : o.state === '待开工'
                          ? 'warn'
                          : 'info'
                    "
                    >{{ o.state }}</span
                  >
                </td>
              </tr>
            </tbody>
          </table>
        </div>
        <p v-if="!visible.length" class="empty">没有符合条件的工单明细</p>
        <div v-if="lastPage" class="spread paging">
          <small
            >{{ page + 1 }} / {{ lastPage + 1 }} 页 · 当前明细
            {{ ordered.length }} 张</small
          >
          <div class="tools">
            <button :disabled="!page" class="btn" @click="page--">上一页</button
            ><button class="btn" :disabled="page === lastPage" @click="page++">
              下一页
            </button>
          </div>
        </div>
        <p v-if="paged" class="page-note">
          指标按全部工单汇总。此表只列已加载明细，完整记录请到生产工单查询。
        </p>
      </section>
      <section class="card alerts">
        <div class="spread">
          <h2>待处理事项</h2>
          <span class="count">{{ tasks }}</span>
        </div>
        <button v-if="pending" @click="emit('go', 'workflow')" class="alert">
          <i class="violet"><ClipboardCheck :size="18" /></i>
          <div>
            <strong>流程待审</strong
            ><small
              >{{ pending }} 笔待办理{{
                late ? '，其中 ' + late + ' 笔超时' : ''
              }}</small
            >
          </div>
          <ArrowUpRight :size="16" />
        </button>
        <button v-if="checks" @click="emit('go', 'qc')" class="alert">
          <i class="blue"><PackageCheck :size="18" /></i>
          <div>
            <strong>成品待放行</strong
            ><small>{{ checks }} 个批次等待质检</small>
          </div>
          <ArrowUpRight :size="16" />
        </button>
        <button
          v-for="a in alerts.slice(0, 6)"
          :key="a.code"
          @click="emit('go', 'stock')"
          class="alert"
        >
          <i :class="a.danger ? 'red' : 'orange'"
            ><component :is="a.danger ? CircleAlert : TriangleAlert" :size="18"
          /></i>
          <div>
            <strong>{{ a.name }}</strong
            ><small>{{ a.code }} · {{ a.supplier }}</small>
          </div>
          <span :class="a.danger ? 'dangertext' : 'warntext'">{{
            a.status
          }}</span>
        </button>
        <button
          v-if="(alertCount ?? alerts.length) > 6"
          class="link all-alerts"
          @click="emit('go', 'stock')"
        >
          查看全部库存预警<ChevronRight :size="15" />
        </button>
        <p v-if="!tasks" class="empty">暂无待办</p>
      </section>
    </div>
  </div>
    </div>
</template>
<style scoped>
.widget-order{display:flex;flex-direction:column;gap:16px}
.widget-order>.kpis{margin:0}
.widget-order>.dash-grid{min-width:0}
.homeboard {
  container-type: inline-size;
}
.heading {
  gap: 14px;
  flex-wrap: wrap;
}
.dash-actions {
  gap: 8px;
}
.dash-actions button {
  font-size: 13px;
  padding: 8px 11px;
}
.kpi {
  position: relative;
  padding: 16px 19px 17px;
  overflow: hidden;
}
.kpi .spread {
  justify-content: flex-start;
  gap: 9px;
}
.kpi .spread i {
  width: 31px;
  height: 31px;
  border-radius: 9px;
}
.metric {
  font-size: 31px;
  margin: 7px 0 4px;
}
.metric.long {
  font-size: 23px;
  overflow-wrap: anywhere;
}
.mini {
  position: absolute;
  right: 16px;
  bottom: 18px;
  width: 30%;
  max-width: 90px;
  fill: #7d9fea;
  pointer-events: none;
}
.kpi:nth-child(2) .mini {
  fill: #47bea4;
}
.gauge {
  fill: none;
  stroke-width: 7;
  stroke-linecap: round;
  width: 24%;
}
.dots {
  display: grid;
  grid-template-columns: repeat(5, 1fr);
  gap: 4px;
  max-width: 59px;
  max-height: 42px;
  overflow: hidden;
}
.dots b {
  aspect-ratio: 1;
  border-radius: 2px;
  background: #dee7ef;
}
.dots b.on {
  background: #efaa42;
}
.dash-grid {
  grid-template-columns: minmax(0, 1.9fr) minmax(326px, 1fr);
  align-items: stretch;
}
.dash-grid .card {
  min-width: 0;
}
.line-chart,
.status-chart {
  padding: 18px 21px;
  min-height: 280px;
}
.line-chart .switch button {
  padding: 4px 9px;
  font-size: 12px;
  gap: 4px;
}
.line-chart > .spread,
.status-chart > .spread {
  min-height: 34px;
}
.chart-caption {
  display: flex;
  align-items: center;
  gap: 7px;
  height: 35px;
  font-size: 12px;
  color: #54677a;
}
.chart-caption strong {
  font-weight: 500;
  color: #037263;
}
.chart-caption i,
.states i {
  border-radius: 3px;
  display: block;
  width: 10px;
  height: 10px;
  background: #cdddfe;
}
.chart-caption i:nth-child(2) {
  margin-left: 12px;
  background: #0eaa93;
}
.chart-caption small {
  margin-left: auto;
}
.plot-scroll {
  overflow-x: auto;
  scrollbar-width: thin;
  padding: 11px 2px 29px 50px;
}
.line-plot {
  height: 156px;
  position: relative;
  display: flex;
}
.gridline {
  pointer-events: none;
}
.gridline small {
  top: -9px;
}
.target {
  position: absolute;
  width: 100%;
  border-top: 1px dashed #dd9037;
  pointer-events: none;
  z-index: 1;
}
.line-bar {
  height: 100%;
  flex: 1;
  position: relative;
  align-items: flex-end;
  justify-content: center;
  gap: 3px;
  padding: 0;
}
.line-bar:hover,
.line-bar[aria-pressed='true'] {
  background: #08947b0a;
}
.line-bar.dim:not(:hover) {
  opacity: 0.42;
}
.line-bar b {
  width: 24%;
  max-width: 32px;
  border-radius: 4px 4px 0 0;
}
.line-bar .goal {
  background: #cdddfe;
}
.line-bar .produced {
  background: linear-gradient(180deg, #14b599, #07977f);
}
.line-bar span {
  position: absolute;
  bottom: -24px;
  font-size: 12px;
  color: #63748a;
}
.status-view {
  display: flex;
  align-items: center;
  justify-content: space-evenly;
  gap: 18px;
  height: calc(100% - 34px);
}
.donut {
  border-radius: 50%;
  width: 44%;
  max-width: 170px;
  aspect-ratio: 1;
  flex-shrink: 0;
  justify-content: center;
}
.donut > div {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  width: 75%;
  height: 75%;
  background: white;
  border-radius: 50%;
}
.donut strong {
  font-size: clamp(18px, 2.3cqw, 32px);
  letter-spacing: -0.5px;
}
.states {
  flex: 1;
  max-width: 210px;
  display: grid;
  gap: 9px;
}
.states button {
  display: flex;
  align-items: center;
  gap: 7px;
  padding: 8px 6px;
  font-size: 13px;
  border-radius: 6px;
  white-space: nowrap;
}
.states b {
  margin-left: auto;
}
.states small {
  min-width: 30px;
  text-align: right;
}
.states button:hover,
.states button[aria-pressed='true'] {
  background: #eef6f7;
  color: #08786e;
}
.homeboard .alerts {
  align-self: start;
  margin: 0;
}
.alerts .spread {
  margin-bottom: 8px;
}
.tablecard .cardhead {
  gap: 8px;
  flex-wrap: wrap;
}
.tablecard select {
  margin-left: auto;
}
.filter-tag {
  font-size: 12px;
  gap: 5px;
  color: #057264;
  background: #e6f6f2;
  padding: 5px 8px;
  border-radius: 6px;
}
.wo {
  display: block;
  font-size: 11px;
  margin-top: 2px;
}
.paging,
.page-note {
  padding: 14px 18px;
}
.all-alerts {
  margin: 12px auto 0;
}
.homeboard .tablecard :is(td, th) {
  padding-inline: 13px;
}
@container (max-width:1110px) {
  .mini {
    max-width: 22%;
    bottom: 19px;
    right: 12px;
  }
  .dots {
    max-width: 48px;
    gap: 3px;
  }
  .metric {
    font-size: 26px;
  }
  .kpi {
    padding: 13px;
  }
  .dash-grid {
    grid-template-columns: minmax(0, 1.5fr) minmax(310px, 1fr);
  }
  .status-chart,
  .line-chart {
    padding: 15px;
  }
  .status-view {
    gap: 9px;
  }
  .dash-actions {
    justify-content: flex-start;
  }
}
@container (max-width:920px) {
  .kpis {
    grid-template-columns: 1fr 1fr;
  }
  .dash-grid {
    grid-template-columns: minmax(0, 1fr);
  }
  .status-view {
    height: 175px;
    flex-direction: row;
    gap: 14px;
  }
  .status-chart {
    min-height: 0;
  }
  .donut {
    max-width: 146px;
  }
  .donut strong {
    font-size: 24px;
  }
  .dash-actions {
    width: 100%;
    gap: 6px;
  }
  .dash-actions .switch {
    margin-left: auto;
  }
  .homeboard .progress i {
    width: 54px;
  }
}
@container (max-width:490px) {
  .kpi .mini {
    display: none;
  }
  .kpi .metric {
    font-size: 23px;
  }
  .kpi .metric.long {
    font-size: 18px;
  }
  .kpi {
    padding: 12px;
  }
  .kpi .spread i {
    width: 23px;
    height: 23px;
    border-radius: 7px;
  }
  .kpi .spread span {
    font-size: 12px;
  }
  .dash-actions button {
    padding: 7px;
    font-size: 12px;
  }
  .dash-actions svg {
    display: none;
  }
  .line-chart .switch button {
    min-height: 34px;
  }
  .line-chart .switch svg {
    display: none;
  }
  .line-chart h2 {
    font-size: 14px;
  }
  .chart-caption {
    font-size: 11px;
  }
  .homeboard .status-view {
    height: 153px;
  }
  .homeboard .donut {
    max-width: 124px;
  }
  .status-chart .states button {
    padding-inline: 3px;
    font-size: 12px;
    gap: 5px;
  }
  .tablecard table {
    white-space: normal;
  }
  .homeboard .tablecard :is(td, th) {
    font-size: 12px;
    padding-inline: 5px;
  }
  .tablecard table tr > *:nth-child(4) {
    display: none;
  }
  .tablecard table tr > *:first-child {
    white-space: nowrap;
    padding-left: 10px;
  }
  .wo {
    overflow-wrap: anywhere;
    max-width: 105px;
    font-size: 10px;
  }
  .tablecard .pill {
    white-space: nowrap;
    font-size: 11px;
  }
  .tablecard .cardhead {
    padding: 12px;
  }
}
</style>
<style scoped>
@container (max-width: 920px) {
  .heading {
    position: relative;
    padding-top: 3px;
  }
  .dash-actions .switch {
    position: absolute;
    top: 0;
    right: 0;
  }
}
@container (max-width: 570px) {
  .dash-actions {
    display: grid;
    grid-template-columns: repeat(3, minmax(0, 1fr));
    gap: 7px;
  }
  .dash-actions button {
    font-size: 13px;
  }
  .heading p {
    margin-top: 12px;
  }
}
</style>
