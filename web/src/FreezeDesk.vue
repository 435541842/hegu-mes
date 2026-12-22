<script setup lang="ts">
import { nextTick, computed, ref, watch, onBeforeUnmount } from "vue";
import { ShieldAlert, X, RefreshCw } from "lucide-vue-next";
import { request, terminal, date, type Row } from "./api";
const props = defineProps<{
  onsite: boolean;
  offline: boolean;
  user: string;
  device: string;
  clock?: string;
  page: string;
}>();
const emit = defineEmits<{ changed: [] }>();
const dialog = ref<HTMLDialogElement>();
const board = ref<Row>({ rows: [] }),
  active = ref<Row[]>([]),
  error = ref(""),
  saving = ref(false);
const current = ref(0),
  history = ref(false),
  cursor = ref(0),
  eventBefore = ref(0),
  search = ref(""),
  lot = ref("");
const draft = ref<Row>(),
  note = ref(""),
  target = ref("");
const canWrite = computed(
  () => props.onsite && !props.offline && !saving.value,
);
const titles: Record<string, string> = {
  sign: "确认现场已停投",
  transfer: "交接待签任务",
  request: "申请解冻",
  reject: "驳回申请",
  release: "复核解冻",
};
let serial = 0;
const tasks = computed(() => active.value.reduce((n, s) => n + s.pending, 0));
function status(s: Row) {
  if (s.released) return "已解冻";
  if (s.pending) return (s.overdue ? "已超时 · " : "") + s.pending + " 项待签";
  if (s.unsettled) return s.unsettled + " 项待核账";
  return s.applicant ? "待独立复核" : "待申请解冻";
}
async function refresh() {
  if (props.offline) return;
  const seq = ++serial;
  try {
    const base = await request(
      dialog.value?.open ? "freezes" : "freezes?summary=true",
    );
    if (seq !== serial) return;
    active.value = base.rows;
    if (!dialog.value?.open) {
      error.value = "";
      return;
    }
    const query = new URLSearchParams({
      ticket: String(current.value),
      history: String(history.value),
      before: String(cursor.value),
      eventBefore: String(eventBefore.value),
      lot: lot.value,
    });
    const extra = current.value || history.value || cursor.value || lot.value;
    const result = extra ? await request("freezes?" + query) : base;
    if (seq !== serial) return;
    board.value = result;
  } catch (e: any) {
    if (seq === serial) {
      error.value = e.message || "签收进度刷新失败";
      if ([401, 403].includes(e.status)) {
        board.value = { rows: [] };
        active.value = [];
        draft.value = undefined;
      }
    }
  }
}
watch(
  () => [props.offline, props.clock],
  () => {
    if (!saving.value) void refresh();
  },
  { immediate: true },
);
const timer = setInterval(() => {
  if (!saving.value && !document.hidden) void refresh();
}, 15000);
onBeforeUnmount(() => {
  ++serial;
  clearInterval(timer);
});
function list(done = false, before = 0) {
  current.value = 0;
  cursor.value = before;
  history.value = done;
  eventBefore.value = 0;
  lot.value = search.value.trim();
  draft.value = undefined;
  error.value = "";
  board.value = { rows: [] };
  void refresh();
}
function show(ticket = 0, earlier = 0) {
  current.value = ticket;
  eventBefore.value = earlier;
  cursor.value = 0;
  history.value = false;
  search.value = lot.value = error.value = "";
  draft.value = undefined;
  board.value = { rows: [] };
  if (!dialog.value?.open) dialog.value?.showModal();
  void refresh();
}
defineExpose({ show });
function begin(s: Row, action: string, t?: Row) {
  error.value = note.value = target.value = "";
  draft.value = {
    description: t
      ? t.line +
        " 线 · " +
        t.station +
        " · " +
        t.device +
        " / " +
        t.batch +
        " / " +
        t.material_lot
      : "",
    id: crypto.randomUUID(),
    action,
    ticket: s.id,
    revision: s.revision,
    task: t?.id || 0,
    lot: s.lot,
    device: props.device,
  };
  void nextTick(() =>
    dialog.value
      ?.querySelector<HTMLElement>(
        ".confirm-stop input, .confirm-stop textarea",
      )
      ?.focus(),
  );
}
async function submit() {
  const d = draft.value;
  if (!d || !canWrite.value || !note.value.trim()) return;
  saving.value = true;
  error.value = "";
  try {
    if (d.action === "release")
      await request("actions/freeze", {
        id: d.id,
        ticket: d.ticket,
        revision: d.revision,
        device: d.device,
        terminal,
        lot: d.lot,
        value: false,
        note: note.value,
      });
    else
      await request("freezes", {
        id: d.id,
        action: d.action,
        ticket: d.ticket,
        revision: d.revision,
        task: d.task,
        device: d.device,
        note: note.value,
        target: target.value,
      });
    draft.value = undefined;
    emit("changed");
    show(d.ticket);
  } catch (e: any) {
    error.value = e.message || "结果未知，请核对处置记录后再操作";
    if (e.status === 409) {
      draft.value = undefined;
      await refresh();
    }
  } finally {
    saving.value = false;
  }
}
</script>
<template>
  <div
    class="stop-strip"
    v-if="
      active.length ||
      error ||
      ['feed', 'stock', 'reports', 'shifts', 'qc'].includes(page)
    "
    :class="{ live: active.length || error }"
  >
    <ShieldAlert :size="19" />
    <strong v-if="active.length" role="alert"
      >现场冻结 · {{ active[0].lot }}{{ active.length > 1 ? " 等" : "" }} ·
      {{ tasks ? "立即停投，逐台签收" : "保持隔离" }}</strong
    >
    <span v-else>{{ error ? "冻结进度暂不可用" : "现场物料冻结" }}</span>
    <small>{{
      offline
        ? "断网请电话通知并在本机停用授权"
        : tasks
          ? "请同步电话或现场通知，已读不能代替签收"
          : ""
    }}</small>
    <button class="link" @click="show()" :disabled="offline">签收与追溯</button>
  </div>
  <Teleport to="body">
    <dialog
      ref="dialog"
      class="stops"
      aria-label="现场冻结单"
      @cancel="saving && $event.preventDefault()"
    >
      <div class="stop-row">
        <h2>现场物料冻结</h2>
        <button
          class="plain"
          aria-label="刷新冻结单"
          @click="
            error = '';
            refresh();
          "
        >
          <RefreshCw :size="17" />
        </button>
        <button
          class="plain"
          aria-label="关闭冻结单"
          :disabled="saving"
          @click="dialog?.close()"
        >
          <X :size="20" />
        </button>
      </div>
      <form class="stop-row" @submit.prevent="list(history)">
        <button
          type="button"
          :class="!history && !current ? 'btn' : 'plain'"
          @click="list()"
          :disabled="saving"
        >
          处理中
        </button>
        <button
          type="button"
          :class="history ? 'btn' : 'plain'"
          @click="list(true)"
          :disabled="saving"
        >
          已解冻
        </button>
        <input
          v-model.trim="search"
          placeholder="源物料批号"
          maxlength="200"
          aria-label="冻结物料批号"
        />
        <button class="link" :disabled="saving">查询</button>
      </form>
      <p v-if="offline || !onsite" class="warning">
        {{
          offline
            ? "已断网，记录可能已过期，请电话确认并本机停投。"
            : "远程只读，须在厂内签收和复核。"
        }}
      </p>
      <p v-if="error" role="alert" class="warning">{{ error }}</p>
      <p v-if="!board.rows.length">暂无符合条件的冻结单</p>
      <article v-for="s in board.rows" :key="s.id">
        <div class="stop-row">
          <strong>#{{ s.id }} · {{ s.lot }}</strong>
          <b :class="{ hot: !s.released }">{{ status(s) }}</b>
          <button
            v-if="!current"
            class="link"
            @click="show(s.id)"
            :disabled="saving"
          >
            查看处置记录
          </button>
        </div>
        <p>{{ s.reason }}</p>
        <small
          >{{ s.actor }} 下发于 {{ date(s.issued) }} · 签收截止
          {{ date(s.due) }} · 已签 {{ s.targets - s.pending }} /
          {{ s.targets }}</small
        >
        <p v-if="!s.targets">无在产或离线设备，请核实仓内实物隔离。</p>
        <div v-for="t in s.tasks" :key="t.id" class="stop-task">
          <div>
            <b
              >任务 {{ t.id }} · {{ t.line }} 线 · {{ t.station }} ·
              {{ t.device }}</b
            >　{{ t.batch }} / {{ t.material_lot }}
            <p>
              {{
                t.signed_by
                  ? "已签收 · " + t.signed_by + " " + date(t.signed_at)
                  : "待签收 · " + (t.owner_login || "当班岗位")
              }}
            </p>
            <small v-if="t.reserved_ids.length"
              >{{ t.unsettled ? "待核账" : "已核账" }} ·
              {{ t.reserved_ids.join("、") }}</small
            >
          </div>
          <div v-if="canWrite && !t.signed_at && !draft" class="stop-row">
            <button
              class="link"
              v-if="board.lead"
              @click="begin(s, 'transfer', t)"
            >
              交接
            </button>
            <button
              class="btn"
              v-if="
                board.lead ||
                (board.feed &&
                  device === t.device &&
                  (!t.owner_login || t.owner_login === user))
              "
              @click="begin(s, 'sign', t)"
            >
              {{ board.lead ? "现场见证签收" : "停投签收" }}
            </button>
          </div>
        </div>
        <p v-if="s.applicant">
          申请人 {{ s.applicant }}
          {{ s.reviewer ? " · 复核人 " + s.reviewer : "" }}
        </p>
        <div
          class="stop-row"
          v-if="
            canWrite &&
            !s.released &&
            !draft &&
            s.tasks.length === s.targets &&
            !s.pending &&
            !s.unsettled
          "
        >
          <button
            v-if="!s.applicant && board.lead"
            class="btn"
            @click="begin(s, 'request')"
          >
            申请解冻
          </button>
          <template v-if="s.applicant && s.applicant !== user && board.quality">
            <button class="link" @click="begin(s, 'reject')">驳回</button>
            <button class="btn" @click="begin(s, 'release')">复核解冻</button>
          </template>
        </div>
        <form
          v-if="draft?.ticket === s.id"
          class="confirm-stop"
          @submit.prevent="submit"
        >
          <strong
            >{{ titles[draft!.action] }} · #{{ s.id }}
            {{ draft!.task ? "任务 " + draft!.task : "" }}</strong
          >
          <p v-if="draft!.action === 'sign'">
            {{ draft!.description
            }}<br />请到现场确认设备已停投、物料已隔离，并核实断网设备。签收后仍需单独核账。
          </p>
          <input
            v-if="draft!.action === 'transfer'"
            required
            v-model.trim="target"
            placeholder="接班人登录账号"
          />
          <textarea
            required
            v-model.trim="note"
            maxlength="200"
            placeholder="记录现场核实情况、交接或复核依据"
            aria-label="冻结处置说明"
          ></textarea>
          <div class="stop-row">
            <button
              type="button"
              class="plain"
              :disabled="saving"
              @click="draft = undefined"
            >
              取消
            </button>
            <button
              class="btn"
              :disabled="!canWrite || !note || s.revision !== draft!.revision"
            >
              提交{{ titles[draft!.action] }}
            </button>
            <span v-if="s.revision !== draft!.revision"
              >进度已更新，请取消后重新核实</span
            >
          </div>
        </form>
        <section v-if="current">
          <h3>处置记录</h3>
          <p v-for="e in s.events.slice(0, 20)" :key="e.seq">
            <small>{{ e.shift }} · {{ date(e.created) }} · {{ e.actor }}</small
            ><br />
            <b>{{ e.action }}</b> {{ e.task ? " · 任务 " + e.task : "" }}　{{
              e.note
            }}
          </p>
          <button class="link" v-if="eventBefore" @click="show(s.id)">
            最新记录
          </button>
          <button
            class="link"
            v-if="s.events.length > 20"
            @click="show(s.id, s.events[19].seq)"
          >
            更早记录
          </button>
        </section>
      </article>
      <button class="link" v-if="cursor" @click="list(history)">首页</button>
      <button
        class="link"
        v-if="board.more"
        @click="list(history, board.rows.at(-1).id)"
      >
        下一页
      </button>
    </dialog>
  </Teleport>
