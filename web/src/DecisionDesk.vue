<script setup lang="ts">
import { computed, ref, watch, onBeforeUnmount } from 'vue';
import {
  BrainCircuit,
  ArrowUpRight,
  Search,
  Download,
  RefreshCw,
  ChartNoAxesCombined,
  TriangleAlert,
} from 'lucide-vue-next';
import { request, type Row } from './api';

const props = defineProps<{ offline: boolean }>();
const emit = defineEmits<{ go: [key: string] }>();
const q = ref(''),
  days = ref(7),
  line = ref(0),
  model = ref<Row>(),
  lines = ref<Row[]>([]),
  allowed = ref<string[]>([]);
const busy = ref(false),
  error = ref(''),
  active = ref(''),
  metric = ref('boxes'),
  point = ref(-1);
const pages: Row = {
  production: 'overview',
  quality: 'overview',
  stock: 'planning',
  equipment: 'equipment',
  cost: 'costing',
};
const prompts: Row = {
  report: '经营报告',
  production: '产量有异常吗',
  quality: '质量趋势如何',
  stock: '哪些物料可能短缺',
  equipment: '设备故障风险',
  cost: '哪些批次成本超标',
};
const metrics: Row = {
  boxes: '确认产量',
  pending: '待核报工',
  rate: '检验未通过率',
  downtime: '停机时间',
  shipped: '发运量',
};
const units: Row = {
  boxes: '箱',
  pending: '箱',
  rate: '%',
  downtime: '分钟',
  shipped: '箱',
};
const sections = computed<Row[]>(() => model.value?.sections || []);
const selected = computed(() =>
  sections.value.find((s) => s.key === active.value),
);
const series = computed<Row[]>(() => model.value?.series || []);
const scale = computed(() =>
  Math.max(1, ...series.value.map((r) => r[metric.value] || 0)),
);
const focus = computed(() => series.value[point.value] || series.value.at(-1));
const period = computed(() =>
  model.value
    ? ['equipment', 'stock'].includes(model.value.intent.topic)
      ? '当前状态 · 未来 7 日估计'
      : model.value.lo +
        ' 至 ' +
        model.value.hi +
        (model.value.intent.today ? '（进行中）' : '')
    : '',
);
const scope = computed(
  () =>
    lines.value.find((l) => l.id === model.value?.intent.line)?.name || '全厂',
);
const title = computed(() =>
  model.value?.intent.topic === 'report'
    ? '经营报告'
    : sections.value[0]?.title,
);
const stamp = computed(() =>
  new Date(model.value?.at).toLocaleString('zh-CN', { hour12: false }),
);
const hint = computed(() =>
  sections.value
    .filter((r) => r.alerts > 0)
    .map((s) => s.title + ' ' + s.alerts + ' 项')
    .join('、'),
);
let seq = 0;
function choose(s: Row) {
  active.value = s.key;
  metric.value = s.key === 'quality' ? 'rate' : 'boxes';
  point.value = -1;
}
async function query(text = q.value) {
  if (props.offline) return;
  const id = ++seq;
  busy.value = true;
  error.value = '';
  q.value = text;
  model.value = undefined;
  try {
    const result = await request('decisions', {
      question: text,
      days: days.value,
      line: line.value,
    });
    if (id !== seq) return;
    lines.value = result.lines;
    allowed.value = result.allowed;
    model.value = result;
    days.value = result.intent.days;
    line.value = result.intent.line;
    choose(result.sections[0] || {});
  } catch (e) {
    if (id === seq) error.value = (e as Error).message;
  } finally {
    if (id === seq) busy.value = false;
  }
}
function prompt(key: string) {
  if (key === 'stock') line.value = 0;
  query(prompts[key]);
}
watch(
  () => props.offline,
  (off) => {
    ++seq;
    busy.value = false;
    model.value = undefined;
    lines.value = [];
    allowed.value = [];
    if (!off) query('');
  },
  { immediate: true },
);
onBeforeUnmount(() => {
  ++seq;
});
function note(row: Row) {
  const f = row.forecast;
  if (!f) return '';
  return (
    f.note +
    ' · 样本 ' +
    f.samples +
    ' 周' +
    (f.alpha == null
      ? ''
      : ' · 平滑系数 ' + f.alpha + ' · 留出周绝对误差 ' + f.lastError)
  );
}
function download() {
  if (!model.value || props.offline) return;
  const r = model.value;
  const body = [
    r.factory + ' · ' + title.value,
    scope.value + ' · ' + period.value,
    '生成时间 ' + stamp.value,
    '需复核 ' + r.alerts + ' 项。' + hint.value,
    '仅供复核，不自动执行业务。',
    '',
  ];
  for (const s of sections.value) {
    body.push(
      s.title + '  ' + s.value,
      s.summary,
      s.source,
      '展示 ' + s.rows.length + ' / ' + s.total + ' 项',
    );
    for (const x of s.rows) {
      body.push(x.name + '  ' + x.value, x.basis, x.suggestion);
      if (x.forecast) body.push(note(x), '最近 8 周  ' + x.weeks.join(' / '));
    }
    body.push('');
  }
  if (series.value.length)
    body.push(
      '生产日  确认箱数  待核箱数  发运箱数  停机分钟  未通过次数/检验次数',
      ...series.value.map((x) =>
        [
          x.day,
          x.boxes,
          x.pending,
          x.shipped,
          x.downtime,
          x.failures + '/' + x.checks,
        ].join('  '),
      ),
    );
  const href = URL.createObjectURL(
    new Blob(['\uFEFF' + body.join('\r\n')], {
      type: 'text/plain;charset=utf-8',
    }),
  );
  const a = document.createElement('a');
  a.href = href;
  a.download =
    r.site +
    '-' +
    title.value +
    '-' +
    (['equipment', 'stock'].includes(r.intent.topic) ? r.calendar : r.hi) +
    '.txt';
  a.click();
  setTimeout(() => URL.revokeObjectURL(href), 1000);
}
</script>

