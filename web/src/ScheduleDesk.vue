<script setup lang="ts">
import { computed, ref, watch, onBeforeUnmount } from "vue";
import {
  RefreshCw,
  CalendarClock,
  Settings2,
  Check,
  ArrowRight,
} from "lucide-vue-next";
import { request, date, fmt, terminal, type Row } from "./api";
const fields = [
  ["speed", "箱数 / 小时", 1, 100000],
  ["required", "最低人数", 1, 10000],
  ["people", "默认出勤", 0, 10000],
  ["setup", "换线分钟", 0, 720],
  ["clean", "清洗分钟", 1, 720],
] as const;
const props = defineProps<{ session: Row; offline: boolean; device: string }>();
const emit = defineEmits(["toast", "reload"]);
const may = (k: string) =>
  !props.offline &&
  (props.session.can
    ? props.session.can(k)
    : ["admin", "leader"].includes(props.session.roleKey));
const model = ref<Row>({}),
  history = ref<Row>(),
  menu = ref("模拟排程"),
  days = ref(7),
  urgent = ref(""),
  choice = ref(0),
  focus = ref(""),
  error = ref(""),
  loading = ref(false),
  selected = ref("");
const form = ref<Row>({}),
  dialog = ref<HTMLDialogElement>(),
  op = ref(""),
  note = ref(""),
  failure = ref(""),
  accept = ref(false),
  saving = ref(false),
  retry = ref<Row>();
const time = (m: number) =>
  [Math.floor(m / 60), m % 60].map((n) => String(n).padStart(2, "0")).join(":");
const minute = (v: string) =>
  Number(v.split(":")[0]) * 60 + Number(v.split(":")[1]);
const lineName = (n: number) =>
  model.value.lists?.lines.find((x: Row) => x.id === n)?.name || n + " 号线";
const profile = (n: number) =>
  model.value.profiles.find((x: Row) => x.line === n);
const reason = (n: number) =>
  model.value.blocks.find((x: Row) => x.line === n)?.reason;
