<script setup lang="ts">
import { computed, ref, watch, onBeforeUnmount, nextTick } from "vue";
import { Download, RefreshCw, ArrowRight, Bell, X } from "lucide-vue-next";
import { request, type Row } from "./api";
import { download } from "./excel";

const props = defineProps<{ session: Row; device: string; offline: boolean }>();
const names: Record<string, string> = {
  boxes: "确认产量",
  shipped: "发货量",
  pending: "待确认报工",
  failures: "食安检查不合格",
  loss: "每箱报废",
  downtime: "设备停机",
  revenue: "销售净额",
  profit: "销售毛利",
  margin: "毛利率",
};
const units: Record<string, string> = {
  boxes: "箱",
  shipped: "箱",
  pending: "箱",
  failures: "次",
  loss: "克",
  downtime: "分钟",
  revenue: "元",
  profit: "元",
  margin: "%",
};
const keys = ["boxes", "shipped", "pending", "failures", "loss", "downtime"];
const shownKeys = computed(() =>
  data.value?.sales ? [...keys, "revenue", "profit", "margin"] : keys,
);
const sign = (key: string) => (["boxes", "shipped"].includes(key) ? "＜" : "≥");
const num = (v: number | null) =>
  v == null ? "—" : v.toLocaleString("zh-CN", { maximumFractionDigits: 2 });
const tabs = ["指标总览", "预警跟进", "预警规则", "操作记录"];
const tab = ref(0),
  span = ref(7),
  until = ref(""),
  line = ref(0),
  metric = ref("boxes"),
  page = ref(0);
const filter = ref("全部"),
  data = ref<Row>(),
  loading = ref(false),
  error = ref(""),
  problem = ref(""),
  saving = ref(false);
const edit = ref<Row>(),
  dlg = ref<HTMLDialogElement>(),
  reason = ref(""),
  selected = ref("");
const lines = ref<Row[]>([]),
  today = ref("");
const may = (action: string) =>
  !props.offline &&
  (props.session.can
    ? props.session.can(action)
    : ["admin", "leader"].includes(props.session.roleKey));
const label = (id: number) =>
  lines.value.find((l) => l.id === id)?.name || id + " 号线";
const current = computed<Row[]>(
  () => data.value?.rows.filter((x: Row) => x.day >= data.value!.lo) ?? [],
);
const previous = computed<Row[]>(
  () => data.value?.rows.filter((x: Row) => x.day < data.value!.lo) ?? [],
);
function aggregate(rows: Row[]): Row {
  const sum = (key: string) => rows.reduce((total, r) => total + r[key], 0);
  const result: Row = {};
  for (const key of [...keys, "checks", "missing"])
    if (key !== "loss") result[key] = sum(key);
  const grams = rows.reduce(
    (total, r) => total + Math.round(r.scrap * 1000),
    0,
  );
  result.loss =
    result.boxes && !result.missing
      ? Math.round((grams * 100) / result.boxes) / 100
      : null;
  if (data.value?.sales) {
    result.unlinked = sum("unlinked");
    result.uncosted = sum("uncosted");
    result.linked = sum("linked");
    const money = (key: string) =>
      rows.reduce((n, r) => n + Math.round((r[key] ?? 0) * 100), 0) / 100;
    result.revenue = money("revenue");
    result.profit = result.linked && !result.uncosted ? money("profit") : null;
    result.margin =
      result.revenue > 0 && result.profit != null
        ? (result.profit * 100) / result.revenue
        : null;
  }
  return result;
}
const totals = computed(() => aggregate(current.value)),
  prior = computed(() => aggregate(previous.value));
function group(rows: Row[]) {
  const groups = new Map<string, Row[]>();
  for (const r of rows) {
    if (!groups.has(r.day)) groups.set(r.day, []);
    groups.get(r.day)!.push(r);
  }
  return Array.from(
    groups,
    ([day, list]) => ({ day, ...aggregate(list) }) as Row,
  );
}
const points = computed(() => group(current.value)),
  before = computed(() => group(previous.value));
