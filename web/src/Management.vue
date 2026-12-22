<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { Download, RefreshCw } from 'lucide-vue-next';
import { fmt, date, request, type Row } from './api';
import { download } from './excel';
const props = defineProps<{ today?: string; offline: boolean }>();
const emit = defineEmits(['back']);
const from = ref(''),
  to = ref(''),
  line = ref(0),
  shift = ref(''),
  output = ref(''),
  error = ref(''),
  busy = ref(false),
  report = ref<Row>(),
  page = ref(0);
let version = 0;
async function read() {
  if (!from.value || !to.value || props.offline) return;
  const v = ++version;
  busy.value = true;
  error.value = '';
  report.value = undefined;
  try {
    const data = await request(
      'management?from=' + from.value + '&to=' + to.value,
    );
    if (!Array.isArray(data.activity) || !Array.isArray(data.orders))
      throw Error('报表数据不完整');
    if (v === version) report.value = data;
  } catch (e: any) {
    if (v === version) error.value = e.message;
  } finally {
    if (v === version) busy.value = false;
  }
}
watch(
  () => props.today,
  (day) => {
    if (!day || to.value) return;
    to.value = day;
    from.value = new Date(Date.parse(day) - 6 * 86400000)
      .toISOString()
      .slice(0, 10);
  },
  { immediate: true },
);
watch(
  [from, to, () => props.offline],
  () => {
    version++;
    report.value = undefined;
    error.value = '';
    busy.value = false;
    read();
  },
  { immediate: true },
);
watch([report, shift, line, output], () => (page.value = 0));
const match = (r: Row) => !line.value || r.line === line.value;
const activity = computed<Row[]>(
  () =>
    report.value?.activity.filter(
      (r: Row) =>
        match(r) &&
        (!output.value || r.output_type === output.value) &&
        (!shift.value || r.shift === shift.value),
    ) || [],
);
const orders = computed<Row[]>(() => report.value?.orders.filter(match) || []);
const sum = (rows: Row[], k: string) => rows.reduce((n, r) => n + r[k], 0);
const total = computed(() =>
  [
    ['已确认 · 箱', 'confirmed'],
    ['待确认 · 箱', 'pending'],
    ['已发货 · 箱', 'shipped'],
    ['检查不合格 · 次', 'failed'],
  ].map(([title, k]) => ({ title, value: sum(activity.value, k) })),
);
const totals = computed<Row[]>(
  () => report.value?.planTotals?.filter(match) || [],
);
const partial = computed(() => sum(totals.value, 'n') > orders.value.length);
const plan = computed(() => sum(totals.value, 'plan')),
  done = computed(() => sum(totals.value, 'done'));