const plan = computed<Row | undefined>(
  () => history.value?.plan || model.value.plans?.[choice.value],
);
const inserts = computed(() => history.value?.urgent ?? urgent.value);
const dates = computed<string[]>(() => [
  ...new Set<string>(plan.value?.slots.map((x: Row) => x.day) ?? []),
]);
const slots = computed<Row[]>(
  () => plan.value?.slots.filter((s: Row) => s.day === focus.value) ?? [],
);
const tracks = computed(() =>
  Array.from(new Set(slots.value.map((s) => s.line))).map((line) => ({
    line,
    tasks: slots.value.filter((s) => s.line === line),
  })),
);
const first = computed(
  () =>
    Math.floor(Math.min(...slots.value.map((s) => s.start), 1440) / 60) * 60,
);
const width = computed(() =>
  Math.max(
    240,
    Math.ceil(Math.max(0, ...slots.value.map((s) => s.end)) / 60) * 60 -
      first.value,
  ),
);
const pct = (m: number) => (m * 100) / width.value + "%";
function reset() {
  focus.value = dates.value[0] || "";
  selected.value = "";
}
let seq = 0;
async function load(rev = 0) {
  const id = ++seq;
  error.value = "";
  loading.value = true;
  if (props.offline) {
    model.value = {};
    history.value = undefined;
    dialog.value?.close();
    loading.value = false;
    return;
  }
  try {
    const data = await request(
      "aps?" +
        new URLSearchParams({
          days: String(days.value),
          urgent: urgent.value,
          revision: String(rev),
        }),
    );
    if (seq !== id) return;
    if (rev) {
      history.value = data;
      menu.value = "模拟排程";
    } else {
      history.value = undefined;
      model.value = data;
      choice.value = 0;
    }
    reset();
  } catch (e: any) {
    if (id === seq) {
      error.value = e.message;
      model.value = {};
      history.value = undefined;
    }
  } finally {
    if (id === seq) loading.value = false;
  }
}
function refresh() {
  urgent.value = "";
  load();
}
watch(() => props.offline, refresh, { immediate: true });
onBeforeUnmount(() => seq++);
function edit(line = 0) {
  op.value = line ? "apsLine" : "apsPublish";
  note.value = "";
  accept.value = false;
  failure.value = "";
  retry.value = undefined;
  if (line) {
    const p = profile(line);
    form.value = p
      ? JSON.parse(JSON.stringify(p))
      : {
          line,
          enabled: true,
          revision: 0,
          products: [],
          machine: "",
          start: 480,
          end: 1020,
          speed: 60,
          required: 3,
          people: 3,
          setup: 15,
          clean: 45,
          calendar: [],
        };
    form.value.requiredStations ??= [];
    form.value.useRoster ??= false;
    form.value.from = time(form.value.start);
    form.value.to = time(form.value.end === 1440 ? 0 : form.value.end);
  }
  dialog.value?.showModal();
}
async function submit() {
  if (saving.value || !may(op.value)) return;
  const { from, to, ...fields } = form.value;
  const payload = retry.value || {
    device: props.device,
    terminal,
    id: crypto.randomUUID(),
    note: note.value.trim(),
    ...(op.value === "apsLine"
      ? {
          ...fields,
          start: minute(from),
          end: to === "00:00" ? 1440 : minute(to),
        }
      : {
          days: days.value,
          urgent: urgent.value,
          strategy: plan.value!.strategy,
          token: model.value.token,
          acceptWaiting: accept.value,
        }),
  };
  saving.value = true;
  try {
    const x = await request("actions/" + op.value, payload);
    if (x.id !== payload.id || !x.ok) throw Error("回执异常，请重试");
    dialog.value?.close();
    emit(
      "toast",
      op.value === "apsLine"
        ? "已保存产线资源"
        : "排程 V" + x.revision + " 已发布 · " + x.count + " 单",
    );
    const published = op.value === "apsPublish";
    if (published) menu.value = "发布记录";
    urgent.value = "";
    await load();
    emit("reload");
  } catch (e: any) {
    if (!e.status || e.status >= 500) retry.value = payload;
    failure.value = e.message;
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <section class="fin aps">
    <div class="spreadline">
      <div>
        <h1>精细排程</h1>
        <p>按可用物料、设备节拍和班组出勤安排待开工工单。</p>
      </div>
      <div class="inlineops">
        <button class="btn" :disabled="offline || loading" @click="refresh">
          <RefreshCw :size="15" />重新模拟
        </button>
        <button
          class="primary"
          v-if="may('apsPublish') && menu === '模拟排程' && !history"
          :disabled="!plan?.slots.length || loading"
          @click="edit()"
        >
          <Check :size="16" />发布排程
        </button>
      </div>
    </div>
    <p class="warn" v-if="offline">请联网后查看最新计划。</p>
    <p role="alert" class="warn" v-if="error">{{ error }}</p>
    <template v-if="model.lists">
      <div class="switcher">
        <button
          v-for="m in ['模拟排程', '产线资源', '发布记录']"
          :class="{ chosen: m === menu }"
          @click="
            menu = m;
            history = undefined;
            reset();
          "
          :disabled="loading"
        >
          {{ m === "模拟排程" && history ? "方案回看" : m }}
        </button>
      </div>
      <template v-if="menu === '产线资源'">
        <p>
          启用后，本线待开工单可移至其他适用产线。设备停机、未结维修和在制任务会占用整条线。每日箱数上限沿用生产计划。
        </p>
        <div class="resources">
          <article v-for="l in model.lists.lines" :key="l.id">
            <div class="spreadline">
              <h2>{{ l.name }}</h2>
              <button
                class="btn"
                v-if="may('apsLine')"
                :disabled="loading"
                @click="edit(l.id)"
              >
                <Settings2 :size="15" />配置资源
              </button>
            </div>
            <template v-if="profile(l.id)">
              <p>
                <strong :class="{ warn: reason(l.id) }">{{
                  reason(l.id) || "已启用"
                }}</strong>
                · {{ profile(l.id).machine || "人工线" }} ·
                {{ profile(l.id).speed }} 箱/小时
              </p>
              <p>
                {{ time(profile(l.id).start) }} –
                {{ time(profile(l.id).end) }}　出勤 {{ profile(l.id).people }} /
                需 {{ profile(l.id).required }} 人
              </p>
              <p>
                换线 {{ profile(l.id).setup }} 分 · 清洗
                {{ profile(l.id).clean }} 分 · 出勤例外
                {{ profile(l.id).calendar.length }} 天
              </p>
              <p v-if="profile(l.id).useRoster">按实名排班 · 有效人数按日排列　{{ profile(l.id).staffing?.map((s:Row)=>s.people).join(' / ') }}</p>
              <p>{{ profile(l.id).products.join("、") }}</p>
            </template>
            <p v-else>
              {{
                model.busy.includes(l.id) ? "生产中 · " : ""
              }}尚未配置，未参与排程
            </p>
          </article>
        </div>
      </template>
      <template v-else-if="menu === '发布记录'">
        <p>最近 30 次发布，回看时标记工单状态、排期或配方版本的后续变化。</p>
        <article class="spreadline" v-for="r in model.lists.history">
          <div>
            <b>V{{ r.revision }}　{{ r.strategy }} · {{ r.total }} 单</b>
            <p>
              {{ date(r.published) }}　{{ r.actor }}　{{
                r.urgent ? "优先 " + r.urgent : ""
              }}
            </p>
          </div>
          <button class="btn" @click="load(r.revision)" :disabled="loading">
            回看方案
          </button>
        </article>
        <div v-if="!model.revision" class="blank">还没有正式发布的排程。</div>
      </template>
      <template v-else-if="!loading">
        <article v-if="history">
          <div class="spreadline">
            <h2>
              已发布 V{{ history.revision }} · {{ history.plan.strategy }}
            </h2>
            <button class="btn" @click="refresh">返回模拟</button>
          </div>
          <p>
            {{ date(history.published) }}　{{ history.actor }}　{{
              history.note
            }}
          </p>
          <p v-if="history.changed.length" class="warn">
            以下工单已变化　{{ history.changed.join("、") }}
          </p>
        </article>
        <template v-else>
          <div class="inlineops controls">
            <label
              >计划范围
              <select v-model="days" @change="refresh">
                <option v-for="n in 14" :value="n">今天起 {{ n }} 天</option>
              </select></label
            >
            <label
              >紧急插单
              <select v-model="urgent" @change="load()">
                <option value="">按策略排队</option>
                <option v-for="j in model.jobs" :value="j.code">
                  {{ j.code }} · {{ j.product }} · {{ j.boxes }} 箱
                </option>
              </select></label
            >
            <span class="muted"
              >{{ model.today }} · {{ time(model.minute) }} 起排</span
            >
          </div>
          <div v-if="model.overflow" class="blank warn">
            待开工单超过 500 张，请缩短范围或分批启用产线。
          </div>
          <article v-else-if="!model.jobs.length" class="empty">
            <CalendarClock :size="36" />
            <h2>当前范围暂无可模拟工单</h2>
            <p>
              先为产线指定适用产品、班次和人员，再在生产计划中安排待开工工单。
            </p>
            <button class="btn" @click="menu = '产线资源'">
              查看产线资源 <ArrowRight :size="15" />
            </button>
          </article>
          <div class="options" v-else>
            <button
              v-for="(v, k) in model.plans"
              :class="{ pick: choice === Number(k) }"
              :aria-pressed="choice === Number(k)"
              @click="
                choice = Number(k);
                reset();
              "
            >
              <span class="spreadline"
                ><b>{{ v.strategy }}</b
                ><Check v-if="choice === Number(k)" :size="16"
              /></span>
              <span
                ><strong>{{ v.slots.length }}</strong> 单 ·
                {{ fmt(v.boxes) }} 箱</span
              >
              <span
                >预计延期 {{ v.late }} 单　未排 {{ v.waiting.length }} 单</span
              >
              <span>换线及清洗 {{ v.lost }} 分 · 调整 {{ v.moves }} 单</span>
            </button>
          </div>
        </template>
        <template v-if="plan && (history || model.jobs.length)">
          <article v-if="slots.length" class="timeline">
            <div class="spreadline">
              <h2>产线甘特图</h2>
              <select
                aria-label="查看排程日期"
                v-model="focus"
                @change="selected = ''"
              >
                <option v-for="d in dates">{{ d }}</option>
              </select>
            </div>
            <div class="legend">
              <span>换线</span><span>清洗</span><span>生产</span
              ><span>预计延期</span>
            </div>
            <div class="aps-chart">
              <div class="lane">
                <span>产线</span>
                <div class="scale">
                  <small v-for="n in 5">{{
                    time(first + Math.round(((n - 1) * width) / 4))
                  }}</small>
                </div>
              </div>
              <div class="lane" v-for="t in tracks">
                <b>{{ lineName(t.line) }}</b>
                <div class="track">
                  <button
                    :class="{ highlight: selected === s.job.code }"
                    v-for="s in t.tasks"
                    :title="
                      s.job.code + ' ' + time(s.start) + ' – ' + time(s.end)
                    "
                    :style="{
                      left: pct(s.start - first),
                      width: pct(s.end - s.start),
                    }"
                    @click="selected = s.job.code"
                  >
                    <i :style="{ flex: s.setup }"></i
                    ><i :style="{ flex: s.clean }"></i
                    ><i
                      :class="{ late: s.late }"
                      :style="{ flex: s.end - s.start - s.setup - s.clean }"
                      >{{ s.job.product }}</i
                    >
                  </button>
                </div>
              </div>
            </div>
            <div
              class="entry"
              v-for="s in slots"
              :class="{ active: selected === s.job.code }"
              @click="selected = s.job.code"
            >
              <div>
                <b
                  >{{ lineName(s.line) }}　{{ time(s.start) }} –
                  {{ time(s.end) }}</b
                >
                <p>
                  换线 {{ s.setup }} 分 · 清洗 {{ s.clean }} 分 ·
                  {{ time(s.start + s.setup + s.clean) }} 投产
                </p>
              </div>
              <div>
                <b
                  >{{ s.job.product }} {{ s.version ? "V" + s.version : "" }} ·
                  {{ fmt(s.job.boxes) }} 箱</b
                >
                <p>
                  {{ s.job.code }} {{ inserts === s.job.code ? " · 插单" : "" }}
                </p>
              </div>
              <div>
                <strong :class="{ warn: s.late }">{{
                  s.late ? "预计延期 " + s.late + " 天" : "预计按期"
                }}</strong>
                <p>{{ s.job.sale || "计划" }} · {{ s.job.due }}</p>
              </div>
              <p>原排期 {{ s.job.day }} · {{ lineName(s.job.line) }}</p>
            </div>
          </article>
          <article v-if="plan.waiting.length">
            <h2>未排工单 · {{ plan.waiting.length }}</h2>
            <div v-for="w in plan.waiting" class="spreadline use">
              <div>
                <b>{{ w.job.product }} · {{ w.job.boxes }} 箱</b>
                <p>
                  {{ w.job.code }} · {{ lineName(w.job.line) }} · 目标
                  {{ w.job.due }}
                </p>
              </div>
              <strong class="warn">{{ w.reason }}</strong>
            </div>
          </article>
          <p>
            排程预测生产完成日。缺料、未排工单须另行处理。库存仅用于模拟，换线和清洗须现场确认。{{
              history ? "历史版本仅供回看。" : "发布前不会调整工单。"
            }}
          </p>
        </template>
      </template>
    </template>
    <p v-if="loading">读取产线与工单中…</p>
    <dialog ref="dialog" @cancel="saving && $event.preventDefault()">
      <form @submit.prevent="submit">
        <h2>
          {{
            op === "apsLine"
              ? lineName(form.line) + " · 配置资源"
              : "确认发布排程"
          }}
        </h2>
        <fieldset :disabled="saving || !!retry">
          <template v-if="op === 'apsLine'">
            <label class="check"
              ><input
                type="checkbox"
                v-model="form.enabled"
              />参与自动排程</label
            >
            <label class="check"><input type="checkbox" v-model="form.useRoster"/>按实名排班和技能核定人数</label>
            <template v-if="form.useRoster">
              <p>仅计入有资格且覆盖整个时段的员工，忽略默认出勤和日期例外。勾选必须有人值守的工位。</p>
              <label class="check" v-for="s in model.lists.lines.find((l:Row)=>l.id===form.line)?.stations"><input type="checkbox" :value="s" v-model="form.requiredStations"/>{{s}}</label>
            </template>
            <label
              >瓶颈设备<select v-model="form.machine">
                <option value="">人工线 · 按配置速度</option>
                <option
                  v-for="m in model.machines?.filter(
                    (m: Row) => m.line === form.line && m.unit === '箱',
                  )"
                  :value="m.code"
                >
                  {{ m.code }} · {{ m.name }} · {{ m.ideal }} 秒/箱
                </option>
              </select></label
            >
            <div class="pair">
              <label
                >上班时间<input
                  type="time"
                  v-model="form.from"
                  required /></label
              ><label
                >下班时间<input type="time" v-model="form.to" required
              /></label>
            </div>
            <p>
              单日连续班次，结束时间 00:00 表示当日 24
              时。速度取设备与配置中较慢的一项。
            </p>
            <div class="pair">
              <label v-for="[k, title, min, max] in fields"
                >{{ title
                }}<input
                  type="number"
                  v-model.number="form[k]"
                  :min="min"
                  :max="max"
                  required
              /></label>
            </div>
            <details>
              <summary>按日期调整出勤 · {{ form.calendar.length }} 天</summary>
              <div v-for="(c, k) in form.calendar" class="inlineops use">
                <input
                  type="date"
                  aria-label="日期"
                  required
                  v-model="c.day"
                /><input
                  type="number"
                  aria-label="出勤人数"
                  v-model.number="c.people"
                  min="0"
                  max="10000"
                  required
                /><button
                  type="button"
                  class="link"
                  @click="form.calendar.splice(k, 1)"
                >
                  移除
                </button>
              </div>
              <button
                class="btn"
                type="button"
                :disabled="form.calendar.length >= 31"
                @click="form.calendar.push({ day: model.today, people: 0 })"
              >
                添加日期
              </button>
            </details>
            <b>适用产品 · 已选 {{ form.products.length }}</b>
            <div class="list">
              <label v-for="p in model.lists?.catalog" class="check"
                ><input
                  type="checkbox"
                  v-model="form.products"
                  :value="p.code"
                />{{ p.code }} · {{ p.name }}</label
              >
            </div>
          </template>
          <template v-else-if="plan">
            <strong
              >{{ plan.strategy }} · {{ plan.slots.length }} 单 ·
              {{ fmt(plan.boxes) }} 箱</strong
            >
            <p>
              将更新
              {{
                plan.moves
              }}
              张工单的日期或产线，保留批号生成、清场和开工流程。预计延期
              {{ plan.late }} 单。{{ urgent ? "优先 " + urgent : "" }}
            </p>
            <label class="check warn" v-if="plan.waiting.length"
              ><input type="checkbox" v-model="accept" required />确认
              {{
                plan.waiting.length
              }}
              张未排工单保留原计划，由计划员另行处理</label
            >
          </template>
          <label
            >操作原因<input required maxlength="200" v-model.trim="note"
          /></label>
        </fieldset>
        <p class="warn" role="alert" v-if="failure">{{ failure }}</p>
        <div class="inlineops use">
          <button
            type="button"
            class="btn"
            @click="dialog?.close()"
            :disabled="saving"
          >
            取消
          </button>
          <button class="primary" :disabled="saving || offline || !note">
            {{
              retry ? "重试原请求" : op === "apsLine" ? "保存资源" : "确认发布"
            }}
          </button>
        </div>
      </form>
    </dialog>
  </section>
