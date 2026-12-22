<script setup lang="ts">
import { ref, computed, onMounted, onBeforeUnmount, watch } from 'vue';
import {
  ChartColumn,
  ChartLine,
  Table2,
  FileSpreadsheet,
  FileText,
  ArrowRightLeft,
  GripVertical,
  Save,
  RefreshCw,
} from 'lucide-vue-next';
import { authorizedExport,request, date, fmt, type Row } from './api';
import { download } from './excel';
import { reportPdf } from './reportPdf';
import PivotChart from './PivotChart.vue';

const props = defineProps<{
  desk: Row;
  lines: Row[];
  titles: Record<string, string>;
  statuses: Record<string, string[]>;
  delivery: string;
}>();
const axes: Record<string, string> = {
  place: '产线 / 仓区',
  status: '状态',
  name: '产品 / 物料',
  day: '日期',
  month: '月份',
  unit: '单位',
};
const metrics: Record<string, string> = {
  sum: '数量合计',
  count: '记录数',
  avg: '平均数量',
  max: '最大数量',
  min: '最小数量',
};
const charts = [
  ['bar', '柱状图', ChartColumn],
  ['line', '折线图', ChartLine],
  ['table', '交叉表', Table2],
] as const;
const periods: Record<string, string> = {
  day: '日报 · 每天',
  week: '周报 · 周一',
  month: '月报 · 每月 1 日',
};
const dates: Record<string, string> = {
  orders: '计划日',
  qc: '开批日',
  stock: '有效期',
  purchase: '交期',
};
function initial(kind = props.desk.kinds[0]): Row {
  return {
    name: props.titles[kind] + '分析',
    rows: 'place',
    columns: 'status',
    metric: 'sum',
    chart: 'bar',
    frequency: '',
    hour: 8,
    query: {
      kind,
      q: '',
      line: null,
      zone: '',
      status: '',
      sort: 'day',
      desc: true,
      page: 0,
      from: null,
      to: null,
      min: null,
      max: null,
    },
  };
}
const form = ref(initial()),
  q = computed(() => form.value.query);
const design = computed(() => ({
  ...form.value,
  name: form.value.name.trim(),
  query: {
    ...q.value,
    from: q.value.from || null,
    to: q.value.to || null,
    min: q.value.min === '' ? null : q.value.min,
    max: q.value.max === '' ? null : q.value.max,
    page: 0,
  },
}));
const library = ref<Row>({ designs: [], deliveries: [] }),
  selected = ref(''),
  snapshot = ref(false),
  pending = ref(false),
  error = ref(''),
  notice = ref('');
const saved = computed(() =>
  library.value.designs.find((r: Row) => r.id === selected.value),
);
const result = ref<Row>(),
  cells = computed<Row[]>(() => result.value?.cells || []);
const units = computed(() =>
  Array.from(new Set<string>(cells.value.map((c) => c.measure))),
);
const unit = ref('');
const active = computed(() =>
  cells.value.filter((c) => c.measure === unit.value),
);
const rows = computed(() =>
  Array.from(new Set<string>(active.value.map((c) => c.label))),
);
const cols = computed(() =>
  Array.from(new Set<string>(active.value.map((c) => c.series))),
);
const sparse = computed(() => rows.value.length * cols.value.length > 6000);
const matrix = computed(() => {
  const values = new Map(
    active.value.map((c) => [JSON.stringify([c.label, c.series]), c.value]),
  );
  return rows.value.map((r) =>
    cols.value.map((c) => values.get(JSON.stringify([r, c])) ?? null),
  );
});
const volume = computed(() => active.value.reduce((n, c) => n + c.n, 0));
const axisLabel = computed(
  () =>
    axes[form.value.rows] +
    (form.value.columns ? ' × ' + axes[form.value.columns] : ''),
);
const caption = computed(() =>
  [
    props.titles[q.value.kind],
    dates[q.value.kind] +
      ' · ' +
      (q.value.from || '不限') +
      ' 至 ' +
      (q.value.to || '不限'),
    q.value.status,
    q.value.zone,
    props.lines.find((l) => l.id === q.value.line)?.name,
    q.value.q,
    q.value.min != null || q.value.max != null
      ? (q.value.min ?? 0) + ' ~ ' + (q.value.max ?? '不限')
      : '',
  ]
    .filter(Boolean)
    .join('  /  '),
);
let timer: number | undefined,
  seq = 0;
