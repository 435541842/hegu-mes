<script setup lang="ts">
import { onBeforeUnmount, toRaw, ref, computed, watch, nextTick } from 'vue';
import {
  RefreshCw,
  Plus,
  Download,
  ArrowLeft,
  CalendarDays,
  PackageCheck,
  ShoppingCart,
  TriangleAlert,
  X,
} from 'lucide-vue-next';
import { request, type Row, ApiError } from './api';
import { saveWorkbook } from './excel';

const props = defineProps<{
  role: string;
  buy?: boolean;
  focusNeeds?: boolean;
  allowed?: (k: string) => boolean;
  device: string;
  offline: boolean;
  lines: Row[];
}>();
const emit = defineEmits(['reload', 'back', 'toast', 'buy', 'started']);
if (props.focusNeeds) emit('started');
const write = computed(() => ['admin', 'leader'].includes(props.role));
const tabs = ['排产与齐套', '销售订单', '物料需求', '产线负荷', '配方标准'];
const tab = ref(props.focusNeeds ? 2 : 0),
  days = ref(7),
  search = ref(''),
  page = ref(0),
  focus = ref(''),
  status = ref('');
const data = ref<Row>(),
  error = ref(''),
  loading = ref(false),
  saving = ref(false),
  modal = ref<HTMLDialogElement>(),
  mode = ref(''),
  form = ref<Row>({}),
  fault = ref('');
let seq = 0;
async function read() {
  const n = ++seq;
  error.value = '';
  if (props.offline) {
    data.value = undefined;
    loading.value = false;
    return;
  }
  loading.value = true;
  try {
    const result = await request('planning?days=' + days.value);
    if (n === seq) data.value = result;
  } catch (e: any) {
    if (n === seq) {
      data.value = undefined;
      error.value = e.message;
    }
  } finally {
    if (n === seq) loading.value = false;
  }
}
watch(
  [days, () => props.offline],
  () => {
    data.value = undefined;
    read();
  },
  { immediate: true },
);
watch(tab, () => {
  search.value = '';
  status.value = '';
  focus.value = '';
});
watch([data, tab, search, status], () => {
  page.value = 0;
  focus.value = '';
});
const rows = (k: string): Row[] => data.value?.[k] || [];
const map = (k: string) =>
  computed(() => new Map(rows(k).map((x) => [x.code, x])));
const items = map('items'),
  recipes = map('recipes');
const sku = (code: string) => recipes.value.get(code)?.name || code;
const name = (code: string) => items.value.get(code)?.name || code;
const fmt = (n: number | null | undefined) =>
  n == null ? '—' : n.toLocaleString('zh-CN', { maximumFractionDigits: 6 });
const add = (day: string, n: number) =>
  new Date(Date.parse(day) + 86400000 * n).toISOString().slice(0, 10);
const dates = computed(() =>
  Array.from({ length: days.value }, (_, i) => add(data.value!.today, i)),
);
const loads = computed(() => {
  const entries = new Map<string, Row>();
  for (const c of rows('capacity'))
    entries.set(c.line + '/' + c.day, { boxes: c.boxes, load: 0 });
  for (const { job: j } of rows('jobs')) {
    if (!j.line) continue;
    const k =
      j.line + '/' + (j.day < data.value!.today ? data.value!.today : j.day);
    const row = entries.get(k) || { load: 0 };
    row.load += j.boxes;
    entries.set(k, row);
  }
  return entries;
});
const cell = (line: number, day: string) =>
  loads.value.get(line + '/' + day) || { load: 0 };