const rate = computed(() =>
  plan.value ? ((100 * done.value) / plan.value).toFixed(1) + '%' : '—',
);
const breakdown = computed(() => {
  const days = new Map<string, number>(),
    lines = new Map<number, number>();
  for (
    let d = Date.parse(from.value);
    d <= Date.parse(to.value) && days.size < 93;
    d += 86400000
  )
    days.set(new Date(d).toISOString().slice(0, 10), 0);
  for (const r of activity.value) {
    days.set(r.day, (days.get(r.day) || 0) + r.confirmed);
    lines.set(r.line, (lines.get(r.line) || 0) + r.confirmed);
  }
  return [
    {
      title: '每日确认产量',
      data: [...days].map(([k, n]) => ({ name: k.slice(5), n })),
      max: Math.max(1, ...days.values()),
    },
    {
      title: '各线确认产量',
      data: [...lines]
        .sort((a, b) => b[1] - a[1])
        .map(([k, n]) => ({ name: k + ' 号线', n })),
      max: Math.max(1, ...lines.values()),
    },
  ];
});
const headers = [
  '生产日',
  '产线',
  '班次',
  '产品编码',
  '品名',
  '产出类型',
  '确认箱数',
  '待确认',
  '发货箱数',
  '检查次数',
  '不合格次数',
  '报废 kg',
  '散料 kg',
];
const fields = [
  'day',
  'line',
  'shift',
  'product',
  'name',
  'output_type',
  'confirmed',
  'pending',
  'shipped',
  'inspected',
  'failed',
  'scrap',
  'loose',
];
function save() {
  if (!report.value) return;
  download('管理报表-' + from.value + '-' + to.value, [
    [
      '生产日',
      from.value,
      to.value,
      line.value ? line.value + ' 号线' : '全部产线',
      shift.value || '全部班次',
      output.value || '全部工序',
      '生成时刻',
      report.value.at,
    ],
    headers,
    ...activity.value.map((r) => fields.map((k) => r[k] ?? '—')),
    [],
    [
      '按计划日归属，累计到报表生成时，不分班次',
      '计划箱数',
      plan.value,
      '累计完成',
      done.value,
      '达成率',
      rate.value,
    ],
    ...(partial ? [['明细已截取，请使用任务中心导出全部工单']] : []),
    ['计划日', '产线', '工单号', '状态', '计划箱数', '累计完成'],
    ...orders.value.map((r) => [
      r.day,
      r.line,
      r.code,
      r.state,
      r.plan,
      r.done,
    ]),
  ]);
}
</script>
<template>
  <section class="management">
    <div class="spread">
      <h1>管理报表</h1>
      <button class="btn" @click="emit('back')">返回总览</button>
    </div>
    <div class="card padded filters">
      <label>起始生产日<input v-model="from" type="date" /></label>
      <label>截止生产日<input v-model="to" type="date" /></label>
      <label
        >产线<select v-model="line">
          <option :value="0">全部产线</option>
          <option v-for="i in 15" :value="i">{{ i }} 号线</option>
        </select></label
      >
      <label
        >班次<select v-model="shift">
          <option value="">全部班次</option>
          <option>白班</option>
          <option>夜班</option>
        </select></label
      >
      <label
        >产出类型<select v-model="output">
          <option value="">全部工序</option>
          <option>半成品</option>
          <option>成品</option>
        </select></label
      >
      <button class="btn" @click="read" :disabled="busy || offline">
        <RefreshCw :size="16" />刷新
      </button>
      <button class="primary" :disabled="!report || offline" @click="save">
        <Download :size="16" />导出报表
      </button>
    </div>
    <p class="warning" v-if="!report">
      {{
        offline
          ? '请联网查看报表'
          : error || (busy ? '正在汇总…' : '请选择起止生产日，最多 93 天')
      }}
    </p>
    <template v-else>
      <div class="metrics">
        <div class="card padded" v-for="t in total">
          <small>{{ t.title }}</small
          ><strong>{{ fmt(t.value) }}</strong>
        </div>
      </div>
      <div class="plots">
        <div class="card padded" v-for="plot in breakdown">
          <div class="spread">
            <h2>{{ plot.title }}</h2>
            <small>单位 · 箱</small>
          </div>
          <div class="bars">
            <div v-for="r in plot.data" class="output-row">
              <span>{{ r.name }}</span>
              <div><i :style="{ width: (r.n / plot.max) * 100 + '%' }" /></div>
              <b>{{ fmt(r.n) }}</b>
            </div>
            <p v-if="!plot.data.length">暂无生产记录</p>
          </div>
        </div>
      </div>
      <div class="card padded">
        <div class="spread">
          <h2>班次明细 · {{ activity.length }} 条</h2>
          <small>截至 {{ date(report.at) }}</small>
        </div>
        <p>
          全部工序含半成品与成品报工。查看最终产量请选择成品。工单计划统计不随产出类型筛选。按工厂班次归属生产日。检查包含复检，发货按实际发出量累计。重量缺报或无确认产量时显示「—」。
        </p>
        <div class="scroll">
          <table>
            <thead>
              <tr>
                <th v-for="h in headers">{{ h }}</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="r in activity.slice(page * 50, page * 50 + 50)">
                <td v-for="k in fields">{{ r[k] ?? '—' }}</td>
              </tr>
            </tbody>
          </table>
        </div>
        <p v-if="!activity.length">所选范围内没有报工、检查或发货记录</p>
        <div class="tools" v-if="activity.length > 50">
          <button class="btn" :disabled="!page" @click="page--">上一页</button
          >{{ page + 1 }} / {{ Math.ceil(activity.length / 50)
          }}<button
            class="btn"
            :disabled="(page + 1) * 50 >= activity.length"
            @click="page++"
          >
            下一页
          </button>
        </div>
      </div>
      <div class="card padded">
        <div class="spread">
          <h2>工单累计达成率 · {{ rate }}</h2>
          <b>{{ fmt(done) }} / {{ fmt(plan) }} 箱</b>
        </div>
        <p>按计划日和产线筛选，累计至报表生成时。切换班次不影响本项。</p>
        <p v-if="partial" class="warning">
          汇总覆盖全部工单，明细已截取。请在任务中心按相同日期、产线导出生产工单。
        </p>
        <div class="scroll orders">
          <table>
            <thead>
              <tr>
                <th>计划日</th>
                <th>产线</th>
                <th>工单号</th>
                <th>状态</th>
                <th>计划箱数</th>
                <th>累计完成</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="o in orders">
                <td
                  v-for="k in ['day', 'line', 'code', 'state', 'plan', 'done']"
                >
                  {{ o[k] }}
                </td>
              </tr>
            </tbody>
          </table>
        </div>
        <p v-if="!orders.length">所选范围内无计划工单</p>
      </div>
    </template>
  </section>