<template>
  <section class="decision">
    <div class="dx-heading">
      <div>
        <h2>智能分析与辅助决策</h2>
        <small>本厂数据 · 本地计算 · 仅供复核</small>
      </div>
      <div class="buttons">
        <button class="outline" :disabled="offline || busy" @click="query()">
          <RefreshCw :size="15" />刷新
        </button>
        <button
          class="primary"
          :disabled="!sections.length || offline"
          @click="download"
        >
          <Download :size="16" />导出报告
        </button>
      </div>
    </div>
    <p v-if="offline" class="warning">网络已断开，恢复连接后重新生成报告。</p>
    <template v-else>
      <form @submit.prevent="query()">
        <label class="ask"
          ><BrainCircuit :size="21" /><input
            v-model="q"
            maxlength="120"
            aria-label="分析问题"
            placeholder="例如，近 7 天 1 号线产量如何？"
            :disabled="busy"
        /></label>
        <select
          aria-label="分析范围"
          v-model.number="line"
          :disabled="busy"
          @change="query('')"
        >
          <option :value="0">全厂</option>
          <option v-for="l in lines" :key="l.id" :value="l.id">
            {{ l.name }}
          </option>
        </select>
        <select
          aria-label="分析周期"
          v-model.number="days"
          :disabled="busy"
          @change="query('')"
        >
          <option
            v-for="n in Array.from(new Set([1, 7, 14, 30, days]))"
            :key="n"
            :value="n"
          >
            {{ n === 1 ? '上一生产日' : '近 ' + n + ' 个完整日' }}
          </option>
        </select>
        <button class="primary" :disabled="busy">
          <Search :size="16" />分析
        </button>
        <div class="samples">
          <button
            v-for="k in ['report', ...allowed]"
            :key="k"
            type="button"
            :disabled="busy"
            @click="prompt(k)"
          >
            {{ prompts[k] }}
          </button>
        </div>
      </form>
      <p class="warning" role="alert" v-if="error">{{ error }}</p>
      <p v-else-if="busy" role="status">正在核对本厂记录…</p>
      <template v-else-if="model">
        <div class="reportTitle">
          <b>{{ title }} · {{ scope }}</b
          ><small>{{ model.factory }}　{{ period }}　生成于 {{ stamp }}</small>
        </div>
        <p v-if="!sections.length" class="warning">
          缺少来源模块授权或所选产线无可分析主题，请核对角色菜单和全厂范围。
        </p>
        <template v-else>
          <div class="summary" v-if="model.alerts">
            <TriangleAlert :size="17" /><strong
              >{{ model.alerts }} 项需复核</strong
            ><span>{{ hint }}</span>
          </div>
          <div class="cards">
            <button
              v-for="s in sections"
              :key="s.key"
              :aria-pressed="s.key === active"
              @click="choose(s)"
            >
              <span>{{ s.title }}</span
              ><strong>{{ s.value }}</strong
              ><small>{{
                s.alerts ? '需复核 ' + s.alerts + ' 项' : '查看分析依据'
              }}</small>
            </button>
          </div>
          <article
            v-if="series.length && ['quality', 'production'].includes(active)"
            class="dx-plot"
          >
            <div class="dx-heading">
              <h3><ChartNoAxesCombined :size="18" />每日趋势</h3>
              <select
                v-model="metric"
                aria-label="趋势指标"
                @change="point = -1"
              >
                <option v-for="(label, k) in metrics" :key="k" :value="k">
                  {{ label }}
                </option>
              </select>
            </div>
            <div class="dx-tip">
              {{ focus.day }}　{{ metrics[metric] }}　<b>{{
                focus[metric] == null
                  ? '无检验记录'
                  : focus[metric] + ' ' + units[metric]
              }}</b
              ><small v-if="metric === 'rate'"
                >　未通过 {{ focus.failures }} / {{ focus.checks }} 次</small
              >
            </div>
            <div class="dx-chart">
              <button
                v-for="(r, i) in series"
                :key="r.day"
                :aria-label="r.day + ' ' + (r[metric] ?? '无数据')"
                :class="{
                  'dx-current': focus.day === r.day,
                  'dx-empty': r[metric] == null,
                }"
                @mouseenter="point = i"
                @focus="point = i"
                @click="point = i"
              >
                <i
                  :style="{ height: ((r[metric] || 0) * 100) / scale + '%' }"
                ></i>
              </button>
            </div>
            <div class="ticks">
              <small>{{ series[0].day }}</small
              ><small v-if="series.length > 1">{{ series.at(-1)?.day }}</small>
            </div>
          </article>
          <article v-if="selected">
            <div class="dx-heading">
              <h3>{{ selected.title }}</h3>
              <button class="link" @click="emit('go', pages[active])">
                查看业务记录<ArrowUpRight :size="16" />
              </button>
            </div>
            <p>{{ selected.summary }}</p>
            <small>{{ selected.source }}</small>
            <p class="foot" v-if="['stock', 'equipment'].includes(active)">
              按当前状态评估未来 7
              日，独立于报表周期。每周样本从左至右由早到晚，预测误差与预测值同单位。
            </p>
            <div v-if="selected.total === 0" class="blank">
              当前范围没有可展示的记录
            </div>
            <div v-for="(x, i) in selected.rows" :key="i" class="finding">
              <div>
                <strong>{{ x.name }}</strong
                ><b :class="['level' + x.priority]">{{ x.value }}</b>
              </div>
              <div>
                <span>{{ x.basis }}</span>
                <p>{{ x.suggestion }}</p>
                <details v-if="x.forecast">
                  <summary>预测依据 · {{ x.forecast.note }}</summary>
                  <p>{{ note(x) }}</p>
                  <small>最近 8 周　{{ x.weeks.join(' / ') }}</small>
                </details>
              </div>
            </div>
            <small v-if="selected.total > selected.rows.length"
              >按优先级展示前 {{ selected.rows.length }} /
              {{ selected.total }} 项，请到业务模块核对其余记录。</small
            >
          </article>
        </template></template
      ></template
    >
  </section>