const peak = computed(() =>
  Math.max(
    1,
    ...points.value.concat(before.value).map((r) => r[metric.value] ?? 0),
  ),
);
const bottom = computed(() =>
  Math.min(
    0,
    ...points.value.concat(before.value).map((r) => r[metric.value] ?? 0),
  ),
);
function bar(value: number | null) {
  const range = peak.value - bottom.value;
  return {
    height: (Math.abs(value ?? 0) * 100) / range + "%",
    bottom: ((Math.min(value ?? 0, 0) - bottom.value) * 100) / range + "%",
    position: "relative" as const,
  };
}
const index = computed(() =>
  Math.max(
    0,
    points.value.findIndex((x) => x.day === selected.value),
  ),
);
const breakdown = computed(() =>
  lines.value
    .filter((l) => !line.value || l.id === line.value)
    .map(
      (l) =>
        ({
          line: l.id,
          ...aggregate(current.value.filter((r) => r.line === l.id)),
        }) as Row,
    )
    .sort((a, b) => b.boxes - a.boxes),
);
const alerts = computed<Row[]>(() => data.value?.alerts ?? []);
const openAlerts = computed(() =>
  alerts.value.filter((r) => r.status !== "已处理"),
);
const visible = computed<Row[]>(() =>
  tab.value === 1
    ? alerts.value.filter(
        (x) => filter.value === "全部" || x.status === filter.value,
      )
    : tab.value === 2
      ? (data.value?.rules ?? [])
      : (data.value?.history ?? []),
);
const cards = computed(() =>
  tab.value === 3
    ? visible.value
    : visible.value.slice(page.value * 18, page.value * 18 + 18),
);
let seq = 0;
async function read(auto = false) {
  const token = ++seq;
  error.value = "";
  if (!auto) data.value = undefined;
  if (props.offline) {
    loading.value = false;
    return;
  }
  loading.value = true;
  const params = new URLSearchParams({
    line: String(line.value),
    span: String(span.value),
    page: String(tab.value === 3 ? page.value : 0),
  });
  if (until.value) params.set("until", until.value);
  try {
    const result = await request("overview?" + params);
    if (token !== seq) return;
    if (result.sales) {
      const money = new Map<string, Row>(
        result.sales.map((r: Row) => [r.day + "-" + r.line, r]),
      );
      for (const row of result.rows) {
        Object.assign(
          row,
          { revenue: 0, profit: null, linked: 0, uncosted: 0, unlinked: 0 },
          money.get(row.day + "-" + row.line),
        );
        row.margin =
          row.revenue > 0 && row.profit != null
            ? Math.round((row.profit * 10000) / row.revenue) / 100
            : null;
      }
    } else if (!keys.includes(metric.value)) metric.value = "boxes";
    data.value = result;
    lines.value = result.lines;
    today.value = result.today;
    if (!points.value.some((r) => r.day === selected.value))
      selected.value = result.hi;
    if (tab.value !== 3 && page.value * 18 >= visible.value.length)
      page.value = 0;
  } catch (e: any) {
    if (token === seq) {
      data.value = undefined;
      error.value = e.message;
    }
  } finally {
    if (token === seq) loading.value = false;
  }
}
function switchTab(n: number) {
  tab.value = n;
  page.value = 0;
  filter.value = "全部";
  if (n === 3 || loading.value) read(true);
}
function turn(step: number) {
  page.value += step;
  if (tab.value === 3) read(true);
}
watch(
  [line, span, until, () => props.offline],
  () => {
    page.value = 0;
    selected.value = "";
    if (props.offline) dlg.value?.close();
    read();
  },
  { immediate: true },
);
const timer = window.setInterval(() => {
  if (
    !document.hidden &&
    !edit.value &&
    !props.offline &&
    !loading.value &&
    tab.value <= 1
  )
    read(true);
}, 60000);
onBeforeUnmount(() => {
  seq++;
  window.clearInterval(timer);
});
async function open(r: Row, decision: string) {
  edit.value = { ...r, decision, id: crypto.randomUUID() };
  reason.value = "";
  problem.value = "";
  await nextTick();
  dlg.value?.showModal();
}
async function submit() {
  const r = edit.value;
  if (!r || saving.value) return;
  const rule = r.decision === "配置",
    action = rule ? "overviewRule" : "overviewAct";
  if (!may(action)) return;
  saving.value = true;
  problem.value = "";
  try {
    const fields = rule
      ? { threshold: r.threshold, enabled: r.enabled }
      : {
          day: r.day,
          decision: r.decision,
          observed: r.observed,
          ruleVersion: r.ruleVersion,
        };
    await request("actions/" + action, {
      id: r.id,
      device: props.device,
      line: r.line,
      metric: r.metric,
      revision: r.revision,
      note: reason.value.trim(),
      ...fields,
    });
    dlg.value?.close();
    await read(true);
  } catch (e: any) {
    problem.value = e.message;
  } finally {
    saving.value = false;
  }
}
function exportRows() {
  const d = data.value!;
  download("运营日报_" + d.lo + "_" + d.hi, [
    [
      "生产日",
      "产线",
      ...shownKeys.value.map((k) => names[k] + "（" + units[k] + "）"),
      "食安检查次数",
      "缺报废重量笔数",
    ],
    ...current.value.map((r) => [
      r.day,
      label(r.line),
      ...shownKeys.value.map((k) => r[k] ?? "—"),
      r.checks,
      r.missing,
    ]),
    [],
    [
      "预警生产日",
      "产线",
      "指标",
      "实际",
      "条件",
      "阈值",
      "状态",
      "处理账号",
      "说明",
    ],
    ...alerts.value.map((r) => [
      r.day,
      label(r.line),
      names[r.metric],
      r.observed,
      sign(r.metric),
      r.threshold,
      r.status,
      r.actor ?? "",
      r.note ?? "",
    ]),
  ]);
}
</script>