</template>
<style scoped>
.management,
.metrics,
.plots,
.filters {
  display: grid;
  gap: 14px;
  grid-template-columns: minmax(0, 1fr);
}
.metrics {
  grid-template-columns: repeat(4, minmax(0, 1fr));
}
.plots {
  grid-template-columns: repeat(2, minmax(0, 1fr));
}
h1 {
  font-size: 22px;
}
.filters {
  grid-template-columns: repeat(4, minmax(0, 1fr)) auto auto;
  align-items: end;
}
label {
  display: grid;
  gap: 6px;
  color: #566978;
  font-size: 13px;
}
input,
select,
.card {
  min-width: 0;
  width: 100%;
}
strong {
  font-size: clamp(20px, 2.2vw, 30px);
  display: block;
  margin-top: 7px;
  overflow-wrap: anywhere;
  font-variant-numeric: tabular-nums;
}
.metrics .card:first-child strong,
.output-row b {
  color: #087866;
}
.metrics .card:last-child strong {
  color: #aa4b28;
}
.bars,
.orders {
  max-height: 270px;
  overflow: auto;
}
.bars {
  margin-top: 14px;
}
.output-row {
  display: grid;
  grid-template-columns: 55px 1fr minmax(46px, auto);
  gap: 10px;
  align-items: center;
  min-height: 31px;
  font-size: 13px;
}
.output-row div,
.output-row i {
  height: 10px;
  border-radius: 5px;
  background: #edf2f6;
  display: block;
}
.output-row i {
  background: #118c7a;
}
.plots > .card + div i {
  background: #4377bd;
}
.output-row b {
  text-align: right;
}
.spread {
  gap: 10px;
  flex-wrap: wrap;
}
p {
  font-size: 13px;
  line-height: 1.6;
  color: #556575;
}
@media (max-width: 1120px) {
  .filters {
    grid-template-columns: repeat(3, minmax(0, 1fr));
  }
}
@media (max-width: 720px) {
  .filters,
  .metrics {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
  .plots {
    grid-template-columns: minmax(0, 1fr);
  }
  .card {
    padding: 12px;
  }
  .filters input {
    padding: 6px;
  }
  .metrics,
  .filters {
    gap: 8px;
  }
}
</style>
