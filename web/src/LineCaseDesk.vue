<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, watch } from "vue";
import {
  CirclePause,
  RefreshCw,
  X,
  ShieldCheck,
  TriangleAlert,
} from "lucide-vue-next";
import { request, date, type Row } from "./api";

const props = defineProps<{
  page: string;
  offline: boolean;
  onsite: boolean;
  user: string;
  freezeVisible: boolean;
  clock?: string;
  localGrants: boolean;
}>();
const emit = defineEmits<{
  changed: [];
  paused: [lines: number[]];
  hold: [];
  freeze: [];
}>();
const dialog = ref<HTMLDialogElement>();
const stops = ref<Row[]>([]),
  board = ref<Row>(),
  error = ref(""),
  stale = ref(false);
const history = ref(false),
  line = ref(0),
  before = ref(0),
  ticket = ref(0),
  older = ref(0);
const draft = ref<Row>(),
  busy = ref(false),
  note = ref(""),
  cause = ref("设备"),
  minutes = ref(30);
const labels: Record<string, string> = {
  stop: "确认现场停线",
  progress: "记录整改",
  takeover: "接管处置",
  request: "申请复产",
  approve: "批准复产",
  reject: "驳回申请",
  withdraw: "撤回申请",
};
const allowed = computed(
  () => props.onsite && !props.offline && !busy.value && !stale.value,
);
const visible = computed(
  () =>
    stops.value.length ||
    stale.value ||
    [
      "incidents",
      "feed",
      "reports",
      "orders",
      "shifts",
      "qc",
      "equipment",
    ].includes(props.page),
);
const pending = computed(() => stops.value.filter((s) => s.applicant).length);
const overdue = computed(() => stops.value.filter((s) => s.overdue).length);
const focus = computed(() =>
  board.value?.items.find((c: Row) => c.id === ticket.value),
);
const risks = computed<Row[]>(() => board.value?.risks || []);
const sources = computed(() => [...new Set(risks.value.map((r) => r.line))]);
const available = computed<Row[]>(
  () =>
    board.value?.lines.filter(
      (l: Row) => !stops.value.some((s) => s.line === l.id),
    ) || [],
);
const chosen = computed(() =>
  available.value.find((l) => l.id === draft.value?.line),
);
let seq = 0;
async function refresh() {
  if (props.offline) return;
  const n = ++seq;
  try {
    const summary = await request("line-cases?summary=true");
    if (n !== seq) return;
    stops.value = summary.active;
    emit(
      "paused",
      stops.value.map((s) => s.line),
    );
    if (dialog.value?.open) {
      const query = new URLSearchParams({
        line: String(line.value),
        history: String(history.value),
        ticket: String(ticket.value),
        older: String(older.value),
        before: String(before.value),
      });
      const result = await request("line-cases?" + query);
      if (n !== seq) return;
      board.value = result;
    }
    stale.value = false;
  } catch (e: any) {
    if (n !== seq) return;
    stale.value = true;
    if (e.status === 401 || e.status === 403) {
      board.value = undefined;
      draft.value = undefined;
      stops.value = [];
    }
  }
}
watch(
  () => [props.offline, props.clock],
  () => {
    if (!busy.value) void refresh();
  },
  { immediate: true },
);
const interval = setInterval(() => {
  if (!busy.value && !document.hidden) void refresh();
}, 15000);
onBeforeUnmount(() => {
  ++seq;
  clearInterval(interval);
});
function navigate(done = false, anchor = 0, id = 0, event = 0) {
  if (busy.value) return;
  history.value = done;
  before.value = anchor;
  ticket.value = id;
  older.value = event;
  draft.value = undefined;
  error.value = "";
  board.value = undefined;
  if (dialog.value) dialog.value.scrollTop = 0;
  void refresh();
}
function show(id = 0, targetLine = 0) {
  line.value = targetLine;
  if (!dialog.value?.open) dialog.value?.showModal();
  navigate(false, 0, id);
}
defineExpose({ show });
function begin(action: string, source?: Row) {
  if (!allowed.value) return;
  const target = source?.line || line.value || 0;
  error.value = note.value = "";
  minutes.value = 30;
  cause.value = source?.kind
    ? /冻结/.test(source.kind)
      ? "物料"
      : /质检|质量|隔离/.test(source.kind)
        ? "质检"
        : /离线/.test(source.kind)
          ? "离线"
          : "设备"
    : "设备";
  draft.value = {
    action,
    id: crypto.randomUUID(),
    ticket: source?.id || 0,
    revision: source?.revision || 0,
    line:
      action === "stop" && !available.value.some((l) => l.id === target)
        ? 0
        : target,
  };
  void nextTick(() =>
    dialog.value?.querySelector<HTMLElement>(".lc-edit textarea")?.focus(),
  );
}
async function save() {
  const d = draft.value;
  if (!d || !allowed.value || note.value.trim().length < 4 || !d.line) return;
  busy.value = true;
  error.value = "";
  try {
    const data = await request("line-cases", {
      ...d,
      note: note.value.trim(),
      cause: cause.value,
      minutes: minutes.value,
    });
    draft.value = undefined;
    emit("changed");
    ticket.value = data.ticket;
    line.value = 0;
    before.value = older.value = 0;
    history.value = false;
    if (dialog.value) dialog.value.scrollTop = 0;
  } catch (e: any) {
    error.value = e.message || "结果待确认，请核对处置记录后用原请求重试";
    if ([403, 409].includes(e.status)) draft.value = undefined;
  } finally {
    busy.value = false;
    await refresh();
  }
}
function openFreeze() {
  dialog.value?.close();
  emit("freeze");
}
function intersects(c: Row) {
  return risks.value.some((r) => r.line === c.line);
}
</script>
<template>
  <div
    v-if="visible"
    class="lc-banner"
    :class="{ halt: stops.length || stale }"
  >
    <CirclePause :size="18" />
    <strong v-if="stops.length" role="alert"
      >{{ stops.map((s) => s.line).join("、") }} 号线已停线</strong
    >
    <strong v-else>{{ stale ? "停线状态暂不可用" : "产线应急处置" }}</strong>
    <small v-if="offline">断网请立即电话确认并现场停投</small>
    <small v-else-if="stops.length"
      >待审批 {{ pending }} · 超时 {{ overdue }}</small
    >
    <button
      v-if="offline && onsite && localGrants"
      class="link"
      @click="emit('hold')"
    >
      本机停用本线授权
    </button>
    <button v-else class="link" :disabled="offline" @click="show()">
      停线与复产
    </button>
  </div>
  <Teleport to="body">
    <dialog
      class="lc"
      ref="dialog"
      aria-label="停线与复产"
      @cancel="busy && $event.preventDefault()"
    >
      <div class="lc-top">
        <div class="lc-flex">
          <CirclePause :size="23" />
          <h2>停线与复产</h2>
          <button
            class="plain"
            aria-label="刷新停线状态"
            :disabled="offline || busy"
            @click="
              error = '';
              refresh();
            "
          >
            <RefreshCw :size="17" />
          </button>
          <button
            class="plain"
            aria-label="关闭停线面板"
            :disabled="busy"
            @click="dialog?.close()"
          >
            <X :size="20" />
          </button>
        </div>
        <div class="lc-flex lc-tools">
          <button
            class="plain"
            :class="{ sel: !history && !ticket }"
            :disabled="busy"
            @click="navigate()"
          >
            处置中 {{ stops.length }}
          </button>
          <button
            class="plain"
            :class="{ sel: history && !ticket }"
            :disabled="busy"
            @click="navigate(true)"
          >
            复产历史
          </button>
          <select
            v-if="!ticket"
            v-model="line"
            aria-label="筛选处置产线"
            @change="navigate(history)"
            :disabled="busy"
          >
            <option :value="0">全部产线</option>
            <option v-for="l in board?.lines" :key="l.id" :value="l.id">
              {{ l.name }}
            </option>
          </select>
          <button
            class="lc-danger"
            v-if="board?.manage && onsite && !draft && !history && !ticket"
            :disabled="!allowed || !available.length"
            @click="begin('stop')"
          >
            现场停线
          </button>
        </div>
      </div>
      <p v-if="offline || stale || !onsite" class="warning">
        {{
          offline || stale
            ? "状态未同步，请现场核实并电话通知主管。"
            : "远程只读，处置和审批须在厂内办理。"
        }}
      </p>
      <p v-if="error" role="alert" class="warning">{{ error }}</p>
      <form v-if="draft" class="lc-edit" @submit.prevent="save">
        <strong
          >{{ labels[draft.action] }}
          {{
            draft.ticket
              ? "· #" + draft.ticket + " · " + draft.line + " 号线"
              : ""
          }}</strong
        >
        <template v-if="draft.action === 'stop'">
          <div class="lc-grid">
            <label
              >停线产线<select v-model="draft.line" required>
                <option :value="0">请选择</option>
                <option v-for="l in available" :key="l.id" :value="l.id">
                  {{ l.name }} · {{ l.batch || "未开工" }}
                </option>
              </select></label
            >
            <label
              >主要原因<select v-model="cause">
                <option
                  v-for="kind in ['物料', '质检', '设备', '离线', '其他']"
                  :key="kind"
                >
                  {{ kind }}
                </option>
              </select></label
            >
            <label
              >处置时限（分钟）<input
                type="number"
                v-model.number="minutes"
                required
                min="1"
                max="1440"
            /></label>
          </div>
          <p>
            先通知现场停机和隔离。提交后将停用本线全部离线授权，完全断网设备须电话通知。超时会告警，须审批才能复产。
          </p>
          <p v-if="chosen" class="lc-target">
            {{ chosen.name }} · {{ chosen.batch || "未开工" }} ·
            {{ risks.filter((r) => r.line === chosen?.id).length }} 项在处理风险
          </p>
        </template>
        <p v-if="['request', 'approve'].includes(draft.action)">
          请确认现场设备、物料、质量与人员条件，核对所有离线授权已交账。
        </p>
        <label
          >现场记录<textarea
            aria-label="现场记录"
            v-model="note"
            required
            minlength="4"
            maxlength="300"
            rows="3"
            placeholder="记录停线原因、处置措施或复核依据，至少 4 字"
          ></textarea>
        </label>
        <div class="lc-flex">
          <button
            type="button"
            class="btn"
            :disabled="busy"
            @click="draft = undefined"
          >
            取消
          </button>
          <button
            :class="draft.action === 'stop' ? 'lc-danger' : 'primary'"
            :disabled="
              !allowed ||
              note.trim().length < 4 ||
              (draft.action === 'stop' && !chosen)
            "
          >
            {{ labels[draft.action] }}
          </button>
        </div>
      </form>
      <template v-if="board">
        <div v-if="!ticket && !history" class="lc-stats">
          <div>
            停线中<b>{{ stops.length }}</b>
          </div>
          <div>
            待复产审批<b>{{ pending }}</b>
          </div>
          <div>
            处置超时<b>{{ overdue }}</b>
          </div>
        </div>
        <p v-if="!board.items.length && !draft" class="lc-empty">
          {{
            ticket
              ? "找不到对应停线单"
              : history
                ? "暂无复产历史"
                : "当前范围没有停线中的产线"
          }}
        </p>
        <div v-for="s in board.items" :key="s.id" class="lc-card">
          <div class="lc-flex">
            <strong>#{{ s.id }} · {{ s.name }}</strong>
            <span class="lc-tag" :class="{ ok: s.resumed }">{{
              s.resumed ? "已复产" : s.applicant ? "待复产审批" : "停线整改中"
            }}</span>
            <b class="lc-late" v-if="s.overdue">超时</b>
            <button
              v-if="!ticket"
              class="link"
              :disabled="busy"
              @click="navigate(history, 0, s.id)"
            >
              查看与处置
            </button>
          </div>
          <p>{{ s.cause }} · {{ s.reason }}</p>
          <small
            >{{ s.batch || "未开工" }} · 责任人 {{ s.owner }} · 已停
            {{ s.minutes }} 分钟</small
          >
          <p>
            <small
              >{{ date(s.opened) }} 停线 ·
              {{
                s.resumed ? date(s.resumed) + " 复产" : "限时至 " + date(s.due)
              }}</small
            >
          </p>
          <p v-if="s.applicant">
            申请人 {{ s.applicant }}
            {{ s.reviewer ? " · 审批人 " + s.reviewer : "" }}
          </p>
          <template v-if="ticket && !s.resumed">
            <div class="lc-block" v-if="intersects(s)">
              <strong>复产前须处理</strong>
              <p
                v-for="r in risks.filter((x) => x.line === s.line)"
                :key="r.kind + r.ref"
              >
                {{ r.kind }} · {{ r.summary }} · {{ r.ref }}
                <button
                  v-if="r.kind === '物料冻结' && freezeVisible"
                  class="link"
                  @click="openFreeze"
                >
                  查看冻结单
                </button>
              </p>
            </div>
            <p v-else class="lc-clear">
              <ShieldCheck :size="17" /> 系统未发现未结风险，请现场复核。
            </p>
            <div class="lc-flex" v-if="allowed && !draft">
              <template v-if="!s.applicant && board.manage">
                <template v-if="s.owner === user">
                  <button class="btn" @click="begin('progress', s)">
                    记录整改
                  </button>
                  <button
                    class="primary"
                    :disabled="intersects(s)"
                    @click="begin('request', s)"
                  >
                    申请复产
                  </button>
                </template>
                <button v-else class="btn" @click="begin('takeover', s)">
                  接管处置
                </button>
              </template>
              <button
                v-if="s.applicant === user && board.manage"
                class="btn"
                @click="begin('withdraw', s)"
              >
                撤回申请
              </button>
              <template
                v-if="s.applicant && s.applicant !== user && board.review"
              >
                <button class="btn" @click="begin('reject', s)">
                  驳回申请
                </button>
                <button
                  class="primary"
                  :disabled="intersects(s)"
                  @click="begin('approve', s)"
                >
                  批准复产
                </button>
              </template>
            </div>
          </template>
        </div>
        <div v-if="!ticket && !history && sources.length" class="lc-card">
          <div class="lc-flex">
            <TriangleAlert :size="18" /><strong
              >现场风险 · {{ risks.length }} 项</strong
            >
          </div>
          <p>
            <small
              >由授权人员判断是否需要整线停产。风险解除后仍须独立复产审批。</small
            >
          </p>
          <div
            class="lc-risk"
            v-for="r in risks"
            :key="r.kind + r.ref + r.line"
          >
            <div>
              <b>{{ r.line }} 号线 · {{ r.kind }}</b
              >　{{ r.summary }}<br /><small>{{ r.ref }}</small>
            </div>
            <button
              v-if="
                allowed &&
                board.manage &&
                !draft &&
                available.some((l) => l.id === r.line)
              "
              class="link"
              @click="begin('stop', r)"
            >
              发起停线
            </button>
          </div>
        </div>
        <div v-if="ticket && focus" class="lc-card">
          <strong>处置记录</strong>
          <div
            class="lc-entry"
            v-for="e in board.events.slice(0, 20)"
            :key="e.revision"
          >
            <b>{{ e.action }}</b> · {{ e.actor }}　<small
              >{{ e.shift }} · {{ date(e.created) }}</small
            >
            <p>{{ e.note }}</p>
            <details v-if="e.risks.length">
              <summary>当时有 {{ e.risks.length }} 项风险</summary>
              <p v-for="r in e.risks" :key="r.kind + r.ref">
                {{ r.kind }} · {{ r.summary }} · {{ r.ref }}
              </p>
            </details>
          </div>
          <button
            class="link"
            v-if="older"
            @click="navigate(history, 0, ticket)"
          >
            最新记录
          </button>
          <button
            class="link"
            v-if="board.events.length > 20"
            @click="navigate(history, 0, ticket, board.events[19].revision)"
          >
            更早记录
          </button>
        </div>
        <button class="link" v-if="before" @click="navigate(history)">
          回到第一页
        </button>
        <button
          class="link"
          v-if="board.more"
          @click="navigate(history, board.items.at(-1).id)"
        >
          下一页
        </button>
      </template>
    </dialog>
  </Teleport>