<template>
  <section class="ov">
    <div class="row top">
      <div>
        <h2>运营中心</h2>
        <small>按生产日统计成品 · 设备停机按台累计</small>
      </div>
      <div class="row">
        <button class="btn" @click="read(true)" :disabled="loading || offline">
          <RefreshCw :size="15" /> 刷新
        </button>
        <button
          class="btn"
          @click="exportRows"
          :disabled="!data || loading || offline"
        >
          <Download :size="15" /> 导出日报
        </button>
      </div>
    </div>
    <div class="row controls">
      <select v-model="line" aria-label="产线">
        <option :value="0">全厂产线</option>
        <option v-for="l in lines" :key="l.id" :value="l.id">
          {{ l.name }}
        </option>
      </select>
      <select v-model="span" aria-label="统计天数">
        <option v-for="n in [1, 7, 14, 30, 31]" :key="n" :value="n">
          近 {{ n }} 天
        </option>
      </select>
      <label
        >截至
        <input
          type="date"
          aria-label="截止日"
          :max="today"
          :value="until || today"
          @change="until = ($event.target as HTMLInputElement).value"
      /></label>
      <button v-if="until" class="link" @click="until = ''">回到今天</button>
      <small v-if="data"
        >{{ data.lo }} 至 {{ data.hi }} ·
        {{ new Date(data.at).toLocaleTimeString("zh-CN", { hour12: false }) }}
        更新</small
      >
    </div>
    <div class="switcher">
      <button
        v-for="(name, n) in tabs"
        :key="name"
        :class="{ chosen: tab === n }"
        @click="switchTab(n)"
      >
        {{ name
        }}<b v-if="n === 1 && openAlerts.length">{{ openAlerts.length }}</b>
      </button>
    </div>
    <p v-if="offline">请联网查看实时运营数据。</p>
    <p v-else-if="error" class="err" role="alert">{{ error }}</p>
    <p v-else-if="!data">正在汇总产线…</p>
    <template v-else-if="tab === 0">
      <div class="metrics">
        <button
          v-for="k in shownKeys"
          :key="k"
          :class="{ active: k === metric }"
          @click="metric = k"
          :aria-pressed="k === metric"
        >
          <span>{{ names[k] }}</span>
          <strong
            >{{ num(totals[k]) }} <small>{{ units[k] }}</small></strong
          >
          <small v-if="k === 'loss' && totals.missing"
            >缺 {{ totals.missing }} 笔重量</small
          >
          <small v-else>上期 {{ num(prior[k]) }}</small>
        </button>
      </div>
      <p class="context" v-if="data.sales">
        销售按原发货生产日归属，已扣退货。毛利采用最新成本。
        <span v-if="totals.unlinked"
          >未关联销售单 {{ totals.unlinked }} 笔，不计金额。</span
        >
        <span v-if="totals.uncosted"
          >已关联出货中
          {{ totals.uncosted }} 笔待核成本，暂不展示汇总毛利。</span
        >
        <a href="#profit">按订单核对</a>
      </p>
      <div class="panels">
        <div class="box">
          <div class="row top">
            <h3>
              {{ names[metric] }}趋势 <small>· {{ units[metric] }}</small>
            </h3>
            <div class="row legend"><span>本期</span><span>上期</span></div>
          </div>
          <div class="bars">
            <i
              v-if="bottom < 0"
              class="baseline"
              :style="{ top: (154 * peak) / (peak - bottom) + 'px' }"
            ></i>
            <button
              v-for="(r, i) in points"
              :key="r.day"
              @click="selected = r.day"
              :class="{ focus: r.day === selected }"
              :title="r.day + ' · ' + num(r[metric]) + ' ' + units[metric]"
              :aria-label="r.day + ' ' + names[metric] + ' ' + num(r[metric])"
            >
              <span class="pair"
                ><i
                  v-for="(item, j) in [before[i], r]"
                  :key="j"
                  :style="bar(item?.[metric])"
                  :class="{ negative: item?.[metric] < 0 }"
                ></i
              ></span>
              <small>{{
                i % Math.ceil(span / 7) === 0
                  ? r.day.slice(5).replace("-", "/")
                  : " "
              }}</small>
            </button>
          </div>
          <p v-if="points.length" class="readout">
            {{ points[index].day }}　<b
              >{{ num(points[index][metric]) }} {{ units[metric] }}</b
            >　上期 {{ before[index]?.day }}　{{ num(before[index]?.[metric]) }}
          </p>
          <small
            >上期取紧邻的等长时段。今天的数据仍在累计，缺失值以“—”表示。</small
          >
        </div>
        <div class="box">
          <div class="row top">
            <h3><Bell :size="16" /> 待跟进</h3>
            <button class="link" @click="switchTab(1)">
              全部 {{ openAlerts.length }} <ArrowRight :size="14" />
            </button>
          </div>
          <p v-if="!openAlerts.length">所选时段暂无待跟进预警</p>
          <button
            class="item"
            v-for="r in openAlerts.slice(0, 4)"
            :key="r.day + r.line + r.metric"
            @click="switchTab(1)"
          >
            <span
              >{{ label(r.line) }} · {{ names[r.metric]
              }}<small>{{ r.day }} · {{ r.status }}</small></span
            >
            <b>{{ num(r.observed) }} {{ units[r.metric] }}</b>
          </button>
        </div>
      </div>
      <div class="box">
        <div class="row top">
          <h3>产线对比</h3>
          <small>选择产线查看单线趋势及预警</small>
        </div>
        <div class="scroll">
          <table>
            <thead>
              <tr>
                <th>产线</th>
                <th v-for="k in shownKeys" :key="k">
                  {{ names[k] }} · {{ units[k] }}
                </th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="r in breakdown" :key="r.line">
                <td>
                  <button class="link" @click="line = r.line">
                    {{ label(r.line) }}
                  </button>
                </td>
                <td v-for="k in shownKeys" :key="k">{{ num(r[k]) }}</td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>
    </template>
    <template v-else>
      <div v-if="tab === 1" class="row">
        <select v-model="filter" aria-label="处理状态" @change="page = 0">
          <option v-for="s in ['全部', '待认领', '处理中', '已处理']" :key="s">
            {{ s }}
          </option></select
        ><small>按当前阈值复核所选时段。处理记录不改变原始业务状态。</small>
      </div>
      <p v-if="tab === 2">
        按产线设置每日阈值，保存后立即用于所选时段。产量和发货量在生产日结束后检查。未配置时仅提示食安检查不合格。
      </p>
      <p v-if="tab === 3">显示所选生产日的跟进记录及所选产线的全部规则变更。</p>
      <p v-if="!cards.length" class="box">暂无记录</p>
      <div class="list">
        <article
          v-for="r in cards"
          :key="r.operation || [r.day, r.line, r.metric].join('-')"
          class="box"
        >
          <div class="row top">
            <strong>{{ label(r.line) }} · {{ names[r.metric] }}</strong>
            <span class="tag" :class="{ amber: r.status === '待认领' }">{{
              r.status || r.state || (r.enabled ? "启用" : "停用")
            }}</span>
          </div>
          <p>
            {{ r.day || "每日" }}　<span v-if="r.observed != null"
              >实际 {{ num(r.observed) }} {{ units[r.metric] }}　</span
            >预警 {{ sign(r.metric) }} {{ num(r.threshold) }}
            {{ units[r.metric] }}
          </p>
          <small v-if="r.actor"
            >{{ r.actor }}
            {{ r.at ? new Date(r.at).toLocaleString("zh-CN") : "" }} ·
            {{ r.note }}</small
          >
          <div v-if="tab === 1 && may('overviewAct')" class="row">
            <button
              v-if="r.status === '待认领'"
              class="btn"
              @click="open(r, '认领')"
            >
              认领
            </button>
            <template v-if="r.canFinish"
              ><button class="primary" @click="open(r, '处理')">
                记录处理结果</button
              ><button class="btn" @click="open(r, '退回')">
                退回
              </button></template
            >
          </div>
          <button
            v-if="tab === 2 && may('overviewRule')"
            class="btn"
            @click="open(r, '配置')"
          >
            配置阈值
          </button>
        </article>
      </div>
      <div class="row pager">
        <button class="btn" @click="turn(-1)" :disabled="loading || !page">
          上一页
        </button>
        第 {{ page + 1 }} 页
        <button
          class="btn"
          @click="turn(1)"
          :disabled="
            loading ||
            !(tab === 3 ? data.more : visible.length > (page + 1) * 18)
          "
        >
          下一页
        </button>
      </div>
    </template>
    <dialog
      ref="dlg"
      @close="edit = undefined"
      @cancel="saving && $event.preventDefault()"
    >
      <form v-if="edit" @submit.prevent="submit">
        <div class="row top">
          <h3>{{ edit.decision }} · {{ names[edit.metric] }}</h3>
          <button
            type="button"
            aria-label="关闭"
            :disabled="saving"
            @click="dlg?.close()"
          >
            <X :size="18" />
          </button>
        </div>
        <p>
          {{ label(edit.line) }} · {{ edit.day || "按生产日" }} ·
          {{ sign(edit.metric) }} {{ edit.threshold }} {{ units[edit.metric] }}
        </p>
        <template v-if="edit.decision === '配置'">
          <label
            >预警阈值<input
              type="number"
              required
              :step="edit.metric === 'loss' ? 0.01 : 1"
              :min="edit.metric === 'loss' ? 0.01 : 1"
              max="1000000000"
              v-model.number="edit.threshold"
          /></label>
          <label
            ><input type="checkbox" v-model="edit.enabled" /> 启用预警</label
          >
        </template>
        <p v-else>本次实际 {{ num(edit.observed) }} {{ units[edit.metric] }}</p>
        <label
          >操作说明<input
            v-model="reason"
            required
            maxlength="200"
            placeholder="填写原因或处理结果"
        /></label>
        <p class="err" role="alert" v-if="problem">{{ problem }}</p>
        <button class="primary" :disabled="saving || offline || !reason.trim()">
          确认{{ edit.decision }}
        </button>
      </form>
    </dialog>
  </section>