const over = (r: Row) => r.boxes != null && r.load > r.boxes;
const stats = computed(
  () =>
    [
      [
        '待排销售量',
        rows('jobs')
          .filter((r) => !r.job.line)
          .reduce((a, r) => a + r.job.boxes, 0),
        '箱',
        CalendarDays,
        1,
      ],
      [
        '齐套工单',
        rows('jobs')
          .filter((r) => r.job.line && r.status === '齐套')
          .reduce((a, r) => a + r.job.count, 0),
        '张',
        PackageCheck,
        0,
      ],
      [
        '建议采购',
        rows('suggestions').filter((r) => r.purchase > 0).length,
        '种',
        ShoppingCart,
        2,
      ],
      [
        '超载排期',
        [...loads.value.values()].filter(over).length,
        '项',
        TriangleAlert,
        3,
      ],
    ] as const,
);
const incomplete = computed(() => rows('needs').some((n) => n.issue));
const filtered = computed(() => {
  const values = [
    rows('jobs'),
    rows('sales'),
    rows('suggestions'),
    props.lines,
    rows('recipes'),
  ][tab.value];
  const q = search.value.trim().toLowerCase();
  return values.filter((r) => {
    if (status.value && r.status !== status.value) return false;
    if (!q) return true;
    const fields = r.job
      ? [
          r.job.code,
          r.job.sale,
          r.job.product,
          sku(r.job.product),
          r.job.line + ' 号线',
        ]
      : r.item
        ? [r.item.code, r.item.kind, r.item.name]
        : [
            r.code,
            r.name,
            r.customer,
            r.product,
            sku(r.product),
            r.work?.map((w: Row) => w.wo),
          ];
    return fields.join(' ').toLowerCase().includes(q);
  });
});
const shown = computed(() =>
  filtered.value.slice(page.value * 20, page.value * 20 + 20),
);
const list = computed(() =>
  rows('needs').filter((n) => n.source === focus.value),
);
const titles: Row = {
  sale: '新增销售订单',
  planOrder: '排产下单',
  movePlan: '调整排期',
  capacity: '维护日产能',
  standards: '维护配方标准',
  cancelSale: '取消销售订单',
};
const rates = ref<Row>({});
const current = computed(() => recipes.value.get(form.value.product));
const hasRates = computed(() =>
  current.value?.bom.every((m: string) => current.value!.rates[m] > 0),
);
let retry: { signature: string; id: string } | undefined;
const can = (k: string) =>
  props.allowed
    ? props.allowed(k)
    : k === 'standards'
      ? props.role === 'admin'
      : write.value;
