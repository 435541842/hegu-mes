<script setup lang="ts">
import { computed, ref, watch, onBeforeUnmount, nextTick } from "vue";
import {
  BellRing,
  Boxes,
  Wrench,
  ShieldCheck,
  MessageCircle,
  RefreshCw,
  ChevronRight,
  ArrowLeft,
  Clock3,
  Star,
  Settings2,
  ChartColumn,
  X,
} from "lucide-vue-next";
import { request, date, type Row } from "./api";

const props = defineProps<{
  quick?: boolean;
  equipment?: boolean;
  line?: number;
  device: string;
  session: Row;
  offline: boolean;
  onsite: boolean;
  clock?: string;
  shortcut?: Row;
}>();
const emit = defineEmits<{ equipment: [jump: Row]; open: [jump: Row]; toast: [text: string] }>();
const kinds = [
  ["缺料", Boxes],
  ["设备", Wrench],
  ["质量", ShieldCheck],
  ["其他", MessageCircle],
] as const;
const tabs = [
  ["active", "未结呼叫"],
  ["mine", "与我相关"],
  ["late", "响应超时"],
  ["history", "历史记录"],
  ["stats", "响应统计"],
];
const labels: Record<string, string> = {
  assign: "确认派单",
  accept: "响应接单",
  progress: "记录进展",
  resolve: "提交处理",
  rate: "评价关闭",
  rework: "退回返工",
  cancel: "撤销呼叫",
  configure: "保存时限",
};
const data = ref<Row>(),
  line = ref(0),
  kind = ref(""),
  days = ref(7),
  tab = ref("active"),
  ticket = ref(0),
  older = ref(0),
  pages = ref<number[]>([]);
const station = ref(""),
  summary = ref(""),
  busy = ref(false),
  error = ref(""),
  failed = ref(false),
  reading = ref(false);
const edit = ref<Row>(),
  form = ref<HTMLDialogElement>(),
  retry = ref<Row>();
const now = ref(Date.now());
let origin = 0,
  seq = 0,
  disposed = false,
  scheduled = 0,
  last = 0;
const perm = computed(() => data.value?.permissions || {});
const focus = computed<Row | undefined>(() =>
  ticket.value
    ? data.value?.items?.find((r: Row) => r.id === ticket.value)
    : undefined,
);
const stations = computed<Row[]>(
  () =>
    data.value?.stations?.filter(
      (s: Row) => !line.value || s.line === line.value,
    ) || [],
);
const chosen = computed(() =>
  stations.value.find((s) => s.line + "/" + s.device === station.value),
);
const setting = computed<Row | undefined>(() =>
  data.value?.lines.find((l: Row) => l.id === line.value),
);
const people = computed<Row[]>(
  () =>
    data.value?.people?.filter(
      (p: Row) =>
        p.login !== focus.value?.caller && p.login !== focus.value?.owner,
    ) || [],
);
const access = computed(
  () => props.onsite && !props.offline && !busy.value && !failed.value,
);
const review = computed(
  () =>
    perm.value.dispatch ||
    (perm.value.call && focus.value?.caller === props.session.user),
);
const canAccept = computed(
  () =>
    focus.value?.state === "待响应" &&
    perm.value.handle &&
    focus.value?.caller !== props.session.user &&
    (!focus.value.owner || focus.value.owner === props.session.user),
);
function remaining(c: Row) {
  if (c.state !== "待响应")
    return c.seconds != null ? "响应 " + elapsed(c.seconds) : "—";
  if (props.offline || failed.value) return "时限待核实";
  const seconds = (Date.parse(c.due) - now.value) / 1000;
  return (
    (seconds <= 0 ? "超时 " : "剩余 ") + elapsed(Math.floor(Math.abs(seconds)))
  );
}
const elapsed = (n: number | null) =>
  n == null
    ? "—"
    : Math.floor(n / 60) + "分" + String(n % 60).padStart(2, "0") + "秒";