</template>
<style scoped>
.ov {
  color: #20364c;
  min-width: 0;
  font-size: 14px;
  font-variant-numeric: tabular-nums;
}
.ov h2,
.ov h3 {
  margin: 0;
}
.ov h2 {
  font-size: 21px;
  margin-bottom: 5px;
}
.ov h3 {
  font-size: 16px;
  display: flex;
  align-items: center;
  gap: 7px;
}
.ov small {
  color: #667c93;
  font-size: 12px;
  line-height: 1.6;
}
.row,
.switcher,
.panels,
.metrics,
.list,
.ov button {
  display: flex;
  align-items: center;
  gap: 8px;
}
.row {
  flex-wrap: wrap;
}
.top {
  justify-content: space-between;
}
.ov .controls {
  margin: 18px 0 10px;
}
.controls small {
  margin-left: auto;
}
.ov input:not([type="checkbox"]),
.ov select {
  font: inherit;
  color: inherit;
  background: white;
  border: 1px solid #d7e2ec;
  border-radius: 7px;
  padding: 8px;
  max-width: 100%;
  min-height: 39px;
}
.ov .switcher {
  gap: 20px;
  border-bottom: 1px solid #dce5ed;
  margin-bottom: 16px;
  overflow: auto;
}
.ov .switcher button {
  white-space: nowrap;
  color: #5b6c80;
  border-radius: 0;
  padding: 12px 1px;
  background: none;
  border-bottom: 2px solid transparent;
  font-weight: 500;
}
.ov .switcher button.chosen {
  border-color: #058470;
  color: #007a68;
  font-weight: 650;
}
.switcher b,
.tag {
  border-radius: 20px;
  background: #e1f6f1;
  color: #03725e;
  padding: 3px 8px;
  font-size: 12px;
}
.tag.amber,
.switcher b {
  background: #fff1de;
  color: #a04d0b;
}
.metrics,
.panels,
.list {
  display: grid;
  grid-template-columns: repeat(6, minmax(0, 1fr));
  gap: 12px;
  align-items: stretch;
  margin-bottom: 15px;
}
.metrics button,
.box {
  min-width: 0;
  border: 1px solid #dce5ee;
  background: white;
  border-radius: 12px;
  padding: 16px;
  text-align: left;
}
.metrics button {
  flex-direction: column;
  align-items: flex-start;
  gap: 6px;
  font-size: 13px;
  color: #536a81;
  padding: 14px;
}
.context {
  font-size: 12px;
  color: #61778c;
  line-height: 1.6;
}
.context span {
  color: #92410c;
}
.context a {
  color: #007965;
}
@media (min-width: 1201px) {
  .metrics button:nth-child(n + 7) {
    grid-column: span 2;
    display: grid;
    grid-template-columns: 1fr auto;
    gap: 1px 8px;
  }
  .metrics button:nth-child(n + 7) strong {
    grid-column: 2;
    grid-row: 1 / 3;
  }
}
.metrics button.active {
  background: #ecfaf7;
  border-color: #16a18d;
  color: #057a68;
}
.metrics strong {
  font-size: clamp(18px, 1.6vw, 26px);
  color: #163049;
  overflow-wrap: anywhere;
  max-width: 100%;
}
.metrics .active strong {
  color: #006d60;
}
.panels {
  grid-template-columns: minmax(0, 1.85fr) minmax(285px, 1fr);
}
.legend {
  font-size: 12px;
  color: #667c93;
}
.legend span:before {
  content: "";
  display: inline-block;
  margin-right: 5px;
  background: #119982;
  width: 9px;
  height: 9px;
  border-radius: 2px;
}
.legend span + span:before {
  background: #bacce0;
}
.bars .baseline {
  position: absolute;
  left: 0;
  right: 0;
  border-top: 1px solid #738396;
}
.bars .pair i.negative {
  background: #be5d2f;
  border-radius: 0 0 4px 4px;
}
.bars .pair i.negative:first-child {
  background: #e0b6a2;
}
.bars {
  position: relative;
  display: flex;
  height: 180px;
  padding: 0 12px;
  margin-top: 17px;
  background: repeating-linear-gradient(
    to top,
    #e7eef5 0px,
    #e7eef5 1px,
    transparent 1px,
    transparent 25%
  );
  background-size: 100% 154px;
  background-repeat: no-repeat;
}
.bars button {
  flex: 1;
  min-width: 0;
  flex-direction: column;
  justify-content: flex-end;
  padding: 0 0 1px;
  gap: 6px;
}
.pair {
  height: 154px;
  display: flex;
  align-items: end;
  gap: 3%;
  justify-content: center;
  width: 90%;
}
.pair i {
  width: 38%;
  max-width: 24px;
  border-radius: 4px 4px 0 0;
  background: #bacce0;
}
.pair i + i {
  background: #119982;
}
.bars button:hover,
.bars button.focus {
  background: #00967c0d;
}
.bars .focus small {
  color: #007966;
  font-weight: 700;
}
.bars small {
  font-size: 11px;
  white-space: nowrap;
}
.readout {
  font-size: 13px;
  color: #52667d;
  margin: 13px 0 5px;
}
.readout b {
  color: #057764;
}
.ov .item {
  width: 100%;
  padding: 12px 0;
  justify-content: space-between;
  text-align: left;
  border-bottom: 1px solid #edf1f6;
  font-size: 13px;
}
.item small {
  display: block;
  margin-top: 2px;
}
.item b,
.err {
  color: #ae4a1c;
}
.scroll {
  overflow: auto;
}
.ov table {
  width: 100%;
  white-space: nowrap;
  font-size: 13px;
  border-collapse: collapse;
}
.ov th,
.ov td {
  text-align: right;
  border-bottom: 1px solid #eef2f5;
  padding: 11px 7px;
}
.ov th {
  color: #5d7288;
  font-weight: 500;
}
.ov th:first-child {
  text-align: left;
}
.list {
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 325px), 1fr));
  margin-top: 14px;
}
.list small {
  display: block;
  overflow-wrap: anywhere;
}
.list article > .row:last-child,
.list article > .btn {
  margin-top: 12px;
}
.pager {
  justify-content: center;
}
.ov dialog {
  padding: 20px;
  border: 0;
  border-radius: 14px;
  width: min(400px, 92vw);
  margin: auto;
  color: inherit;
}
.ov dialog::backdrop {
  background: #14253777;
}
.ov dialog label {
  display: block;
  margin-bottom: 16px;
}
.ov dialog input:not([type="checkbox"]) {
  width: 100%;
  display: block;
  margin-top: 6px;
}
@media (max-width: 1200px) {
  .metrics {
    grid-template-columns: repeat(3, minmax(0, 1fr));
  }
}
@media (max-width: 950px) {
  .panels {
    grid-template-columns: 1fr;
  }
  .controls small {
    margin-left: 0;
  }
}
@media (max-width: 600px) {
  .metrics {
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 8px;
  }
  .ov .switcher {
    gap: 14px;
    font-size: 13px;
  }
  .metrics button,
  .box {
    padding: 12px;
  }
  .ov .controls {
    margin-top: 12px;
  }
  .bars small {
    font-size: 10px;
  }
  .ov .item {
    font-size: 12px;
  }
  .readout {
    line-height: 1.7;
  }
  .metrics button:nth-child(9) {
    grid-column: span 2;
    flex-direction: row;
    align-items: center;
    justify-content: space-between;
  }
  .ov .btn {
    min-height: 40px;
  }
  .bars .baseline {
    position: absolute;
    left: 0;
    right: 0;
    border-top: 1px solid #738396;
  }
  .bars .pair i.negative {
    background: #be5d2f;
    border-radius: 0 0 4px 4px;
  }
  .bars .pair i.negative:first-child {
    background: #e0b6a2;
  }
  .bars {
    position: relative;
    margin-left: 3px;
    margin-right: 3px;
  }
}
</style>