</template>
<style scoped src="./desk.css"></style>
<style scoped>
.aps {
  max-width: 1200px;
}
.controls label,
.check {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
  max-width: 100%;
}
.controls select {
  max-width: min(300px, 100%);
}
.muted {
  margin-left: auto;
  font-size: 13px;
  color: #677e91;
}
.resources,
.options,
.pair {
  display: grid;
  gap: 12px;
  grid-template-columns: repeat(3, minmax(0, 1fr));
}
.resources {
  grid-template-columns: repeat(auto-fit, minmax(min(294px, 100%), 1fr));
}
.resources article {
  margin: 0;
}
.pair {
  grid-template-columns: repeat(2, minmax(0, 1fr));
}
.empty {
  text-align: center;
  padding: 48px 14px;
  color: #087a69;
}
.empty h2 {
  color: #203952;
  margin-top: 12px;
}
.empty button {
  margin-top: 18px;
}
.options {
  margin-top: 18px;
}
.options button {
  display: grid;
  text-align: left;
  gap: 8px;
  border-radius: 12px;
  background: white;
  padding: 16px;
  color: #587189;
  border: 1px solid #dce5ed;
  font-size: 13px;
}
.options b {
  color: #23384d;
  font-size: 15px;
}
.options strong {
  font-size: 23px;
  margin-right: 2px;
}
.options .pick {
  border-color: #008473;
  box-shadow: inset 0 0 0 1px #008473;
  background: #effbf8;
}
.pick b,
.pick svg {
  color: #087564;
}
.legend {
  display: flex;
  gap: 15px;
  flex-wrap: wrap;
  margin: 12px 0 16px;
  color: #556b80;
  font-size: 12px;
}
.legend span:before {
  content: "";
  display: inline-block;
  height: 9px;
  width: 9px;
  border-radius: 2px;
  margin-right: 6px;
}
.legend span:first-child:before,
.track i:first-child {
  background: #a1afc7;
}
.legend span:nth-child(2):before,
.track i:nth-child(2) {
  background: #5584bc;
}
.legend span:nth-child(3):before,
.track i {
  background: #008675;
}
.legend span:last-child:before,
.track .late {
  background: #c0622c;
}
.aps-chart {
  padding: 12px 18px 12px 12px;
  background: #f5f8fb;
  border-radius: 8px;
  margin-bottom: 15px;
}
.lane {
  display: grid;
  grid-template-columns: 78px minmax(0, 1fr);
  gap: 10px;
  align-items: center;
  font-size: 13px;
  padding: 6px 0;
}
.scale {
  display: flex;
  justify-content: space-between;
  color: #556c82;
}
.track {
  position: relative;
  height: 36px;
  background:
    repeating-linear-gradient(90deg, #d6e2ec 0 1px, transparent 1px 25%),
    #e8eef4;
}
.track button {
  border: none;
  position: absolute;
  display: flex;
  padding: 0;
  height: 100%;
  min-width: 2px;
  border-radius: 5px;
  overflow: hidden;
}
.track button:hover,
.track .highlight {
  outline: 2px solid #152d43;
  z-index: 1;
}
.track i {
  height: 36px;
  display: block;
  color: white;
  min-width: 0;
  overflow: hidden;
  line-height: 36px;
  font-style: normal;
  font-size: 12px;
  white-space: nowrap;
}
.entry {
  display: grid;
  grid-template-columns: 1.35fr 1.1fr 1fr 1fr;
  gap: 10px;
  border-top: 1px solid #e3ebf1;
  padding: 14px 5px;
  cursor: pointer;
}
.entry p {
  margin: 4px 0 0;
}
.entry.active {
  background: #edf9f6;
}
fieldset .check {
  display: flex;
  align-items: center;
  flex-wrap: nowrap;
}
.check input {
  width: 16px;
  height: 16px;
  flex: none;
  accent-color: #008675;
}
.list {
  max-height: 155px;
  overflow: auto;
  padding: 8px;
  border: 1px solid #d8e5ee;
  border-radius: 8px;
}
.list label {
  padding: 6px;
}
details input[type="number"] {
  width: 75px;
}
@media (max-width: 810px) {
  .options {
    grid-template-columns: 1fr;
  }
  .options button {
    grid-template-columns: 1fr 1fr;
    align-items: center;
    gap: 4px;
    padding: 12px;
    font-size: 12px;
  }
  .options strong {
    font-size: 17px;
  }
  .entry {
    grid-template-columns: 1fr 1fr;
    font-size: 13px;
  }
  .entry p {
    font-size: 12px;
  }
  .lane {
    grid-template-columns: 48px 1fr;
    font-size: 12px;
  }
  .aps-chart {
    padding: 8px;
  }
  .controls label {
    width: 100%;
    display: grid;
    grid-template-columns: auto minmax(0, 1fr);
  }
  .controls select {
    width: 100%;
    max-width: 100%;
  }
}
</style>
