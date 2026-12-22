<script setup lang="ts">
import { computed, ref, watch, onBeforeUnmount, nextTick } from "vue";
import {
  Maximize,
  Minimize,
  ArrowLeft,
  RefreshCw,
  ChevronLeft,
  ChevronRight,
  Pause,
  Play,
  Radio,
  X,
  CirclePause,
  TriangleAlert,
  Clock3,
  ArrowUpRight,
} from "lucide-vue-next";
import { date, fmt, type Row } from "./api";
import { useProductionBoard } from "./useProductionBoard";
const props = defineProps<{
  factory?: string;
  demo: boolean;
  clock?: string;
  offline: boolean;
  warnings?: Row;
  canHandle: boolean;
  canAndon: boolean;
  exitOnly: boolean;
}>();
const emit = defineEmits(["exit", "retry", "handle", "logout", "andon"]);
const { data, lines, time, stale, error, loading, schedule } =
  useProductionBoard(props);
const wall = ref<HTMLElement>(),
  modal = ref<HTMLDialogElement>(),
  full = ref(false);
const detail = ref<number>(),
  mode = ref("产线看板"),
  scope = ref("全部"),
  page = ref(0),
  auto = ref(false);
const selected = computed(() => lines.value.find((l) => l.id === detail.value));
const sum = (k: string) => lines.value.reduce((n, l) => n + l[k], 0);
const stopped = computed(() => lines.value.filter((l) => l.stop));
const running = computed(() => lines.value.filter((l) => l.batch && !l.stop));
const issues = computed(() =>
  lines.value
    .filter((l) => l.priority < 5)
    .sort(
      (a, b) =>
        a.priority - b.priority || a.remaining - b.remaining || a.id - b.id,
    ),
);
const pending = computed(
  () => stopped.value.filter((l) => l.stop.pending).length,
);
const late = computed(
  () => stopped.value.filter((l) => l.remaining <= 0).length,
);
const modes = computed(() => [
  "产线看板",
  "指挥队列",
  "产量排名",
  ...(data.value?.efficiencyVisible ? ["设备效率"] : []),
]);
const relevant = computed(() =>
  mode.value === "指挥队列"
    ? issues.value
    : scope.value === "停线"
      ? stopped.value
      : scope.value === "异常"
        ? issues.value
        : scope.value === "在产"
          ? running.value
          : lines.value,
);
const ranked = computed(() =>
  [...relevant.value].sort((a, b) => b.confirmed - a.confirmed || a.id - b.id),
);
const ceiling = computed(() =>
  Math.max(1, ...ranked.value.map((l) => Math.max(l.plan, l.confirmed))),
);
const pages = computed(() =>
  Math.max(1, Math.ceil(relevant.value.length / 15)),
);
const shown = computed(() =>
  relevant.value.slice(page.value * 15, page.value * 15 + 15),
);
const bars = computed(() => {
  if (!data.value) return [];
  const start = Date.parse(data.value.starts);
  const count = Math.min(
    36,
    Math.floor((Date.parse(data.value.now) - start) / 3600000) + 1,
  );
  const qty = Array.from({ length: count }, (_, i) =>
    lines.value.reduce((n, l) => n + (l.hours[i] || 0), 0),
  );
  const max = Math.max(1, ...qty);
  return qty.map((value, i) => ({
    value,
    height: Math.max(4, (value * 100) / max),
    slot: i,
    hour: date(new Date(start + i * 3600000).toISOString()).slice(-5),
  }));
});
const pad = (n: number) => String(n).padStart(2, "0");
function duration(ms: number) {
  const s = Math.floor(Math.abs(ms) / 1000);
  return (
    pad(Math.floor(s / 3600)) +
    ":" +
    pad(Math.floor(s / 60) % 60) +
    ":" +
    pad(s % 60)
  );
}
const deadline = (l: Row) =>
  stale.value
    ? "倒计时暂停"
    : (l.remaining <= 0 ? "超时 " : "剩余 ") + duration(l.remaining);
const efficiency = (l: Row) =>
  l.efficiency?.percent == null ? "—" : fmt(l.efficiency.percent) + "%";
const canFull = document.fullscreenEnabled;
const fullError = ref("");
function changed() {
  full.value = document.fullscreenElement === wall.value;
}
async function toggle() {
  try {
    fullError.value = "";
    if (full.value) await document.exitFullscreen();
    else await wall.value?.requestFullscreen();
  } catch {
    fullError.value = "浏览器未允许全屏";
  }
}
const views = () =>
  modes.value.filter((m) => m !== "指挥队列" || issues.value.length);