const late = (c: Row) => c.state === "待响应" && Date.parse(c.due) <= now.value;
async function refresh(force = false) {
  if (props.quick || props.offline || disposed || (!force && reading.value))
    return;
  const current = ++seq;
  reading.value = true;
  last = Date.now();
  const q = new URLSearchParams({
    line: String(line.value),
    kind: tab.value === "stats" ? "" : kind.value,
    days: String(days.value),
    filter: tab.value === "stats" ? "active" : tab.value,
    ticket: String(ticket.value),
    before: String(pages.value.at(-1) || 0),
    older: String(older.value),
  });
  try {
    const result = await request("andon?" + q);
    if (disposed || current !== seq) return;
    data.value = result;
    origin = Date.parse(result.now) - Date.now();
    now.value = Date.now() + origin;
    if (failed.value) error.value = "";
    failed.value = false;
    if (!chosen.value) {
      const s =
        stations.value.find(
          (s) => s.line === props.line && s.device === props.device,
        ) || (stations.value.length === 1 ? stations.value[0] : undefined);
      station.value = s ? s.line + "/" + s.device : "";
    }
  } catch (e: any) {
    if (current !== seq) return;
    failed.value = true;
    error.value = e.message;
    if ([401, 403].includes(e.status)) {
      data.value = undefined;
      form.value?.close();
    }
  } finally {
    if (current === seq) reading.value = false;
  }
}
function schedule() {
  if (props.quick || scheduled || document.hidden || busy.value) return;
  scheduled = window.setTimeout(
    () => {
      scheduled = 0;
      void refresh();
    },
    Math.max(0, 2000 - (Date.now() - last)),
  );
}
watch(() => props.clock, schedule);
watch(
  () => props.offline,
  (v) => {
    if (v) {
      ++seq;
      reading.value = false;
      failed.value = true;
    } else {
      failed.value = false;
      void refresh(true);
    }
  },
);
const interval = props.quick
  ? 0
  : window.setInterval(() => {
      now.value = Date.now() + origin;
      if (!document.hidden && Date.now() - last >= 15000) schedule();
    }, 1000);