const loading = ref(false);
function clear() {
  window.clearTimeout(timer);
  seq++;
  result.value = undefined;
  error.value = '';
  loading.value = false;
  notice.value = '';
}
function setResult(data: Row) {
  result.value = data;
  unit.value = units.value[0] || '';
}
async function preview() {
  clear();
  const id = seq;
  loading.value = true;
  try {
    const data = await request('analytics/preview', design.value);
    if (id === seq) setResult(data);
  } catch (e: any) {
    if (id === seq) error.value = e.message;
  } finally {
    if (id === seq) loading.value = false;
  }
}
watch(
  () =>
    JSON.stringify([
      design.value.query,
      form.value.rows,
      form.value.columns,
      form.value.metric,
    ]),
  () => {
    if (snapshot.value) return;
    clear();
    loading.value = true;
    timer = window.setTimeout(preview, 350);
  },
  { flush: 'sync' },
);
onBeforeUnmount(clear);
function choose(id: string) {
  selected.value = id;
  snapshot.value = false;
  form.value = saved.value
    ? JSON.parse(JSON.stringify(saved.value.design))
    : initial();
  void preview();
}
async function openSnapshot(id: string) {
  if (!id) return;
  clear();
  pending.value = true;
  try {
    const data = await request('analytics/open', { id });
    snapshot.value = true;
    deliveryId.value = id;
    selected.value = '';
    form.value = JSON.parse(JSON.stringify(data.design));
    setResult(data);
  } catch (e: any) {
    error.value = e.message;
  } finally {
    pending.value = false;
  }
}
async function reload() {
  library.value = await request('analytics');
}
onMounted(async () => {
  try {
    await reload();
    if (props.delivery) await openSnapshot(props.delivery);
    else choose(library.value.designs[0]?.id || '');
  } catch (e: any) {
    error.value = e.message;
  }
});
async function save(remove = false, copy = false) {
  if (remove && !confirm('删除这张报表及其全部订阅快照？')) return;
  pending.value = true;
  error.value = notice.value = '';
  try {
    const cur = copy ? null : saved.value;
    const data = await request('analytics', {
      id: cur?.id,
      revision: cur?.revision || 0,
      design: design.value,
      delete: remove,
    });
    await reload();
    if (remove) choose('');
    else selected.value = data.id;
    notice.value = remove
      ? '报表已删除'
      : data.due
        ? '已保存，下次投递 ' + date(data.due)
        : '报表已保存';
  } catch (e: any) {
    error.value = e.message;
  } finally {
    pending.value = false;
  }
}
function source(kind: string) {
  const def = initial(kind);
  if (form.value.name === initial(q.value.kind).name)
    form.value.name = def.name;
  form.value.query = def.query;
}
function applyView(name: string) {
  const v = props.desk.views.find((v: Row) => v.name === name);
  if (v) form.value.query = { ...v.query, kind: v.query.kind || q.value.kind };
}
function assign(axis: string, key: string) {
  if (!Object.hasOwn(axes, key) && !(axis === 'columns' && key === '')) return;
  const other = axis === 'rows' ? 'columns' : 'rows';
  if (key === form.value[other])
    form.value[other] = form.value[axis] || (key === 'status' ? 'place' : 'status');
  form.value[axis] = key;
}
const deliveryId = ref('');
async function exportReport(pdf: boolean) {
  const generation = seq;
  pending.value = true;
  error.value = '';
  try {
    const fresh = snapshot.value
      ? await authorizedExport('analytics/open?export=true', { id: deliveryId.value })
      : await authorizedExport('analytics/preview?export=true', design.value);
    if (generation !== seq) return;
    if(fresh.approval){notice.value=fresh.approval;return}
    if (JSON.stringify(fresh.cells) !== JSON.stringify(cells.value)) {
      setResult(fresh);
      notice.value = '数据发生变化，已刷新预览，请核对后重新导出';
      return;
    }
    writeFile(pdf,fresh.watermark);
  } catch (e: any) {
    error.value = e.message;
  } finally {
    pending.value = false;
  }
}
function writeFile(pdf: boolean,watermark:string) {
  const f = form.value;
  const header = [
    axes[f.rows],
    axes[f.columns] || '分组',
    '单位',
    '记录数',
    metrics[f.metric],
  ];
  const detail = cells.value.map((c) => [
    c.label,
    c.series || '全部',
    c.measure,
    c.n,
    c.value,
  ]);
  const title = f.name.trim() || '报表';
  const info = caption.value + '  ·  ' + date(result.value!.generated);
  if (pdf) {
    reportPdf(title, info, [header, ...detail],watermark);
    return;
  }
  const table: unknown[][] = [
    [title],
    [watermark],
    [info],
    [axisLabel.value, metrics[f.metric]],
  ];
  for (const u of units.value) {
    const data = cells.value.filter((c) => c.measure === u);
    const keys = [...new Set(data.map((c) => c.series))];
    if (keys.length > 24) {
      table.push(header, ...detail.filter((r) => r[2] === u));
      continue;
    }
    table.push([
      axes[f.rows] + '（' + u + '）',
      ...keys.map((k) => k || metrics[f.metric]),
    ]);
    for (const label of new Set(data.map((c) => c.label)))
      table.push([
        label,
        ...keys.map(
          (k) =>
            data.find((c) => c.label === label && c.series === k)?.value ?? '',
        ),
      ]);
  }
  download(title, table);
}
</script>
<template>
  <div class="report">
    <div class="rbar">
      <select
        aria-label="我的报表"
        :value="selected"
        @change="choose(($event.target as HTMLSelectElement).value)"
        :disabled="pending"
      >
        <option value="">{{ snapshot ? '订阅快照' : '新建报表' }}</option>
        <option v-for="r in library.designs" :value="r.id">
          {{ r.design.name
          }}{{ r.issue ? ' · 已暂停' : r.due ? ' · 已订阅' : '' }}
        </option>
      </select>
      <button class="plain" @click="choose('')" :disabled="pending">
        ＋ 新建
      </button>
      <select
        aria-label="订阅记录"
        :disabled="pending"
        @change="
          openSnapshot(($event.target as HTMLSelectElement).value);
          ($event.target as HTMLSelectElement).value = '';
        "
      >
        <option value="">订阅记录（{{ library.deliveries.length }}）</option>
        <option v-for="r in library.deliveries" :value="r.id">
          {{ date(r.sent) }} · {{ r.name }}
        </option>
      </select>
      <span class="grow"></span>
      <button
        v-if="saved"
        class="plain del"
        @click="save(true)"
        :disabled="pending"
      >
        删除
      </button>
      <button
        v-if="saved"
        class="plain"
        @click="save(false, true)"
        :disabled="pending || !form.name.trim()"
      >
        另存为
      </button>
      <button
        v-if="!snapshot"
        @click="save()"
        :disabled="pending || !form.name.trim()"
      >
        <Save :size="15" />保存报表
      </button>
      <button
        v-else
        @click="
          snapshot = false;
          preview();
        "
      >
        基于快照新建
      </button>
    </div>
    <div v-if="error || notice" :class="error ? 'fault' : 'ok'" role="status">
      {{ error || notice }}
    </div>
    <div class="rgrid" :class="{ snapshot }">
      <fieldset v-if="!snapshot" :disabled="pending">
        <label>报表名称<input v-model="form.name" maxlength="48" /></label>
        <label
          >业务数据源<select
            :value="q.kind"
            @change="source(($event.target as HTMLSelectElement).value)"
          >
            <option v-for="k in desk.kinds" :value="k">{{ titles[k] }}</option>
          </select></label
        >
        <div class="dimtitle">维度 <small>可拖至下方行、列</small></div>
        <div class="chips">
          <span
            v-for="(v, k) in axes"
            draggable="true"
            @dragstart="$event.dataTransfer?.setData('text/plain', String(k))"
            ><GripVertical :size="12" />{{ v }}</span
          >
        </div>
        <div class="pair axes">
          <label
            @dragover.prevent
            @drop.prevent="
              assign('rows', $event.dataTransfer?.getData('text/plain') || '')
            "
            >行维度<select
              :value="form.rows"
              @change="
                assign('rows', ($event.target as HTMLSelectElement).value)
              "
            >
              <option v-for="(v, k) in axes" :value="k">{{ v }}</option>
            </select></label
          >
          <button
            class="plain"
            aria-label="交换行列"
            :disabled="!form.columns"
            @click="assign('rows', form.columns)"
          >
            <ArrowRightLeft :size="15" />
          </button>
          <label
            @dragover.prevent
            @drop.prevent="
              assign(
                'columns',
                $event.dataTransfer?.getData('text/plain') || '',
              )
            "
            >列维度<select
              :value="form.columns"
              @change="
                assign('columns', ($event.target as HTMLSelectElement).value)
              "
            >
              <option value="">不分列</option>
              <option v-for="(v, k) in axes" :value="k">{{ v }}</option>
            </select></label
          >
        </div>
        <label
          >统计指标<select v-model="form.metric">
            <option v-for="(v, k) in metrics" :value="k">{{ v }}</option>
          </select></label
        >
        <details>
          <summary>数据筛选 · {{ dates[q.kind] }}</summary>
          <label v-if="desk.views.length"
            >使用查询方案<select
              @change="
                applyView(($event.target as HTMLSelectElement).value);
                ($event.target as HTMLSelectElement).value = '';
              "
            >
              <option value="">选择已保存的筛选条件</option>
              <option v-for="v in desk.views">{{ v.name }}</option>
            </select></label
          >
          <label
            >关键词<input
              v-model.trim="q.q"
              maxlength="96"
              placeholder="名称、编号或关联信息"
          /></label>
          <div class="pair">
            <label
              >状态<select v-model="q.status">
                <option value="">全部</option>
                <option v-for="v in statuses[q.kind]">{{ v }}</option>
              </select></label
            >
            <label v-if="['orders', 'qc'].includes(q.kind)"
              >产线<select v-model="q.line">
                <option :value="null">全部</option>
                <option v-for="l in lines" :value="l.id">{{ l.name }}</option>
              </select></label
            >
            <label v-else
              >仓区<select v-model="q.zone">
                <option value="">全部</option>
                <option v-for="z in desk.zones">{{ z }}</option>
              </select></label
            >
          </div>
          <label>起始日期<input type="date" v-model="q.from" /></label
          ><label>结束日期<input type="date" v-model="q.to" /></label>
          <div class="pair">
            <label
              >最小数量<input
                v-model.number="q.min"
                type="number"
                min="0" /></label
            ><label
              >最大数量<input v-model.number="q.max" type="number" min="0"
            /></label>
          </div>
          <button class="plain" @click="source(q.kind)">重置筛选</button>
        </details>
        <div class="pair schedule">
          <label
            >站内订阅<select v-model="form.frequency">
              <option value="">不订阅</option>
              <option v-for="(v, k) in periods" :value="k">{{ v }}</option>
            </select></label
          >
          <label
            >投递时间<select
              v-model.number="form.hour"
              :disabled="!form.frequency"
            >
              <option v-for="i in 24" :value="i - 1">
                {{ String(i - 1).padStart(2, '0') }}:00
              </option>
            </select></label
          >
        </div>
        <small v-if="form.frequency"
          >按北京时间发送至本人消息中心。日期自动替换为上一个完整周期，其他筛选条件保留。</small
        >
        <small v-if="saved?.due">下次投递 {{ date(saved.due) }}</small>
        <small v-if="saved?.issue" class="del"
          >订阅已暂停 · {{ saved.issue }}，请调整并重新保存。</small
        >
      </fieldset>
      <section class="preview">
        <div class="rbar">
          <button
            v-for="[k, label, icon] in charts"
            class="plain"
            :aria-pressed="form.chart === k"
            @click="form.chart = k"
          >
            <component :is="icon" :size="15" />{{ label }}
          </button>
          <span class="grow"></span>
          <button
            class="plain"
            aria-label="刷新报表"
            v-if="!snapshot"
            @click="preview()"
            :disabled="loading"
          >
            <RefreshCw :size="15" />
          </button>
          <button
            class="plain"
            v-if="library.canExport"
            :disabled="pending || !cells.length"
            @click="exportReport(false)"
          >
            <FileSpreadsheet :size="15" />Excel</button
          ><button
            class="plain"
            v-if="library.canExport"
            :disabled="pending || !cells.length"
            @click="exportReport(true)"
          >
            <FileText :size="15" />PDF
          </button>
        </div>
        <div class="paper">
          <div class="stamp">
            {{ snapshot ? '订阅快照' : '实时预览' }} ·
            {{ result ? date(result.generated) : '—' }}
          </div>
          <h2>{{ form.name || '未命名报表' }}</h2>
          <small>{{ caption }}</small>
          <p v-if="!cells.length" class="empty">
            {{
              loading
                ? '正在统计…'
                : error
                  ? '预览不可用'
                  : '当前条件没有匹配记录'
            }}
          </p>
          <template v-else>
            <div class="units" v-if="units.length > 1">
              按单位分开统计<button
                class="plain"
                v-for="u in units"
                :aria-pressed="unit === u"
                @click="unit = u"
              >
                {{ u }}
              </button>
            </div>
            <div class="facts">
              <div>
                <small>匹配记录</small><b>{{ fmt(volume) }} <em>笔</em></b>
              </div>
              <div>
                <small>行 × 列</small
                ><b>{{ rows.length }} × {{ cols.length }}</b>
              </div>
              <div>
                <small>统计口径</small
                ><b
                  >{{ metrics[form.metric] }} <em>{{ unit }}</em></b
                >
              </div>
            </div>
            <PivotChart
              v-if="!sparse && form.chart !== 'table'"
              :chart="form.chart"
              :rows="rows"
              :cols="cols"
              :matrix="matrix"
              :unit="unit"
            />
            <div class="sub">
              {{ axisLabel }} · {{ metrics[form.metric] }}（{{ unit }}）
            </div>
            <div class="scroll">
              <table v-if="sparse">
                <thead>
                  <tr>
                    <th>{{ axes[form.rows] }}</th>
                    <th>{{ axes[form.columns] }}</th>
                    <th>{{ metrics[form.metric] }}</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="cell in active">
                    <td>{{ cell.label }}</td>
                    <td>{{ cell.series }}</td>
                    <td>{{ fmt(cell.value) }}</td>
                  </tr>
                </tbody>
              </table>
              <table v-else>
                <thead>
                  <tr>
                    <th>{{ axes[form.rows] }}</th>
                    <th v-for="c in cols">{{ c || metrics[form.metric] }}</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="(r, i) in rows">
                    <td>{{ r }}</td>
                    <td v-for="v in matrix[i]">
                      {{ v == null ? '—' : fmt(v) }}
                    </td>
                  </tr>
                </tbody>
              </table>
            </div>
            <small>— 表示没有匹配记录。导出包含全部单位和分组。</small>
          </template>
        </div>
      </section>
    </div>
  </div>