</template>

<style scoped>
.decision {
  display: grid;
  gap: 15px;
  min-width: 0;
  grid-template-columns: minmax(0, 1fr);
  overflow-wrap: anywhere;
}
.dx-heading,
.buttons,
.reportTitle,
.summary,
h3,
.ask,
.primary,
.outline,
.link,
.ticks {
  display: flex;
  align-items: center;
  gap: 9px;
  flex-wrap: wrap;
}
.dx-heading,
.ticks,
.reportTitle {
  justify-content: space-between;
}
h2,
h3,
p {
  margin: 0;
}
h2 {
  font-size: 21px;
}
h3 {
  font-size: 16px;
}
small,
.foot,
.finding span {
  color: #587088;
}
form,
article,
.cards button {
  border: 1px solid #dae5ec;
  background: white;
  border-radius: 13px;
  padding: 18px;
  min-width: 0;
}
form {
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto auto auto;
  gap: 10px;
}
.ask {
  flex-wrap: nowrap;
  padding: 0 12px;
  color: var(--green);
  background: #f4f9f8;
  border: 1px solid #cfdfdf;
  border-radius: 9px;
  min-width: 0;
}
.ask:focus-within {
  border-color: var(--green);
}
.ask input {
  flex: 1;
  min-width: 0;
  background: transparent;
  color: var(--ink);
  border: none;
  box-shadow: none;
  outline: 0;
  padding: 0;
  height: 42px;
}
select,
.outline,
.primary {
  border-radius: 8px;
  padding: 9px 13px;
  border: 1px solid #cfdee7;
  background: white;
  min-width: 0;
  min-height: 40px;
}
.primary {
  background: #007d6c;
  border-color: #007d6c;
  color: white;
  justify-content: center;
  font-weight: 600;
}
button:disabled {
  opacity: 0.55;
}
.samples {
  grid-column: 1/-1;
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}
.samples button {
  color: #31615f;
  font-size: 13px;
  background: #edf6f4;
  border-radius: 14px;
  padding: 5px 11px;
}
.samples button:hover,
.outline:hover {
  background: #deefeb;
}
.reportTitle {
  margin-top: 4px;
}
.summary,
.warning {
  padding: 10px 14px;
  background: #fff5e7;
  color: #995312;
  border-radius: 9px;
}
.summary span {
  font-size: 13px;
}
.cards {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(165px, 100%), 1fr));
  gap: 10px;
}
.cards button {
  display: grid;
  gap: 4px;
  text-align: left;
  padding: 14px 16px;
  color: #47627a;
}
.cards strong {
  color: #16324a;
  font-size: 20px;
}
.cards [aria-pressed='true'] {
  background: #eefaf7;
  border-color: var(--green);
  box-shadow: inset 0 0 0 1px var(--green);
}
.cards [aria-pressed='true'] strong,
.link,
.dx-tip b,
details summary {
  color: #007965;
}
.dx-tip {
  margin: 6px 0 12px;
}
.dx-chart {
  display: flex;
  background: repeating-linear-gradient(
    to top,
    #eaf1f4 0 1px,
    transparent 1px 33%
  );
  border-bottom: 1px solid #d8e4eb;
  height: 125px;
  align-items: end;
}
.dx-chart button {
  display: flex;
  flex: 1;
  justify-content: center;
  align-items: end;
  height: 100%;
  min-width: 0;
}
.dx-chart i {
  width: 63%;
  max-width: 48px;
  border-radius: 4px 4px 0 0;
  background: #8dcfc3;
  min-height: 3px;
}
.dx-current i {
  background: #007c6a;
}
.dx-empty i {
  background: #ccd7df;
}
.ticks {
  margin-top: 6px;
}
article > p {
  margin: 8px 0;
}
.finding {
  display: grid;
  grid-template-columns: minmax(148px, 23%) 1fr;
  gap: 14px;
  border-top: 1px solid var(--line);
  padding: 15px 0 6px;
  margin-top: 12px;
}
.finding b {
  display: block;
  color: #007a69;
  margin-top: 5px;
}
.finding .level2 {
  color: #ae4316;
}
.finding .level1 {
  color: #91601a;
}
.finding p,
.foot {
  font-size: 13px;
  margin-top: 5px;
}
.blank {
  padding: 22px 0;
  color: #587088;
}
details {
  margin-top: 6px;
  font-size: 13px;
}
summary {
  cursor: pointer;
}
@media (max-width: 840px) {
  form {
    grid-template-columns: minmax(0, 1fr) minmax(0, 1fr) auto;
  }
  .ask {
    grid-column: 1/-1;
  }
  form,
  article {
    padding: 13px;
  }
  select,
  .primary,
  .outline {
    font-size: 13px;
    padding: 7px;
  }
  .finding {
    grid-template-columns: 1fr;
    gap: 6px;
  }
  .finding > div:first-child {
    display: flex;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 5px;
  }
  .cards {
    grid-template-columns: repeat(auto-fit, minmax(min(139px, 100%), 1fr));
  }
  .cards button {
    padding: 11px;
  }
  .cards strong {
    font-size: 17px;
  }
  .decision {
    gap: 12px;
  }
}
</style>