function open(action: string, initial: Row = {}) {
  if (!can(action)) return;
  mode.value = action;
  fault.value = '';
  retry = undefined;
  const today = data.value!.today;
  form.value = { ...initial };
  if (action === 'sale') form.value.due = today;
  if (['movePlan', 'planOrder', 'capacity'].includes(action)) {
    form.value.day = initial.day && initial.day >= today ? initial.day : today;
    form.value.line = initial.line || props.lines[0].id;
  }
  if (action === 'standards') rates.value = { ...current.value!.rates };
  nextTick(() => modal.value?.showModal());
}
const projected = computed<Row>(() => {
  const f = form.value,
    c = cell(f.line, f.day);
  const same =
    f.previousLine === f.line &&
    f.day ===
      (f.previousDay < data.value?.today ? data.value?.today : f.previousDay);
  return { ...c, load: c.load + (same ? 0 : Number(f.qty || 0)) };
});
async function save() {
  if (saving.value || props.offline) return;
  saving.value = true;
  fault.value = '';
  const body = { ...form.value, device: props.device } as Row;
  if (mode.value === 'standards')
    body.rates = current
      .value!.bom.map((m: string) => rates.value[m])
      .join(',');
  if (mode.value === 'movePlan') delete body.qty;
  const signature = JSON.stringify(body);
  if (retry?.signature !== signature)
    retry = { signature, id: crypto.randomUUID() };
  try {
    const result = await request('actions/' + mode.value, {
      ...body,
      id: retry.id,
    });
    modal.value?.close();
    emit(
      'toast',
      titles[mode.value] + '成功 ' + (result.wo || result.sale || ''),
    );
    if (mode.value === 'sale') tab.value = 1;
    if (mode.value === 'planOrder') tab.value = 0;
    emit('reload');
    await read();
  } catch (e: any) {
    fault.value =
      e instanceof ApiError && e.status > 0
        ? e.message
        : '响应未确认，请保持原内容重试或刷新核对';
  } finally {
    saving.value = false;
  }
}
let exporter: Worker | undefined;
const exporting = ref(false);
function stopExport() {
  exporter?.terminate();
  exporter = undefined;
  exporting.value = false;
}
onBeforeUnmount(stopExport);
function exportPlan() {
  if (!data.value || exporting.value) return;
  const snapshot = toRaw(data.value);
  const fail = () => {
    stopExport();
    emit('toast', '导出失败，请缩短计划范围后重试');
  };
  try {
    exporting.value = true;
    exporter = new Worker(new URL('./planExport.ts', import.meta.url), {
      type: 'module',
    });
    exporter.onmessage = ({ data }) => {
      stopExport();
      saveWorkbook('物料需求-' + snapshot.today, data);
    };
    exporter.onerror = fail;
    exporter.postMessage({
      items: snapshot.items,
      at: snapshot.at,
      days: snapshot.days,
      needs: snapshot.needs,
      suggestions: snapshot.suggestions,
    });
  } catch {
    fail();
  }
}
</script>
<template>
  <section class="planning">
    <div class="spread">
      <div>
        <button class="link" @click="emit('back')">
          <ArrowLeft :size="14" /> 生产工单
        </button>
        <h1>生产计划</h1>
      </div>
      <div class="tools">
        <select v-model="days" aria-label="计划窗口" :disabled="saving">
          <option v-for="d in [1, 7, 14, 31]" :value="d">
            {{ d === 1 ? '今天' : '未来 ' + d + ' 天' }}
          </option>
        </select>
        <button class="btn" :disabled="offline || loading" @click="read">
          <RefreshCw :size="15" />重新计算
        </button>
        <button
          class="btn"
          :disabled="!data || loading || exporting"
          @click="exportPlan"
        >
          <Download :size="15" />{{ exporting ? '正在导出…' : '导出需求' }}
        </button>
        <button
          v-if="can('sale')"
          class="primary"
          :disabled="!data || loading"
          @click="open('sale')"
        >
          <Plus :size="16" />销售订单
        </button>
      </div>
    </div>
    <p v-if="offline" class="warning">生产计划需要联网，恢复网络后重新核算。</p>
    <p v-else-if="error" class="warning">{{ error }}</p>
    <p v-else-if="loading">正在核对工单和库存…</p>
    <template v-if="data">
      <p>
        {{ data.today }} 至 {{ dates.at(-1) }} ·
        含逾期未完工单和窗口内未排销售量 ·
        {{ new Date(data.at).toLocaleTimeString('zh-CN') }} 快照
      </p>
      <div class="metrics">
        <button
          class="card"
          v-for="[label, value, unit, icon, index] in stats"
          @click="tab = index"
        >
          <component :is="icon" :size="19" /><span>{{ label }}</span
          ><strong
            >{{ fmt(value) }} <small>{{ unit }}</small></strong
          >
        </button>
      </div>
      <p class="warning" v-if="incomplete">
        <TriangleAlert
          :size="16"
        />部分配方缺少标准或存在多个生产配方，需求与采购建议可能不完整。<button
          class="link"
          @click="tab = 4"
        >
          核对配方
        </button>
      </p>
      <div class="card">
        <div class="tabs">
          <button
            v-for="(t, i) in tabs"
            :class="{ on: i === tab }"
            @click="tab = i"
          >
            {{ t }}
          </button>
        </div>
        <div class="spread toolbar">
          <div class="tools">
            <input
              v-if="tab !== 3"
              v-model="search"
              type="search"
              aria-label="计划搜索"
              placeholder="名称或编码"
            />
            <select v-if="tab === 0" v-model="status" aria-label="齐套状态">
              <option value="">全部状态</option>
              <option v-for="s in ['齐套', '缺料', '待入库', '待补标准']">
                {{ s }}
              </option>
            </select>
            <span v-if="tab === 3"
              >剩余任务 / 当日产能（箱） · 点击单元格维护</span
            >
            <span v-else>共 {{ filtered.length }} 项</span>
          </div>
          <button
            class="btn"
            v-if="can('planOrder') && tab === 0"
            @click="open('planOrder')"
          >
            <Plus :size="15" />安排生产
          </button>
          <button
            class="btn"
            v-if="can('capacity') && tab === 3"
            @click="open('capacity')"
          >
            设置产能
          </button>
        </div>
        <div class="scroll">
          <table v-if="tab === 0">
            <thead>
              <tr>
                <th>工单 / 销售单</th>
                <th>计划日</th>
                <th>产线</th>
                <th>配方</th>
                <th>剩余箱数</th>
                <th>齐套检查</th>
                <th>操作</th>
              </tr>
            </thead>
            <tbody>
              <template
                v-for="{ job: j, status: state } in shown"
                :key="j.code"
              >
                <tr>
                  <td>
                    {{ j.code
                    }}<small
                      >{{ j.state }} {{ j.line ? j.sale : '' }}
                      {{ j.count > 1 ? '共 ' + j.count + ' 张' : '' }}</small
                    >
                  </td>
                  <td :class="{ red: j.day < data.today }">{{ j.day }}</td>
                  <td>{{ j.line ? j.line + ' 号线' : '未安排' }}</td>
                  <td>
                    {{ sku(j.product) }}<small>{{ j.product }}</small>
                  </td>
                  <td>{{ fmt(j.boxes) }}</td>
                  <td>
                    <span
                      class="pill"
                      :class="{
                        warn: state === '待补标准' || state === '待入库',
                        danger: state === '缺料',
                      }"
                      >{{ state }}</span
                    >
                  </td>
                  <td>
                    <div class="tools">
                      <button
                        class="link"
                        @click="focus = focus === j.code ? '' : j.code"
                      >
                        {{ focus === j.code ? '收起' : '用料' }}
                      </button>
                      <button
                        class="link"
                        v-if="can('planOrder') && !j.line"
                        @click="
                          open('planOrder', {
                            sale: j.code,
                            product: j.product,
                            qty: j.boxes,
                            day: j.day,
                          })
                        "
                      >
                        排产
                      </button>
                      <button
                        class="link"
                        v-if="
                          can('movePlan') &&
                          j.state === '待开工' &&
                          !j.code.startsWith('汇总/')
                        "
                        @click="
                          open('movePlan', {
                            wo: j.code,
                            day: j.day,
                            line: j.line,
                            previousDay: j.day,
                            previousLine: j.line,
                            qty: j.boxes,
                          })
                        "
                      >
                        改排
                      </button>
                    </div>
                  </td>
                </tr>
                <tr v-if="focus === j.code">
                  <td colspan="7" class="detail">
                    <table>
                      <thead>
                        <tr>
                          <th>层级 · 用料</th>
                          <th>来源配方</th>
                          <th>需求</th>
                          <th>仓库分配</th>
                          <th>预计抵扣</th>
                          <th>缺口</th>
                          <th>建议</th>
                        </tr>
                      </thead>
                      <tbody>
                        <tr v-for="n in list">
                          <td
                            :style="{ paddingLeft: 14 + n.level * 18 + 'px' }"
                          >
                            {{ n.level + 1 }} · {{ name(n.material) }} /
                            {{ items.get(n.material)?.unit }}
                          </td>
                          <td>{{ n.product }}</td>
                          <td>{{ fmt(n.demand) }}</td>
                          <td>{{ fmt(n.stock) }}</td>
                          <td>{{ fmt(n.expected) }}</td>
                          <td>{{ fmt(n.shortage) }}</td>
                          <td>
                            {{
                              n.issue ||
                              (n.make
                                ? '自制 ' + n.cases + ' 箱'
                                : n.shortage
                                  ? '采购'
                                  : '—')
                            }}
                          </td>
                        </tr>
                      </tbody>
                    </table>
                  </td>
                </tr>
              </template>
            </tbody>
          </table>
          <table v-if="tab === 1">
            <thead>
              <tr>
                <th>销售订单</th>
                <th>客户 / 成品</th>
                <th>交期</th>
                <th>订单箱数</th>
                <th>待排</th>
                <th>已排工单</th>
                <th>操作</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="s in shown">
                <td>{{ s.code }}</td>
                <td>
                  {{ s.customer }}<small>{{ sku(s.product) }}</small>
                </td>
                <td :class="{ red: s.remaining && s.due < data.today }">
                  {{ s.due }}
                </td>
                <td>{{ fmt(s.qty) }}</td>
                <td>{{ fmt(s.remaining) }}</td>
                <td>
                  <div
                    v-for="w in s.work"
                    :class="{ red: w.day > s.due || w.changed }"
                  >
                    {{ w.wo }} · {{ w.qty }} 箱<small
                      >{{ w.day }} · {{ w.line }} 号线 · {{ w.state }}
                      {{ w.day > s.due ? '超过交期' : '' }}
                      {{ w.changed ? '工单已变更，请复核' : '' }}</small
                    >
                  </div>
                  {{ s.work.length ? '' : '—' }}
                </td>
                <td>
                  <div
                    class="tools"
                    v-if="
                      (can('planOrder') || can('cancelSale')) && s.remaining
                    "
                  >
                    <button
                      v-if="can('planOrder')"
                      class="link"
                      @click="
                        open('planOrder', {
                          sale: s.code,
                          product: s.product,
                          qty: s.remaining,
                          day: s.due,
                        })
                      "
                    >
                      排产</button
                    ><button
                      v-if="can('cancelSale') && !s.scheduled"
                      class="link"
                      @click="open('cancelSale', { sale: s.code })"
                    >
                      取消
                    </button>
                  </div>
                  <span v-else>{{ s.remaining ? '待排' : '已排完' }}</span>
                </td>
              </tr>
            </tbody>
          </table>
          <table v-if="tab === 2" class="requirements">
            <thead>
              <tr>
                <th>物料 / 单位</th>
                <th>需求量</th>
                <th>当前可用</th>
                <th>分配仓存</th>
                <th>预计抵扣</th>
                <th>净缺口</th>
                <th>首次缺料</th>
                <th>建议</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="r in shown">
                <td>
                  {{ r.item.name }} · {{ r.item.unit
                  }}<small>{{ r.item.code }} / {{ r.item.kind }}</small>
                </td>
                <td>{{ r.issue && r.demand === 0 ? '—' : fmt(r.demand) }}</td>
                <td>{{ fmt(r.available) }}</td>
                <td>{{ fmt(r.used) }}</td>
                <td>{{ fmt(r.expected) }}</td>
                <td :class="{ red: r.shortage > 0 }">{{ fmt(r.shortage) }}</td>
                <td>{{ r.day || '—' }}</td>
                <td>
                  <small class="red" v-if="r.issue">{{ r.issue }}</small
                  ><strong v-if="r.purchase"
                    >采购 {{ fmt(r.purchase) }} {{ r.item.unit }}</strong
                  >
                  <small v-if="r.onOrder"
                    >在途 {{ fmt(r.onOrder) }} · 可抵扣
                    {{ fmt(r.covered) }}</small
                  >
                  <small v-if="r.pending"
                    >待审批 {{ fmt(r.pending) }}，未抵扣</small
                  >
                  <button
                    v-if="buy && r.purchase && !r.issue && !r.pending"
                    :disabled="offline"
                    class="link"
                    @click="emit('buy', r)"
                  >
                    转采购单
                  </button>
                  <button
                    v-if="r.cases && can('planOrder')"
                    class="link"
                    @click="
                      open('planOrder', {
                        product: r.make,
                        qty: r.firstCases,
                        day: r.day,
                      })
                    "
                  >
                    自制 {{ fmt(r.cases) }} 箱</button
                  ><span
                    v-else-if="
                      !r.purchase && !r.issue && !r.cases && !r.onOrder
                    "
                    >—</span
                  >
                </td>
              </tr>
            </tbody>
          </table>
          <table v-if="tab === 3" class="load">
            <thead>
              <tr>
                <th>产线</th>
                <th v-for="d in dates">
                  {{ d.slice(5) }}
                  {{
                    ['日', '一', '二', '三', '四', '五', '六'][
                      new Date(d).getUTCDay()
                    ]
                  }}
                </th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="l in shown">
                <th>{{ l.id }} 号线</th>
                <td v-for="d in dates">
                  <button
                    v-if="can('capacity')"
                    :class="{
                      hot: over(cell(l.id, d)),
                      ok: cell(l.id, d).boxes > 0,
                      stop: cell(l.id, d).boxes === 0,
                    }"
                    @click="
                      open('capacity', {
                        line: l.id,
                        day: d,
                        boxes: cell(l.id, d).boxes,
                      })
                    "
                  >
                    {{ fmt(cell(l.id, d).load) }} /
                    {{ fmt(cell(l.id, d).boxes) }}
                    <small v-if="over(cell(l.id, d))"
                      >超
                      {{ fmt(cell(l.id, d).load - cell(l.id, d).boxes) }}
                      箱</small
                    ><small v-else-if="cell(l.id, d).boxes === 0">停产</small
                    ><small v-else-if="cell(l.id, d).boxes"
                      >{{
                        Math.round(
                          (cell(l.id, d).load * 100) / cell(l.id, d).boxes,
                        )
                      }}%</small
                    >
                  </button>
                </td>
              </tr>
            </tbody>
          </table>
          <table v-if="tab === 4">
            <thead>
              <tr>
                <th>配方</th>
                <th>产出</th>
                <th>每箱标准用量</th>
                <th>维护</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="p in shown">
                <td>
                  {{ p.name }}<small>{{ p.code }}</small>
                </td>
                <td>
                  {{ p.output ? name(p.output) + ' × ' + p.pack : '成品'
                  }}<small v-if="p.preferred">优先生产配方</small>
                </td>
                <td>
                  <div v-for="m in p.bom">
                    {{ name(m) }} · {{ fmt(p.rates[m]) }}
                    {{ items.get(m)?.unit }}
                  </div>
                </td>
                <td>
                  <button
                    v-if="can('standards')"
                    class="link"
                    @click="
                      open('standards', {
                        product: p.code,
                        preferred: p.preferred,
                      })
                    "
                  >
                    维护标准</button
                  ><span v-else>管理员维护</span>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
        <p v-if="!shown.length" class="empty">暂无匹配记录</p>
        <div v-if="filtered.length > 20" class="tools pager">
          <button class="btn" :disabled="!page" @click="page--">上一页</button
          >第 {{ page + 1 }} 页<button
            class="btn"
            :disabled="(page + 1) * 20 >= filtered.length"
            @click="page++"
          >
            下一页
          </button>
        </div>
      </div>
      <p v-if="tab === 0">
        按需求日分配库存，同日优先生产中工单。齐套仅表示计算时的物料覆盖情况，不锁库存。超过
        1,000 张待开工工单的部分按日期、产线和配方合并。
      </p>
      <p v-if="tab === 1">
        已排数量按下达时记录，未扣减实际发货。{{
          data.moreSales ? '只列前 500 单，优先显示待排订单。' : ''
        }}
      </p>
      <p v-if="tab === 2">
        自制按钮默认安排首次缺料日的需求。预计抵扣包括当日及此前安排的半成品产出和建议自制的整箱余量。只抵扣预计按时到货的已审批在途量，待审批和逾期量不抵扣。采购建议按库存单位计算，需人工核实包装规格和交期。
      </p>
      <p v-if="tab === 3">
        未设置显示「—」，停产填
        0。超载只预警，未开工的工单可在排产页改排。未排销售量不占用产能。
      </p>
      <p v-if="tab === 4">
        标准用量按每箱填写。多条配方产出同一半成品时，请指定优先配方。
      </p>
    </template>
    <dialog ref="modal" @cancel="saving && $event.preventDefault()">
      <form v-if="mode" @submit.prevent="save">
        <div class="spread">
          <h2>{{ titles[mode] }}</h2>
          <button
            class="plain"
            type="button"
            aria-label="关闭"
            :disabled="saving"
            @click="modal?.close()"
          >
            <X :size="18" />
          </button>
        </div>
        <strong v-if="form.wo || form.sale">{{ form.wo || form.sale }}</strong>
        <label v-if="mode === 'sale'"
          >客户名称<input required v-model.trim="form.customer" maxlength="120"
        /></label>
        <label v-if="['sale', 'planOrder'].includes(mode)"
          >生产配方<select
            required
            v-model="form.product"
            :disabled="!!form.sale"
          >
            <option
              v-for="p in rows('recipes').filter(
                (x) => !x.stopped && (mode !== 'sale' || !x.output),
              )"
              :value="p.code"
            >
              {{ p.code }} · {{ p.name }}
            </option>
          </select></label
        >
        <label v-if="['planOrder', 'sale'].includes(mode)"
          >数量（箱）<input
            v-model.number="form.qty"
            type="number"
            min="1"
            max="10000000"
            required
        /></label>
        <label v-if="mode === 'sale'"
          >交货日期<input
            type="date"
            :min="data?.today"
            v-model="form.due"
            required
        /></label>
        <template v-if="['capacity', 'movePlan', 'planOrder'].includes(mode)">
          <label
            >生产日期<input
              required
              type="date"
              :min="data?.today"
              v-model="form.day"
          /></label>
          <label
            >生产线<select required v-model="form.line">
              <option v-for="l in lines" :value="l.id">{{ l.id }} 号线</option>
            </select></label
          >
          <label v-if="mode === 'capacity'"
            >当日产能（箱，停产填 0）<input
              v-model.number="form.boxes"
              type="number"
              min="0"
              max="10000000"
              required
          /></label>
          <p v-else-if="form.day && !dates.includes(form.day)">
            计划日在当前窗口外，请扩大计划范围后核对负荷。
          </p>
          <p v-else :class="{ red: over(projected) }">
            调整后 {{ fmt(projected.load) }} 箱 ·
            {{
              projected.boxes == null
                ? '未设产能'
                : '产能 ' + projected.boxes + ' 箱'
            }}
            {{ over(projected) ? ' · 超载，请核对排期' : '' }}
          </p>
        </template>
        <label v-if="mode === 'cancelSale'"
          >取消原因<input required maxlength="120" v-model.trim="form.note"
        /></label>
        <template v-if="mode === 'standards' && current">
          <strong>{{ current.name }} · 每箱用量</strong>
          <label v-for="m in current.bom"
            >{{ name(m) }}（{{ items.get(m)?.unit }}）<input
              v-model="rates[m]"
              :readonly="hasRates"
              type="number"
              step="0.000001"
              min="0.000001"
              max="10000000"
              required
          /></label>
          <label v-if="current.output"
            ><input
              type="checkbox"
              v-model="form.preferred"
              :disabled="current.preferred"
            />
            设为此半成品的优先生产配方</label
          >
          <p>只允许补录缺失标准。已开工批次的历史用量快照保持不变。</p>
        </template>
        <p class="red" v-if="fault">{{ fault }}</p>
        <button class="primary" :disabled="saving || offline || !data">
          {{ saving ? '提交中…' : '确认' + titles[mode] }}
        </button>
      </form>
    </dialog>
  </section>