</template>
<style scoped>
.report {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-height: 0;
  --muted: #62788e;
  color: #183c57;
}
.rbar,
.chips,
.units,
.dimtitle {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}
.rbar {
  padding: 13px 18px;
  border-bottom: 1px solid #dfe8ee;
}
.rbar select {
  max-width: 215px;
}
.report button {
  font-size: 13px;
  padding: 8px 11px;
  border-radius: 8px;
}
.report .plain {
  color: #385878;
  border: 1px solid #d4e0eb;
  background: white;
}
.grow {
  flex: 1;
}
.rgrid {
  display: grid;
  grid-template-columns: 294px minmax(0, 1fr);
  min-height: 0;
  flex: 1;
}
.rgrid.snapshot {
  grid-template-columns: 100%;
}
fieldset {
  border: 0;
  border-right: 1px solid #dde7f1;
  min-width: 0;
  margin: 0;
  padding: 6px 18px 20px;
  overflow: auto;
}
.report label,
.dimtitle {
  display: flex;
  flex-direction: column;
  font-size: 13px;
  font-weight: 600;
  gap: 6px;
  margin: 11px 0;
  min-width: 0;
}
.dimtitle {
  flex-direction: row;
  justify-content: space-between;
}
.report select,
.report input:not([type='checkbox']) {
  font-size: 13px;
  padding: 0 8px;
  height: 35px;
  border: 1px solid #cbdae5;
  border-radius: 7px;
  color: #163953;
  background: white;
  min-width: 0;
  font-weight: 400;
}
.pair {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 8px;
  align-items: center;
}
.axes {
  grid-template-columns: 1fr auto 1fr;
  gap: 3px;
}
.axes button {
  padding: 5px;
  margin-top: 22px;
  border: 0;
}
.axes select {
  background: #eef8f7;
  border: 1px dashed #6dafab;
  color: #116a61;
}
.pair label {
  margin-bottom: 0;
}
.schedule {
  grid-template-columns: 1.6fr 1fr;
  margin-bottom: 8px;
}
small {
  font-weight: 400;
  color: var(--muted);
  font-size: 12px;
  line-height: 1.65;
  display: block;
}
.chips span {
  display: inline-flex;
  align-items: center;
  gap: 2px;
  padding: 4px 7px;
  font-size: 12px;
  color: #385878;
  background: #eef4fa;
  border-radius: 6px;
  cursor: grab;
}
details {
  padding: 12px 0;
  border-block: 1px solid #e4ecf3;
}
summary {
  cursor: pointer;
  font-weight: 600;
  color: #086f69;
  font-size: 13px;
}
details button {
  margin-top: 10px;
}
.preview {
  background: #f2f6fa;
  overflow: auto;
  min-width: 0;
  padding: 0 20px 20px;
}
.preview .rbar {
  border: none;
  padding: 14px 0;
}
.paper {
  padding: 20px 23px;
  background: white;
  border-radius: 12px;
  border: 1px solid #dfe8ee;
  box-shadow: 0 3px 10px #193c5105;
}
.stamp {
  float: right;
  font-size: 12px;
  color: #0e776b;
  background: #eaf8f4;
  padding: 5px 9px;
  border-radius: 6px;
}
h2 {
  margin: 0 0 3px;
  font-size: 21px;
  overflow-wrap: anywhere;
}
.units {
  margin-top: 10px;
  font-size: 12px;
}
.units button {
  padding: 4px 9px;
}
.facts {
  display: grid;
  grid-template-columns: 1fr 1fr 1.4fr;
  margin: 16px 0;
  gap: 8px;
}
.facts > div {
  border-radius: 9px;
  background: #f1f6fb;
  padding: 10px 15px;
}
.facts div:first-child {
  background: #ecf8f5;
  color: #007565;
}
.facts b {
  font-size: 19px;
  line-height: 1.45;
  display: block;
}
em {
  font-size: 12px;
  font-style: normal;
  font-weight: 400;
}
.scroll {
  overflow: auto;
  margin: 10px 0;
}
table {
  width: 100%;
  min-width: 0;
  border-collapse: collapse;
}
td,
th {
  padding: 9px 13px;
  border-bottom: 1px solid #e5ecf1;
  font-size: 13px;
  text-align: right;
  white-space: nowrap;
}
td:first-child,
th:first-child {
  text-align: left;
  position: sticky;
  left: 0;
  background: white;
}
th,
th:first-child {
  background: #f0f5fa;
  color: #526981;
}
.sub {
  font-size: 13px;
  font-weight: 600;
  margin-top: 15px;
}
.fault,
.ok {
  padding: 8px 18px;
  background: #effaf6;
  color: #00695c;
}
.fault,
.report .del {
  color: #ac3732;
}
.empty {
  padding: 80px 0;
  text-align: center;
  color: var(--muted);
}
@media (max-width: 800px) {
  .report {
    overflow: auto;
    display: block;
  }
  .rgrid {
    display: block;
  }
  .rbar {
    padding: 10px;
  }
  .grow {
    display: none;
  }
  .rbar select {
    max-width: 50%;
    flex: auto;
  }
  .report button {
    padding: 6px 8px;
  }
  .preview {
    padding: 0 10px 15px;
  }
  .paper {
    padding: 12px;
  }
  .stamp {
    float: none;
    width: fit-content;
    margin-bottom: 8px;
  }
  .facts > div {
    padding: 7px;
  }
  .facts b {
    font-size: 15px;
  }
}
.report button[aria-pressed='true'] {
  background: #dff5ef;
  border-color: #7fc6b7;
  color: #006957;
}
.report > .rbar button:not(.plain) {
  background: #007c6c;
  color: white;
}
@media (max-width: 480px) {
  .preview .rbar button {
    font-size: 12px;
    padding: 6px;
  }
  .preview .rbar {
    gap: 4px;
  }
  .preview .rbar button svg {
    display: none;
  }
}
</style>