</template>
<style scoped>
.stop-strip,
.stop-row,
.stop-task {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}
.stop-strip {
  padding: 9px 14px;
  margin-bottom: 12px;
  background: #fff;
  border: 1px solid #dde5e9;
  border-radius: 10px;
  color: #43546a;
}
.stop-strip button,
.stop-task > .stop-row {
  margin-left: auto;
}
.live,
.confirm-stop {
  background: #fff5eb;
  color: #933516;
  border-color: #fdc99d;
}
.stops {
  width: min(810px, 94vw);
  max-height: 88dvh;
  border: none;
  padding: 22px;
  border-radius: 16px;
  color: #193047;
  overflow-wrap: anywhere;
}
.stops::backdrop {
  background: #14263570;
}
.stops h2 {
  font-size: 20px;
  margin: 0 auto 0 0;
}
.stops .stop-row {
  margin: 6px 0 12px;
}
.stops input {
  min-width: 110px;
  flex: 1;
}
.stops article {
  border: 1px solid #d6e0e6;
  border-radius: 12px;
  padding: 15px;
  margin-top: 12px;
}
.stops p {
  margin: 6px 0;
  line-height: 1.6;
}
.stops small {
  color: #556879;
}
.hot {
  color: #b43216;
}
.stop-task,
.stops section {
  border-top: 1px solid #e4eaee;
  margin-top: 12px;
  padding: 12px 0 0;
  justify-content: space-between;
}
.confirm-stop {
  padding: 14px;
  border-radius: 8px;
  margin-top: 10px;
}
.confirm-stop textarea,
.confirm-stop input {
  display: block;
  width: 100%;
  margin: 10px 0;
}
@media (max-width: 600px) {
  .stops {
    padding: 12px;
  }
  .stops article {
    padding: 10px;
  }
  .stops input {
    width: 100%;
  }
  .stop-strip {
    gap: 6px;
  }
}
</style>