function rotate() {
  if (!auto.value || document.hidden || detail.value || stale.value) return;
  if (mode.value === "产线看板" && page.value + 1 < pages.value) {
    page.value++;
    return;
  }
  const options = views();
  mode.value = options[(options.indexOf(mode.value) + 1) % options.length];
}
let rotation = 0;
watch(auto, (on) => {
  clearInterval(rotation);
  if (on) rotation = window.setInterval(rotate, 15000);
});
watch(mode, () => {
  if (wall.value) wall.value.scrollTop = 0;
});
document.addEventListener("fullscreenchange", changed);
onBeforeUnmount(() => {
  clearInterval(rotation);
  document.removeEventListener("fullscreenchange", changed);
});
watch([scope, mode], () => {
  page.value = 0;
});
watch(pages, (v) => {
  page.value = Math.min(page.value, v - 1);
});
watch(modes, (v) => {
  if (!v.includes(mode.value)) mode.value = v[0];
});
watch(selected, (v) => {
  if (!v) modal.value?.close();
});
function view(name: string) {
  auto.value = false;
  mode.value = name;
  scope.value = "全部";
  page.value = 0;
}
async function show(id: number) {
  detail.value = id;
  await nextTick();
  modal.value?.showModal();
}
async function openAndon() {
  const line = selected.value?.id;
  if (!line || stale.value || !props.canAndon) return;
  auto.value = false;
  if (full.value) await toggle();
  modal.value?.close();
  emit("andon", line);
}
async function handle() {
  const l = selected.value;
  if (!l || stale.value || !props.canHandle) return;
  auto.value = false;
  if (full.value) await toggle();
  modal.value?.close();
  emit("handle", l.stop?.id || 0, l.id);
}
</script>
<template>
  <div class="wall" ref="wall">
    <div class="wb-head">
      <div class="wb-title">
        <img src="/logo.svg" width="35" alt="" />
        <div>
          <h1>现场指挥中心</h1>
          <small
            >{{ factory || "禾谷食品一厂" }} {{ demo ? " · 演示" : "" }}</small
          >
        </div>
      </div>
      <div class="wb-time" v-if="data">
        <b>{{ data.day }} · {{ data.shift }}</b
        ><small
          >生产日 {{ date(data.starts).slice(-5) }} — 次日
          {{ date(data.ends).slice(-5) }}</small
        >
      </div>
      <div class="wb-tools">
        <span class="wb-live" :class="{ wbRed: stale }"
          ><Radio :size="16" /><span>{{
            stale ? "数据未更新" : data ? "实时更新" : "连接中"
          }}</span></span
        >
        <small v-if="data"
          >{{ date(data.now).slice(-5) }}:{{
            pad(new Date(data.now).getSeconds())
          }}</small
        >
        <button
          aria-label="刷新大屏"
          :disabled="loading"
          @click="
            schedule(true);
            emit('retry');
          "
        >
          <RefreshCw :size="16" />
        </button>
        <button v-if="canFull" aria-label="切换全屏" @click="toggle">
          <component :is="full ? Minimize : Maximize" :size="16" />
        </button>
        <button v-if="exitOnly" :disabled="offline" @click="emit('logout')">
          退出登录
        </button>
        <button v-else @click="emit('exit')">
          <ArrowLeft :size="15" />返回总览
        </button>
      </div>
    </div>
    <div class="wb-fail" v-if="stale || fullError" role="alert">
      {{ fullError || error || "未收到新快照" }} ·
      {{ stale ? "画面内容可能过期，请联网核对" : "可继续使用窗口模式" }}
    </div>
    <template v-if="data">
      <section class="wb-stats">
        <div>
          <small>生产中 / 总线数</small
          ><strong
            >{{ running.length }} <span>/ {{ lines.length }}</span></strong
          >
        </div>
        <div>
          <small>当日确认 / 计划 · 箱</small
          ><strong
            >{{ fmt(sum("confirmed")) }}
            <span>/ {{ fmt(sum("plan")) }}</span></strong
          >
        </div>
        <div>
          <small>{{ data.shift }}产量 / 待确认 · 箱</small
          ><strong
            >{{ fmt(sum("current")) }}
            <span>/ {{ fmt(sum("pending")) }}</span></strong
          >
        </div>
        <button
          class="wb-stop"
          :class="{ wbRed: stopped.length }"
          @click="view('指挥队列')"
        >
          <small>停线 / 待批 / 超时</small
          ><strong
            >{{ stopped.length }}
            <span>/ {{ pending }} / {{ stale ? "—" : late }}</span
            ><ArrowUpRight :size="18"
          /></strong>
        </button>
        <div class="wb-trend">
          <small>每小时确认 · 箱</small>
          <div>
            <i
              v-for="b in bars"
              :key="b.slot"
              :title="b.hour + ' 起 · ' + fmt(b.value) + ' 箱'"
              :style="{ height: b.height + '%' }"
            ></i>
          </div>
        </div>
      </section>
      <div class="wb-bar">
        <div class="wb-tabs">
          <button
            v-for="m in modes"
            :key="m"
            :aria-pressed="mode === m"
            @click="view(m)"
          >
            {{ m }}<span v-if="m === '指挥队列'">{{ issues.length }}</span>
          </button>
        </div>
        <div class="wb-tools">
          <template v-if="mode !== '指挥队列'">
            <button
              v-for="s in ['全部', '在产', '停线', '异常']"
              :aria-pressed="scope === s"
              @click="
                auto = false;
                scope = s;
              "
            >
              {{ s }}
            </button>
          </template>
          <template v-if="mode === '产线看板' && pages > 1"
            ><button aria-label="上一页" :disabled="!page" @click="page--">
              <ChevronLeft :size="16" /></button
            >{{ page + 1 }}/{{ pages
            }}<button
              aria-label="下一页"
              :disabled="page + 1 >= pages"
              @click="page++"
            >
              <ChevronRight :size="16" /></button
          ></template>
          <button
            class="rotate"
            :aria-pressed="auto"
            @click="
              auto = !auto;
              scope = '全部';
            "
          >
            <component :is="auto ? Pause : Play" :size="14" />{{
              auto ? "暂停轮播" : "轮播"
            }}
          </button>
        </div>
      </div>
      <div v-if="!relevant.length" class="wb-empty">
        {{
          mode === "指挥队列"
            ? "暂无异常或待处理提醒"
            : "当前没有符合条件的产线"
        }}
      </div>
      <section v-else-if="mode === '产线看板'" class="wb-grid">
        <article
          v-for="l in shown"
          :key="l.id"
          :data-line="l.id"
          :class="{
            running: l.batch && !l.stop,
            halted: l.stop,
            urgent: l.priority === 0,
          }"
          tabindex="0"
          role="button"
          @click="show(l.id)"
          @keydown.enter="show(l.id)"
          @keydown.space.prevent="show(l.id)"
        >
          <div class="wb-between">
            <b>{{ l.name }}</b
            ><span class="wb-state">{{ l.status }}</span>
          </div>
          <div class="wb-product">
            {{ l.product || "暂无在产工单" }} <small>{{ l.batch }}</small>
          </div>
          <div class="wb-between wb-output">
            <b
              >{{ fmt(l.confirmed) }} <small>/ {{ fmt(l.plan) }} 箱</small></b
            ><span>{{ l.progress == null ? "—" : l.progress + "%" }}</span>
          </div>
          <div class="wb-track">
            <i :style="{ width: Math.min(100, l.progress || 0) + '%' }"></i>
          </div>
          <div class="wb-between wb-caption">
            <span>当班 {{ fmt(l.current) }}</span
            ><span>{{
              data.efficiencyVisible
                ? "OEE " + efficiency(l)
                : "待确认 " + fmt(l.pending)
            }}</span>
          </div>
          <div
            class="wb-alert"
            :class="{
              wbRed: l.stop || l.andon?.late,
              amber: !l.stop && !l.andon?.late && l.alerts.length,
            }"
          >
            <template v-if="l.stop"
              ><CirclePause :size="14" />{{ l.stop.cause }} ·
              {{ deadline(l) }}</template
            >
            <template v-else-if="l.alerts.length"
              ><TriangleAlert :size="14" />{{ l.alerts[0]
              }}{{
                l.alerts.length > 1 ? " +" + (l.alerts.length - 1) : ""
              }}</template
            >
            <template v-else>{{
              l.batch ? "暂无异常" : l.plan ? "等待开工" : "暂无排产"
            }}</template>
          </div>
        </article>
      </section>
      <section v-else-if="mode === '产量排名'" class="rank wb-list">
        <button v-for="(l, i) in ranked" :key="l.id" @click="show(l.id)">
          <small>{{ pad(i + 1) }}</small
          ><b>{{ l.name }}</b>
          <div class="wb-track">
            <i :style="{ width: (100 * l.confirmed) / ceiling + '%' }" /><em
              v-if="l.plan"
              :style="{ left: (100 * l.plan) / ceiling + '%' }"
            />
          </div>
          <strong>{{ fmt(l.confirmed) }}</strong
          ><small>{{ l.progress == null ? "—" : l.progress + "%" }}</small>
        </button>
      </section>
      <section v-else-if="mode === '指挥队列'" class="wb-list wb-queue">
        <button
          v-for="l in relevant"
          :key="l.id"
          :data-line="l.id"
          @click="show(l.id)"
        >
          <b>{{ l.name }}</b
          ><span :class="l.stop || l.andon?.late ? 'wbRed' : 'amber'">{{
            l.stop
              ? l.status
              : l.andon
                ? "安灯呼叫"
                : l.risks.length
                  ? "风险待核查"
                  : "生产提醒"
          }}</span>
          <span
            >{{ l.stop ? "#" + l.stop.id + " · " + l.stop.cause + "　" : ""
            }}{{ l.alerts.join("、") || "待现场确认" }}</span
          >
          <span :class="{ wbRed: l.priority === 0 }">{{
            l.stop ? deadline(l) : l.batch || "—"
          }}</span
          ><ChevronRight :size="16" />
        </button>
      </section>
      <section v-else class="wb-list wb-oee">
        <button v-for="l in relevant" :key="l.id" @click="show(l.id)">
          <b>{{ l.name }}</b
          ><span>{{
            l.efficiency
              ? l.efficiency.day + " " + l.efficiency.shift
              : "暂无已结班次数据"
          }}</span>
          <span>{{ l.efficiency ? l.efficiency.samples + " 台" : "" }}</span>
          <div class="wb-track">
            <i
              :style="{
                width: Math.min(100, l.efficiency?.percent || 0) + '%',
              }"
            />
          </div>
          <strong :class="{ amber: l.efficiency?.abnormal }"
            >{{ efficiency(l)
            }}{{ l.efficiency?.abnormal ? " · 待核查" : "" }}</strong
          >
        </button>
      </section>
      <div class="wb-foot">
        <span>{{
          mode === "产量排名"
            ? "当日确认产量 · 竖线表示计划"
            : mode === "指挥队列"
              ? "按超时、待批、停线、风险、提醒排序"
              : "计划按工单日期 · 产量按报工时间"
        }}</span>
        <span v-if="warnings"
          >临期 / 过期 {{ warnings.soon }} / {{ warnings.expired }} 批</span
        ><span v-if="data.efficiencyVisible"
          >OEE 取近 7 个生产日最近已登记的完整班次 · — 表示无有效数据</span
        >
      </div>
    </template>
    <dialog
      class="wb-dialog"
      ref="modal"
      aria-label="产线详情"
      @close="detail = undefined"
      @click.self="modal?.close()"
    >
      <section v-if="selected">
        <div class="wb-between">
          <h2>{{ selected.name }} · {{ selected.status }}</h2>
          <button aria-label="关闭详情" @click="modal?.close()">
            <X :size="20" />
          </button>
        </div>
        <div v-if="stale" class="wb-fail">数据未更新，请联网核对</div>
        <div v-if="selected.stop" class="wb-danger">
          <div class="wb-between">
            <b>#{{ selected.stop.id }} · {{ selected.stop.cause }}停线</b
            ><b>{{ deadline(selected) }}</b>
          </div>
          <span
            >停线 {{ date(selected.stop.opened) }}　限时至
            {{ date(selected.stop.due) }}</span
          >
        </div>
        <h3>{{ selected.product || "暂无在产工单" }}</h3>
        <small
          >工单 {{ selected.wo || "—" }}　批次
          {{ selected.batch || "—" }}</small
        >
        <div class="wb-pairs">
          <div
            v-for="[k, v] in [
              [
                '计划 / 确认',
                fmt(selected.plan) + ' / ' + fmt(selected.confirmed),
              ],
              ['白班 / 夜班', fmt(selected.day) + ' / ' + fmt(selected.night)],
              ['待确认', fmt(selected.pending) + ' 箱'],
              [
                '在产出成率',
                selected.yield == null ? '—' : fmt(selected.yield) + '%',
              ],
            ]"
          >
            <small>{{ k }}</small
            ><b>{{ v }}</b>
          </div>
        </div>
        <div v-if="data?.efficiencyVisible">
          OEE　{{ efficiency(selected) }}
          <small v-if="selected.efficiency"
            >{{ selected.efficiency.day }} {{ selected.efficiency.shift }} ·
            {{ selected.efficiency.samples }} 台
            {{ selected.efficiency.abnormal ? "· 待核查" : "" }}</small
          >
        </div>
        <h3>现场风险与提醒</h3>
        <div class="amber" v-for="a in selected.alerts">
          <TriangleAlert :size="15" /> {{ a }}
        </div>
        <small v-if="!selected.alerts.length"
          >无未结风险或提醒，仍需现场核实</small
        >
        <button
          class="wb-action"
          v-if="canAndon && selected.andon"
          :disabled="stale"
          @click="openAndon"
        >
          进入安灯协同 · {{ selected.andon.total }} 单<ArrowUpRight
            :size="16"
          />
        </button>
        <button
          class="wb-action"
          v-if="canHandle"
          :disabled="stale"
          @click="handle"
        >
          <Clock3 :size="16" />进入停线与复产<ArrowUpRight :size="16" />
        </button>
      </section>
    </dialog>
  </div>