</template>
<style scoped>
.lc-banner,
.lc-flex,
.lc-risk,
.lc-clear {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}
.lc-banner {
  background: white;
  padding: 10px 14px;
  border: 1px solid #dfe7ea;
  border-radius: 10px;
  color: #314d63;
  margin-bottom: 12px;
}
.lc-banner .link,
.lc-flex .link,
.lc-danger {
  margin-left: auto;
}
.lc-banner.halt,
.lc-block {
  background: #fff3ea;
  border-color: #f1c6a7;
  color: #993a17;
}
.lc {
  border: 0;
  border-radius: 18px;
  width: min(780px, 94vw);
  max-height: 89dvh;
  padding: 0 22px 22px;
  color: #243e54;
  overflow-wrap: anywhere;
}
.lc::backdrop {
  background: #0b233963;
}
.lc-top {
  position: sticky;
  top: 0;
  background: white;
  padding: 16px 0 10px;
  border-bottom: 1px solid #e0e8ee;
  z-index: 1;
}
.lc h2 {
  font-size: 20px;
  margin: 0 auto 0 0;
}
.lc-tools {
  margin-top: 10px;
}
.lc-tools button,
.lc-tools select {
  padding: 8px 12px;
}
.lc .sel,
.lc-clear {
  color: #04776d;
  background: #e7f6f2;
  border-radius: 8px;
}
.lc-danger {
  border: 0;
  background: #ad3b1d;
  color: white;
  border-radius: 8px;
  padding: 10px 16px;
  font-weight: 600;
}
.lc-card,
.lc-edit {
  border: 1px solid #dce5eb;
  padding: 16px;
  border-radius: 12px;
  margin: 14px 0;
}
.lc-edit {
  background: #f5f8fa;
}
.lc-edit label {
  display: block;
  margin: 12px 0 6px;
}
.lc-edit textarea,
.lc-edit select,
.lc-edit input {
  display: block;
  width: 100%;
  margin: 5px 0;
}
.lc p {
  margin: 7px 0;
  line-height: 1.6;
}
.lc small,
.lc-empty {
  color: #526d81;
}
.lc-tag {
  background: #fff0dc;
  color: #9c481a;
  padding: 4px 10px;
  font-weight: 600;
  border-radius: 7px;
}
.lc-tag.ok {
  background: #e6f5ef;
  color: #08735b;
}
.lc-late {
  color: #b23220;
}
.lc-grid,
.lc-stats {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 12px;
}
.lc-stats {
  margin: 14px 0;
}
.lc-stats div {
  background: #eff5f7;
  color: #486075;
  border-radius: 10px;
  padding: 14px;
}
.lc-stats b {
  display: block;
  margin-top: 6px;
  font-size: 22px;
  color: #1b354b;
}
.lc-risk,
.lc-entry {
  border-top: 1px solid #e0e8ee;
  padding: 12px 0 4px;
  margin-top: 12px;
  justify-content: space-between;
}
.lc-risk div {
  min-width: 0;
}
.lc-clear,
.lc-block {
  border-radius: 8px;
  padding: 10px;
}
.lc-target {
  color: #993a17;
  font-weight: 600;
}
@media (max-width: 560px) {
  .lc {
    padding: 0 12px 12px;
  }
  .lc-grid {
    grid-template-columns: 1fr;
    gap: 0;
  }
  .lc-stats {
    gap: 5px;
  }
  .lc-stats div {
    padding: 8px;
  }
  .lc-card,
  .lc-edit {
    padding: 12px;
  }
  .lc-tools {
    gap: 4px;
  }
  .lc-tools select {
    max-width: 112px;
  }
  .lc-tools button,
  .lc-tools select {
    padding: 7px;
  }
  .lc {
    font-size: 13px;
  }
}
</style>