onBeforeUnmount(() => {
  disposed = true;
  seq++;
  clearTimeout(scheduled);
  clearInterval(interval);
});
function navigate(t = 0, reset = true) {
  ticket.value = t;
  older.value = 0;
  if (reset) pages.value = [];
  error.value = "";
  data.value = undefined;
  void refresh(true);
}
watch(
  () => props.shortcut,
  (j) => {
    line.value = j?.line || 0;
    tab.value = "active";
    kind.value = "";
    navigate(j?.ticket || 0);
  },
  { immediate: true },
);
function begin(action: string) {
  const c = focus.value;
  if ((action === "configure" && !setting.value) || !access.value) return;
  edit.value = {
    id: crypto.randomUUID(),
    action,
    line: c?.line || line.value,
    ticket: c?.id || 0,
    revision: c?.revision ?? setting.value?.revision ?? 0,
    note: "",
    target: "",
    rating: 0,
    minutes: setting.value?.minutes || 0,
  };
  void nextTick(() => form.value?.showModal());
}
async function submit(body: Row) {
  if (!access.value) return;
  busy.value = true;
  error.value = "";
  retry.value = undefined;
  try {
    const result = await request("andon", body);
    form.value?.close();
    edit.value = undefined;
    summary.value = "";
    emit(
      "toast",
      body.action === "call"
        ? "安灯已送达 · #" + result.ticket
        : labels[body.action] + "成功",
    );
    if (props.quick) {
      emit("open", { ticket: result.ticket });
      return;
    }
    if (body.action === "call") {
      line.value = 0;
      tab.value = "active";
      kind.value = "";
      pages.value = [];
    }
    ticket.value = result.ticket;
    older.value = 0;
    data.value = undefined;
    await refresh(true);
  } catch (e: any) {
    error.value = e.message;
    if (!e.status || e.status >= 500) {
      retry.value = { ...body };
      error.value = "结果待核实，请联系现场并用原操作重试。";
    }
    form.value?.close();
    if (!props.quick) await refresh(true);
  } finally {
    busy.value = false;
  }
}
function ring(k: string) {
  const l = props.quick ? props.line : chosen.value?.line,
    d = props.quick ? props.device : chosen.value?.device;
  if (!l || !d || retry.value) return;
  void submit({
    action: "call",
    id: crypto.randomUUID(),
    line: l,
    device: d,
    kind: k,
    note: summary.value.trim(),
  });
}
</script>
<template>
  <section class="ad" :class="{ quick }">
    <div v-if="quick" class="ad-quick">
      <b><BellRing :size="18" />安灯呼叫</b>
      <span v-if="offline">断网无法送达，请电话或对讲通知</span>
      <template v-else-if="props.line && device">
        <span>{{ props.line }} 号线 · {{ device }}</span>
        <button
          v-for="[k, icon] in kinds"
          :disabled="busy || !!retry"
          @click="ring(k)"
          :aria-label="'一键呼叫' + k"
        >
          <component :is="icon" :size="16" />{{ k }}
        </button>
      </template>
      <span v-else>请先配对工位设备</span>
      <button @click="emit('open', {})">
        查看安灯单<ChevronRight :size="15" />
      </button>
    </div>
    <div v-else class="ad-head">
      <div>
        <h1>安灯协同</h1>
        <p>{{ session.factoryName || "当前工厂" }} · 工位呼叫与响应跟踪</p>
      </div>
      <button @click="refresh(true)" :disabled="offline || reading || busy">
        <RefreshCw :size="15" />刷新安灯
      </button>
    </div>
    <p v-if="error || (!quick && offline)" role="alert" class="ad-warn">
      {{ offline ? "网络中断，安灯无法送达，请立即电话或对讲通知。" : error }}
      <button v-if="retry" :disabled="!access" @click="submit(retry)">
        原操作重试
      </button>
    </p>
    <template v-if="!quick">
      <button v-if="ticket" class="ad-back" @click="navigate(0, false)">
        <ArrowLeft :size="16" />返回队列
      </button>
      <template v-if="data && !ticket">
        <section
          class="ad-light"
          v-if="onsite && perm.call && tab === 'active'"
        >
          <div class="ad-tools">
            <b><BellRing :size="19" />工位呼叫</b>
            <select v-model="station" aria-label="呼叫工位">
              <option value="">请选择本机工位</option>
              <option
                v-for="s in stations"
                :key="s.line + '/' + s.device"
                :value="s.line + '/' + s.device"
              >
                {{ s.line }} 号线 · {{ s.station }} · {{ s.device }}
              </option>
            </select>
            <input
              v-model="summary"
              maxlength="300"
              placeholder="补充说明（可选）"
              aria-label="呼叫说明"
            />
          </div>
          <div v-if="stations.length" class="ad-kinds">
            <button
              v-for="[k, icon] in kinds"
              :key="k"
              @click="ring(k)"
              :disabled="!chosen || !access || !!retry"
            >
              <component :is="icon" :size="21" />{{ k }}求助
            </button>
          </div>
          <p v-else>未找到可呼叫的工位，请确认本机已配对且产线筛选正确。</p>
        </section>
        <div class="ad-tabs">
          <button
            v-for="[key, title] in tabs"
            :aria-pressed="tab === key"
            @click="
              tab = key;
              navigate();
            "
          >
            <ChartColumn v-if="key === 'stats'" :size="17" />{{ title }}
            <span v-if="key in data.counts">{{ data.counts[key] }}</span>
          </button>
        </div>
        <div class="ad-tools">
          <select aria-label="安灯产线" v-model="line" @change="navigate()">
            <option :value="0">全部产线</option>
            <option v-for="l in data.lines" :value="l.id">{{ l.name }}</option>
          </select>
          <select
            v-if="tab !== 'stats'"
            aria-label="安灯类别"
            v-model="kind"
            @change="navigate()"
          >
            <option value="">全部类别</option>
            <option v-for="[k] in kinds">{{ k }}</option>
          </select>
          <select
            v-else
            v-model="days"
            @change="navigate()"
            aria-label="统计周期"
          >
            <option v-for="n in [1, 7, 30]" :value="n">近 {{ n }} 天</option>
          </select>
          <button
            v-if="perm.configure && onsite"
            :disabled="!setting || !access"
            @click="begin('configure')"
          >
            <Settings2 :size="16" />{{
              setting
                ? "响应时限 " + setting.minutes + " 分钟"
                : "选线后设置时限"
            }}
          </button>
        </div>
        <div v-if="tab === 'stats'" class="ad-stats">
          <p>
            按呼叫时间统计。响应从发起到首次接单，处理从发起到最近一次提交完成，超时不含撤销单。
          </p>
          <div class="ad-box" v-for="s in data.stats">
            <h2>{{ s.kind }} · {{ s.total }} 单</h2>
            <div class="ad-pairs">
              <span
                v-for="[k, v] in [
                  ['已响应', s.answered],
                  ['响应超时', s.late],
                  ['已撤销', s.cancelled],
                  ['平均响应', elapsed(s.response)],
                  ['平均处理', elapsed(s.handling)],
                  ['评分 / 评价数', (s.stars ?? '—') + ' / ' + s.rated],
                ]"
                >{{ k }}<b>{{ v }}</b></span
              >
            </div>
          </div>
          <p v-if="!data.stats.length">所选周期暂无呼叫</p>
        </div>
        <template v-else>
          <button
            v-for="c in data.items.slice(0, 20)"
            :key="c.id"
            class="ad-card"
            :class="{ late: late(c) }"
            @click="navigate(c.id, false)"
          >
            <div>
              <b>#{{ c.id }} · {{ c.kind }}</b
              ><span>{{ c.name }} · {{ c.station }} / {{ c.device }}</span>
            </div>
            <div>
              <b>{{ c.summary }}</b
              ><span>{{ date(c.opened) }} · 呼叫人 {{ c.caller }}</span>
            </div>
            <div>
              <b>{{ c.owner || "待认领" }}</b
              ><span
                >{{ c.state
                }}{{ c.rating ? " · " + c.rating + " 分" : "" }}</span
              >
            </div>
            <strong>{{ remaining(c) }}</strong
            ><ChevronRight :size="17" />
          </button>
          <div class="ad-empty" v-if="!data.items.length">
            暂无符合条件的呼叫
          </div>
          <div class="ad-tools" v-if="pages.length || data.items.length > 20">
            <button
              :disabled="!pages.length"
              @click="
                pages.pop();
                navigate(0, false);
              "
            >
              上一页
            </button>
            <button
              :disabled="data.items.length <= 20"
              @click="
                pages.push(data.items[19].id);
                navigate(0, false);
              "
            >
              下一页
            </button>
          </div>
        </template>
      </template>
      <template v-if="focus && data">
        <div class="ad-case">
          <div class="ad-box">
            <div class="ad-head">
              <h2>#{{ focus.id }} · {{ focus.kind }}求助</h2>
              <b class="ad-badge">{{ focus.state }}</b>
            </div>
            <h3>{{ focus.summary }}</h3>
            <div class="ad-pairs">
              <span
                v-for="[k, v] in [
                  ['产线', focus.name],
                  ['工位 / 设备', focus.station + ' / ' + focus.device],
                  ['在产批次', focus.batch || '—'],
                  ['呼叫人', focus.caller],
                  ['负责人', focus.owner || '待认领'],
                  ['响应时限', date(focus.due)],
                ]"
                >{{ k }}<b>{{ v }}</b></span
              >
            </div>
            <div class="ad-clock" :class="{ late: late(focus) }">
              <Clock3 :size="17" />{{ remaining(focus) }}
              <b v-if="focus.rating">{{ focus.rating }} 分</b>
            </div>
            <div class="ad-tools" v-if="focus.repair">
              <b>维修单 {{ focus.repair.ticket }} · {{ focus.repair.status }}</b>
              <button v-if="equipment" :disabled="offline" @click="emit('equipment',{section:'repairs',q:focus.repair.ticket})">查看维修单</button>
            </div>
            <div v-if="access && !focus.closed && !retry" class="ad-tools">
              <button class="accent" v-if="canAccept" @click="begin('accept')">
                响应接单
              </button>
              <button
                v-if="perm.dispatch && focus.state !== '待评价'"
                @click="begin('assign')"
              >
                {{ focus.owner ? "改派" : "派单" }}
              </button>
              <template
                v-if="
                  perm.handle &&
                  focus.owner === session.user &&
                  focus.state === '处理中'
                "
              >
                <button v-if="equipment && focus.kind==='设备' && !focus.repair &&
                  (session.can ? session.can('repairOpen') : ['admin','leader','operator'].includes(session.roleKey))"
                  @click="emit('equipment',{fromCall:{id:focus.id,revision:focus.revision,line:focus.line,name:focus.name,summary:focus.summary}})">
                  <Wrench :size="15"/>转维修工单
                </button>
                <button @click="begin('progress')">记录进展</button
                ><button class="accent" :disabled="focus.repair && focus.repair.status!=='已验收'" @click="begin('resolve')">
                  提交处理
                </button>
              </template>
              <template
                v-if="
                  review &&
                  focus.owner !== session.user &&
                  focus.state === '待评价'
                "
              >
                <button @click="begin('rework')">退回返工</button
                ><button class="accent" @click="begin('rate')">评价关闭</button>
              </template>
              <button
                v-if="review && focus.state === '待响应'"
                @click="begin('cancel')"
              >
                撤销呼叫
              </button>
            </div>
            <p>
              {{ focus.repair ? '关联维修须通过验收后才能提交安灯处理。停复产仍按独立审批流程办理。' : '呼叫不会自动停线或创建维修单。需要停机、隔离、报修时请按现场流程另行办理。' }}
            </p>
          </div>
          <div class="ad-box">
            <h2>处置记录</h2>
            <div
              class="ad-event"
              v-for="e in data.events.slice(0, 20)"
              :key="e.revision"
            >
              <b>{{ e.action }} · {{ e.actor }}</b
              ><span
                >{{ date(e.created) }} · {{ e.state }}
                {{ e.owner ? " / " + e.owner : "" }}</span
              >
              <p v-if="e.note || e.rating">
                {{ e.rating ? e.rating + " 分 · " : "" }}{{ e.note }}
              </p>
            </div>
            <div class="ad-tools">
              <button
                v-if="older"
                @click="
                  older = 0;
                  refresh(true);
                "
              >
                最新记录
              </button>
              <button
                v-if="data.events.length > 20"
                @click="
                  older = data.events[19].revision;
                  refresh(true);
                "
              >
                更早记录
              </button>
            </div>
          </div>
        </div>
      </template>
      <p v-else-if="!data && reading">正在读取安灯记录…</p>
      <dialog
        ref="form"
        aria-label="安灯操作"
        @cancel="busy && $event.preventDefault()"
      >
        <form v-if="edit" @submit.prevent="submit(edit)">
          <div class="ad-head">
            <h2>{{ labels[edit.action] }}</h2>
            <button
              type="button"
              aria-label="关闭操作"
              :disabled="busy"
              @click="form?.close()"
            >
              <X :size="18" />
            </button>
          </div>
          <p>
            {{ edit.line }} 号线 ·
            {{ edit.ticket ? "呼叫 #" + edit.ticket : "仅对新呼叫生效" }}
          </p>
          <label v-if="edit.action === 'configure'"
            >响应时限（1 至 240 分钟）<input
              type="number"
              min="1"
              max="240"
              v-model.number="edit.minutes"
              required
          /></label>
          <label v-if="edit.action === 'assign'"
            >选择处理人<select v-model="edit.target" required>
              <option value="">请选择</option>
              <option v-for="p in people" :value="p.login">
                {{ p.name }} · {{ p.login }}
              </option>
            </select></label
          >
          <div class="ad-tools" v-if="edit.action === 'rate'">
            <button
              type="button"
              v-for="n in 5"
              :aria-label="n + ' 分'"
              :aria-pressed="edit.rating >= n"
              @click="edit.rating = n"
            >
              <Star :size="18" />
            </button>
          </div>
          <label
            >现场记录<textarea
              v-model="edit.note"
              :required="!['assign', 'accept', 'rate'].includes(edit.action)"
              minlength="2"
              maxlength="300"
              rows="3"
              placeholder="填写措施、凭证或原因"
            />
          </label>
          <button
            class="accent"
            :disabled="!access || (edit.action === 'rate' && !edit.rating)"
          >
            {{ labels[edit.action] }}
          </button>
        </form>
      </dialog>
    </template>
  </section>