</template>
<style scoped>
.planning {
  min-width: 0;
}
h1 {
  margin: 8px 0 0;
}
p,
.toolbar {
  color: #587086;
  font-size: 13px;
  line-height: 1.7;
}
.spread,
.tools {
  flex-wrap: wrap;
  gap: 10px;
}
.metrics {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 14px;
  margin: 16px 0;
}
.metrics button {
  padding: 18px 20px;
  display: grid;
  grid-template-columns: 1fr auto;
  text-align: left;
  color: #607488;
  font-size: 13px;
}
.metrics button:hover {
  border-color: #70beaf;
}
.metrics svg {
  color: #008b78;
  grid-area: 1/2/3/3;
}
.metrics button:last-child svg {
  color: #de8016;
}
.metrics strong {
  font-size: 24px;
  color: #172f47;
}
small {
  display: block;
  color: #708297;
  font-size: 12px;
  margin-top: 4px;
}
.metrics small {
  display: inline;
}
.toolbar,
.pager {
  padding: 14px 18px;
}
.tabs {
  display: flex;
  border-bottom: 1px solid #e4eaf0;
  overflow: auto;
  padding: 0 8px;
}
.tabs button {
  white-space: nowrap;
  border-bottom: 3px solid transparent;
  padding: 16px 14px;
  color: #52677a;
  font-size: 14px;
}
.tabs .on {
  font-weight: 650;
  color: #008b78;
  border-color: #008b78;
}
.red,
.red small {
  color: #b7361b;
}
.detail {
  padding: 6px 18px;
  background: #f6fafb;
}
.load td {
  padding: 5px;
}
.load th {
  position: sticky;
  left: 0;
}
.load button {
  background: #f4f6f9;
  padding: 12px 8px;
  border-radius: 6px;
  width: 100%;
  justify-content: center;
  flex-direction: column;
  color: #36526b;
}
.load .ok {
  background: #e1f6ef;
  color: #007159;
}
.load .stop {
  background: #fceece;
}
.load .hot {
  background: #ffe6da;
  color: #b03916;
}
.load .hot small {
  color: inherit;
}
dialog {
  width: min(430px, 94vw);
  max-height: 90dvh;
  border: none;
  padding: 24px;
  border-radius: 14px;
  color: #20344a;
}
dialog::backdrop {
  background: #11253880;
}
form {
  display: grid;
  gap: 16px;
}
form label {
  display: grid;
  gap: 6px;
  font-size: 13px;
}
form label:has([type='checkbox']) {
  display: flex;
}
@media (max-width: 720px) {
  .metrics {
    grid-template-columns: 1fr 1fr;
    gap: 8px;
  }
  .metrics button {
    padding: 12px;
  }
  .toolbar input {
    max-width: 155px;
  }
  .toolbar {
    padding: 12px;
  }
  .tools {
    gap: 6px;
  }
  .tabs button {
    padding: 14px 10px;
  }
}
@media (max-width: 720px) {
  .tabs {
    display: grid;
    grid-template-columns: repeat(3, minmax(0, 1fr));
    padding: 0;
  }
  .tabs button {
    justify-content: center;
    font-size: 13px;
    padding: 10px 2px;
  }
  .requirements {
    white-space: normal;
  }
  .requirements thead {
    display: none;
  }
  .requirements tr {
    display: grid;
    grid-template-columns: repeat(3, minmax(0, 1fr));
    padding: 12px;
    gap: 10px;
    border-top: 1px solid #e4eaf0;
  }
  .requirements td {
    padding: 0;
    border: none;
    overflow-wrap: anywhere;
  }
  .requirements td:first-child {
    grid-column: 1/3;
    font-weight: 600;
  }
  .requirements td:last-child {
    grid-area: 1/3;
    color: #087b68;
  }
  .requirements td:before {
    display: block;
    font-size: 11px;
    color: #697b8d;
  }
  .requirements td:nth-child(2):before {
    content: '需求量';
  }
  .requirements td:nth-child(3):before {
    content: '当前可用';
  }
  .requirements td:nth-child(4):before {
    content: '分配仓存';
  }
  .requirements td:nth-child(5):before {
    content: '预计抵扣';
  }
  .requirements td:nth-child(6):before {
    content: '净缺口';
  }
  .requirements td:nth-child(7):before {
    content: '首次缺料';
  }
}
</style>