</template>
<style scoped>
.wall {
  --mint: #49e2bf;
  --sub: #93afc4;
  --edge: #243f54;
  --panel: #102639;
  position: fixed;
  inset: 0;
  z-index: 300;
  background: #071725;
  color: #edf7ff;
  font:
    clamp(13px, 1vw, 19px) / 1.35 -apple-system,
    BlinkMacSystemFont,
    "PingFang SC",
    "Microsoft YaHei",
    sans-serif;
  font-variant-numeric: tabular-nums;
  display: flex;
  flex-direction: column;
  gap: 1.25vh;
  padding: 1.65vh 1.45vw;
  overflow: auto;
  text-align: left;
  color-scheme: dark;
}
.wall small,
.wb-caption,
.wb-foot,
.wb-product {
  color: var(--sub);
  font-size: 0.92em;
}
.wall h1,
.wall h2,
.wall h3 {
  color: inherit;
  line-height: 1.35;
  margin: 0;
}
.wall h1 {
  font-size: 1.42em;
  letter-spacing: 0.05em;
}
.wall button {
  color: inherit;
  min-width: 0;
  min-height: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  font: inherit;
  cursor: pointer;
  white-space: nowrap;
}
.wall button:disabled {
  cursor: default;
}
.wb-head,
.wb-between,
.wb-bar,
.wb-foot,
.wb-title,
.wb-tools,
.wb-live,
.wb-tabs,
.wb-alert {
  display: flex;
  align-items: center;
  gap: 0.55em;
}
.wb-head,
.wb-between,
.wb-bar,
.wb-foot {
  justify-content: space-between;
}
.wb-title {
  gap: 12px;
}
.wb-title img {
  width: 2.8em;
}
.wb-time {
  margin-right: auto;
  margin-left: 2vw;
  padding-left: 2vw;
  border-left: 1px solid var(--edge);
}
.wb-time b,
.wb-time small {
  display: block;
}
.wb-tools,
.wb-live {
  color: var(--sub);
}
.wb-live {
  color: var(--mint);
}
.wall .wbRed {
  background-color: transparent;
  color: #ff9085;
}
.wall .amber {
  color: #ffbf69;
}
.wb-tools button,
.wb-tabs button,
.wb-dialog button {
  background: #112c40;
  color: #b9cfde;
  border-radius: 6px;
  padding: 0.46em 0.8em;
  min-height: 2.2em;
}
.wb-tools button[aria-pressed="true"],
.wb-tools button:hover,
.wb-tabs button:hover {
  background: #20506a;
  color: #e4f9ff;
}
.wb-tools .rotate {
  margin-left: 8px;
}
.wb-stats {
  display: grid;
  grid-template-columns: 1fr 1.6fr 1.5fr 1.2fr 1.5fr;
  background: linear-gradient(100deg, #103648, #10263a 58%);
  border: 1px solid #224558;
  border-radius: 10px;
  padding: 1.4vh 0;
}
.wb-stats > div,
.wall .wb-stop {
  padding: 0 1.35vw;
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  justify-content: space-between;
  gap: 0.35vh;
  min-width: 0;
}
.wb-stats > * + * {
  border-left: 1px solid #285065;
}
.wb-stats strong {
  font-size: clamp(20px, 1.8vw, 34px);
  line-height: 1.25;
  white-space: nowrap;
}
.wb-stats strong span {
  font-size: 0.7em;
  color: #b7cddc;
}
.wb-stop.wbRed strong span,
.wb-stop.wbRed small {
  color: inherit;
}
.wb-stop:hover strong {
  text-decoration: underline;
}
.wb-stop svg {
  margin-left: 7px;
}
.wb-trend div {
  height: 2.15em;
  display: flex;
  align-items: end;
  gap: 4px;
  width: 100%;
}
.wb-trend i {
  flex: 1;
  max-width: 12%;
  background: #32bfa8;
  border-radius: 2px;
  min-height: 2px;
}
.wb-trend i:last-child {
  background: #9cead7;
}
.wb-tabs button {
  background: none;
  padding: 0.48em 1em;
  font-weight: 600;
}
.wb-tabs button[aria-pressed="true"] {
  background: #12695f;
  color: #fff;
}
.wb-tabs span {
  border-radius: 5px;
  padding: 0 6px;
  background: #254353;
  color: #ffcd87;
}
.wb-grid {
  flex: 1;
  display: grid;
  grid-template-columns: repeat(5, minmax(0, 1fr));
  grid-template-rows: repeat(3, minmax(0, 1fr));
  gap: 1.15vh 0.8vw;
  min-height: 430px;
}
.wall article {
  margin: 0;
  border: 1px solid var(--edge);
  border-radius: 9px;
  background: #0e2132;
  color: #acbfd0;
  padding: 1.1vh 1vw;
  cursor: pointer;
  display: flex;
  flex-direction: column;
  justify-content: space-between;
  gap: 2px;
  min-width: 0;
}
.wall article.running {
  background: #112d3e;
  border-color: #245263;
  color: #eefaff;
}
.wall article.halted {
  background: #342932;
  border-color: #ac5a55;
  color: #ffede9;
}
.wall article.urgent {
  border-color: #ff8878;
  box-shadow: inset 3px 0 #ff8878;
}
.wall article:hover,
.wall article:focus-visible {
  border-color: var(--mint);
  outline: 1px solid var(--mint);
}
.wb-between b {
  font-size: 1.15em;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.wb-state {
  padding: 0.18em 0.55em;
  border-radius: 5px;
  color: #a7bbcd;
  background: #203648;
  font-size: 0.88em;
  white-space: nowrap;
}
.running .wb-state {
  color: var(--mint);
  background: #124744;
}
.halted .wb-state {
  color: #ffb5ac;
  background: #6f3237;
}
.wb-product,
.wb-alert {
  white-space: nowrap;
  text-overflow: ellipsis;
  overflow: hidden;
}
.wb-output b {
  font-size: 1.48em;
}
.wb-output small {
  font-weight: 400;
  font-size: 0.64em;
}
.wb-output span {
  font-weight: 600;
}
.running .wb-output span,
.wb-list strong {
  color: var(--mint);
}
.wb-track {
  width: 100%;
  height: clamp(4px, 0.56vh, 9px);
  background: #253f51;
  border-radius: 5px;
  position: relative;
}
.wb-track i {
  height: 100%;
  display: block;
  border-radius: inherit;
  background: linear-gradient(90deg, #159f93, #52e4bf);
}
.halted .wb-track i {
  background: #ea8275;
}
.wb-alert {
  min-height: 1.36em;
  font-size: 0.92em;
  color: #83aaba;
}
.wb-foot {
  font-size: 0.83em;
  flex-wrap: wrap;
}
.wb-list {
  min-height: 220px;
  overflow: auto;
  flex: 1;
  display: flex;
  flex-direction: column;
  gap: 3px;
}
.wall .wb-list button {
  display: grid;
  text-align: left;
  grid-template-columns: 8% 14% 1fr 16% 3%;
  gap: 1%;
  padding: 0 1.5%;
  background: var(--panel);
  border-radius: 6px;
  min-height: 2.3em;
  flex: 1;
  max-height: 5em;
}
.wall .wb-list button:hover {
  background: #1c3c54;
}
.wb-list button > * {
  overflow: hidden;
  text-overflow: ellipsis;
}
.wall .rank button {
  grid-template-columns: 4% 10% 1fr 12% 8%;
}
.wall .wb-oee button {
  grid-template-columns: 10% 21% 8% 1fr 18%;
}
.wb-list .wb-track {
  overflow: visible;
  height: 0.64em;
}
.wb-track em {
  position: absolute;
  top: -25%;
  height: 150%;
  border-left: 2px solid #deefff;
}
.wb-list strong,
.rank button small:last-child {
  text-align: right;
}
.wb-empty {
  margin: auto;
  color: var(--sub);
}
.wb-dialog {
  color: #ecf8ff;
  padding: 0;
  border: 1px solid #365c74;
  border-radius: 14px;
  background: #10293d;
  width: min(94vw, 510px);
  max-height: 92dvh;
  margin: auto;
  overflow: auto;
}
.wb-dialog::backdrop {
  background: #020c18cf;
}
.wb-dialog section {
  display: grid;
  padding: 24px;
  gap: 14px;
}
.wb-dialog h3 {
  font-size: 1.1em;
}
.wb-pairs {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 1px;
  background: var(--edge);
  border-radius: 8px;
  overflow: hidden;
}
.wb-pairs div {
  padding: 12px;
  background: #0a1d2c;
}
.wb-pairs b {
  display: block;
  font-size: 1.3em;
  margin-top: 3px;
}
.wb-dialog .wb-action {
  background: #137765;
  color: white;
  padding: 11px;
}
.wb-danger,
.wb-fail {
  padding: 12px;
  background: #472b34;
  color: #ffb2a6;
  border-radius: 8px;
}
.wb-danger span {
  display: block;
  margin-top: 8px;
  font-size: 0.93em;
}
@media (max-width: 1160px), (max-height: 720px) {
  .wall {
    font-size: 13px;
  }
  .wb-grid {
    flex: none;
    grid-template-columns: repeat(3, minmax(0, 1fr));
    grid-template-rows: none;
    grid-auto-rows: 165px;
  }
  .wb-stats {
    grid-template-columns: 1fr 1.45fr 1.4fr 1fr;
  }
  .wb-stats .wb-trend {
    display: none;
  }
  .wb-head,
  .wb-bar,
  .wb-tools {
    flex-wrap: wrap;
  }
  .wall article {
    padding: 10px 12px;
  }
  .wb-list {
    flex: none;
    overflow: visible;
  }
  .wall .wb-list button {
    min-height: 42px;
  }
}
@media (max-width: 780px) {
  .wall {
    padding: 12px;
    gap: 12px;
  }
  .wb-grid {
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 8px;
  }
  .wb-time {
    margin: 0;
  }
  .wb-stats {
    grid-template-columns: 1fr 1.2fr;
    gap: 14px 0;
    padding: 12px 0;
  }
  .wb-stats > div,
  .wall .wb-stop {
    padding: 0 12px;
  }
  .wb-stats > :nth-child(3) {
    border: 0;
  }
  .wb-tabs,
  .wb-tools {
    gap: 4px;
  }
  .wb-tabs button,
  .wb-tools button {
    padding: 6px 7px;
  }
  .wb-tools .rotate {
    margin-left: 0;
  }
  .wall article {
    padding: 9px;
  }
  .wall .wb-list button {
    padding: 10px;
    min-height: 55px;
  }
  .wall .wb-queue button,
  .wall .wb-oee button {
    grid-template-columns: 1fr 1.8fr 1.1fr;
    gap: 6px;
    max-height: none;
  }
  .wb-queue button span:nth-child(3) {
    grid-row: 2;
    grid-column: 1/-1;
    white-space: normal;
  }
  .wb-queue svg {
    display: none;
  }
  .wb-oee .wb-track {
    grid-column: 1/3;
  }
  .wall .rank button {
    grid-template-columns: 7% 20% 1fr 18% 14%;
  }
  .wb-tools button {
    min-height: 32px;
  }
  .wb-foot {
    gap: 6px;
  }
  .wb-dialog section {
    padding: 15px;
  }
}
@media (max-width: 380px) {
  .wb-grid {
    grid-template-columns: 1fr;
  }
  .wb-tabs {
    flex-wrap: wrap;
  }
  .wb-stats strong {
    font-size: 17px;
  }
}
</style>