</template>
<style scoped>
.ad {
  max-width: 1240px;
  color: #183547;
  font-size: 14px;
  font-variant-numeric: tabular-nums;
  overflow-wrap: anywhere;
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 15px;
}
.ad h1,
.ad h2,
.ad h3,
.ad p {
  margin: 0;
}
.ad h1 {
  font-size: 24px;
  letter-spacing: 0.01em;
}
.ad h2 {
  font-size: 17px;
}
.ad h3 {
  font-size: 16px;
  font-weight: 600;
  margin-top: 17px;
}
.ad p,
.ad-card span,
.ad-event span {
  font-size: 13px;
  color: #62798b;
  line-height: 1.65;
  display: block;
}
.ad .ad-warn,
.ad .late strong,
.ad-clock.late {
  color: #b23b27;
}
.ad-warn {
  border-radius: 9px;
  padding: 10px;
  background: #fff0e9;
}
.ad button,
.ad input,
.ad select,
.ad textarea {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 7px;
  min-height: 38px;
  padding: 7px 12px;
  font-size: 14px;
  border: 1px solid #d3dfe7;
  background: white;
  color: #254658;
  border-radius: 8px;
  max-width: 100%;
  min-width: 0;
}
.ad button {
  white-space: nowrap;
  font-weight: 550;
}
.ad button:not(:disabled):hover {
  border-color: #118778;
  background: #edf9f6;
}
.ad .accent,
.ad .accent:not(:disabled):hover {
  background: #007b6d;
  border-color: #007b6d;
  color: #fff;
}
.ad-tools,
.ad-quick,
.ad-head,
.ad-tabs,
.ad-clock,
.ad-tools b,
.ad-quick b {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}
.ad-head {
  justify-content: space-between;
}
.ad-box,
.ad-quick,
.ad-light,
.ad-empty,
.ad dialog {
  background: white;
  border: 1px solid #dce6ec;
  border-radius: 13px;
  padding: 19px;
  box-shadow: 0 3px 6px #203e5504;
}
.ad-light {
  background: linear-gradient(106deg, #143349, #174d54);
  border: none;
  color: white;
}
.ad-light p {
  color: #d1e7e8;
  margin-top: 8px;
}
.ad-light .ad-tools b {
  margin-right: 8px;
  font-size: 16px;
}
.ad-light .ad-tools input {
  flex: 1;
  min-width: 145px;
}
.ad-kinds {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 12px;
  margin-top: 16px;
}
.ad-kinds button {
  font-size: 16px;
  min-height: 55px;
  border: none;
  color: #165c99;
  background: #e0f1ff;
}
.ad-kinds button:nth-child(2) {
  color: #a44e12;
  background: #ffeedc;
}
.ad-kinds button:nth-child(3) {
  color: #8a3a60;
  background: #ffe6f0;
}
.ad-kinds button:nth-child(4) {
  color: #116353;
  background: #d6f6ec;
}
.ad-kinds button:not(:disabled):hover {
  background: white;
}
.ad-tabs {
  border-bottom: 1px solid #d5e1e9;
  gap: 0 12px;
}
.ad-tabs button {
  border: none;
  border-bottom: 3px solid transparent;
  border-radius: 0;
  background: none;
  color: #657988;
  padding: 10px 6px;
}
.ad-tabs button[aria-pressed="true"] {
  color: #007968;
  border-color: #008571;
}
.ad-tabs span {
  background: #e3edf1;
  padding: 1px 6px;
  font-size: 12px;
  border-radius: 5px;
}
.ad-tabs button:nth-child(3) span {
  color: #a83f24;
  background: #ffe4d8;
}
.ad .ad-card {
  padding: 17px;
  display: grid;
  grid-template-columns: 1fr 1.9fr 1fr 1fr 18px;
  gap: 16px;
  text-align: left;
  white-space: normal;
  min-height: 75px;
  border-left: 4px solid #30a38d;
  border-radius: 10px;
}
.ad-card.late {
  border-left-color: #df6941;
}
.ad-card > div {
  min-width: 0;
}
.ad-card b {
  display: block;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-size: 15px;
}
.ad-card strong {
  text-align: right;
  color: #097866;
}
.ad .ad-back {
  justify-self: start;
}
.ad-case,
.ad-stats {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 16px;
  align-items: start;
}
.ad-stats > p {
  grid-column: 1/-1;
}
.ad-badge,
.ad-clock {
  padding: 6px 11px;
  background: #e5f6f2;
  color: #127465;
  border-radius: 7px;
}
.ad-clock.late {
  background: #fff1e6;
}
.ad-clock {
  padding: 12px;
  margin-bottom: 16px;
  font-weight: 650;
}
.ad-pairs {
  display: grid;
  gap: 16px;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  margin: 18px 0;
}
.ad-pairs span {
  color: #667e8e;
  font-size: 13px;
}
.ad-pairs b {
  display: block;
  color: #193950;
  font-size: 15px;
  margin-top: 3px;
}
.ad-event {
  padding: 14px 0 14px 18px;
  border-left: 2px solid #dce7e9;
  position: relative;
  margin-left: 5px;
}
.ad-event:first-of-type {
  margin-top: 12px;
}
.ad-event:before {
  content: "";
  width: 10px;
  height: 10px;
  position: absolute;
  top: 20px;
  left: -6px;
  border-radius: 50%;
  background: #0d977d;
}
.ad-event p {
  margin-top: 5px;
  color: #22455b;
}
.ad-box > .ad-tools + p {
  margin-top: 16px;
}
.ad-empty {
  text-align: center;
  padding: 48px 12px;
  color: #60788a;
}
.ad dialog {
  width: min(430px, 94vw);
  margin: auto;
  max-height: 90dvh;
}
.ad dialog::backdrop {
  background: #0a213a75;
}
.ad form,
.ad label {
  display: grid;
  gap: 12px;
}
.ad label {
  gap: 6px;
}
.ad form button[aria-pressed="true"] {
  color: #a86000;
  background: #fff0ca;
  border-color: #eca94b;
}
.ad form textarea {
  resize: vertical;
}
.ad.quick {
  gap: 6px;
  margin-bottom: 10px;
}
.ad-quick {
  padding: 9px 13px;
  gap: 8px;
  font-size: 13px;
  background: #f5fbff;
}
.ad-quick b {
  color: #135987;
  gap: 6px;
}
.ad-quick button {
  font-size: 13px;
  padding: 5px 11px;
  min-height: 33px;
}
.ad-quick button:last-child {
  margin-left: auto;
  border: none;
  background: transparent;
  color: #007465;
}
@media (max-width: 850px) {
  .ad-case,
  .ad-stats {
    grid-template-columns: minmax(0, 1fr);
  }
  .ad .ad-card {
    grid-template-columns: 1fr 1fr;
    gap: 9px;
  }
  .ad-card > div:nth-child(2) {
    grid-column: 1/-1;
    grid-row: 1;
  }
  .ad-card > div:nth-child(3) {
    text-align: right;
  }
  .ad-card strong {
    text-align: left;
    grid-column: 1/-1;
  }
  .ad-card svg {
    display: none;
  }
  .ad-kinds {
    grid-template-columns: 1fr 1fr;
    gap: 8px;
  }
  .ad-tools input,
  .ad-light select {
    width: 100%;
  }
  .ad-quick {
    display: grid;
    grid-template-columns: 1fr 1fr;
  }
  .ad-quick button {
    min-height: 42px;
  }
  .ad-quick button:last-child {
    grid-column: 1/-1;
    margin: 0;
  }
  .ad-tabs {
    gap: 0 5px;
  }
  .ad-tabs button {
    font-size: 13px;
    padding: 8px 4px;
  }
  .ad-box,
  .ad-light {
    padding: 15px;
  }
  .ad-head h1 {
    font-size: 20px;
  }
  .ad-tools {
    gap: 7px;
  }
  .ad .ad-clock {
    align-items: center;
  }
}
</style>
