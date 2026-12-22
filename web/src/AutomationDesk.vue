<script setup lang="ts">
import { ref, computed, onMounted, onBeforeUnmount, watch } from "vue";
import {
  Workflow,
  Play,
  Send,
  Bell,
  Timer,
  FileSpreadsheet,
  ShieldCheck,
  GitBranch,
  Plus,
  ArrowUp,
  ArrowDown,
  Trash2,
  RefreshCw,
  Clock3,
  ChevronDown,
  GripVertical,
  Pause,
  History,
  ClipboardList,
  CalendarClock,
  Check,
  Search,
} from "lucide-vue-next";
import { type Row, request, date } from "./api";
import ExtensionForm from "./ExtensionForm.vue";
const props = defineProps<{ offline: boolean; shortcut?: Row }>();
const emit = defineEmits(["go"]);
const empty = () => ({
  approval: "",
  version: 0,
  amount: "",
  show: [],
  steps: [{ kind: "通知", text: "流程已完成" }],
});
const base = () => ({
  name: "每日工作提醒",
  trigger: "每日",
  hour: 9,
  form: "",
  formVersion: 0,
  condition: null,
  yes: empty(),
  no: null,
});
const data = ref<Row>({
  flows: [],
  forms: [],
  approvals: [],
  reports: [],
  runs: [],
  history: [],
});
const plan = ref<Row>(base()),
  code = ref("DAILY"),
  active = ref(""),
  original = ref(""),
  revision = ref(0);
const tab = ref("流程设计"),
  branch = ref("yes"),
  section = ref("触发"),
  index = ref(0),
  drag = ref(-1);
const error = ref(""),
  ok = ref(""),
  busy = ref(false),
  loaded = ref(false),
  filter = ref(""),
  query = ref(""),
  pages = ref<number[]>([]);
const note = ref(""),
  dialog = ref<HTMLDialogElement>(),
  operation = ref(""),
  target = ref<Row>(),
  sample = ref<Row>({}),
  preview = ref<Row>();
const labels: Row = {
  publish: "发布流程",
  pause: "暂停流程",
  today: "执行今日计划",
  retry: "重试失败步骤",
  stop: "终止任务",
};
const clone = (x: Row) => JSON.parse(JSON.stringify(x));
const current = computed(() =>
  data.value.flows.find((f: Row) => f.code === active.value),
);
const form = computed(() =>
  data.value.forms.find((f: Row) => f.code === plan.value.form),
);
const trail = ref<string[]>([]);
const node = computed<Row>(() =>
  trail.value.reduce((n: Row, b) => n[b].fork, plan.value),
);
const path = computed<Row>(() => node.value[branch.value]);
function trace(route: string) {
  return [...route].map((s) => (s === "Y" ? "主分支" : "否则分支")).join(" → ");
}
function freshCondition() {
  const f = form.value.fields[0];
  return { field: f.key, op: "等于", value: f.options?.[0] || "" };
}
function down(b: string) {
  const parent = node.value;
  if (!parent[b].fork)
    parent[b] = {
      steps: [],
      version: 0,
      fork: {
        condition: { ...freshCondition(), join: "全部", extra: [] },
        yes: parent[b],
        no: empty(),
      },
    };
  trail.value.push(b);
  selectNode("条件");
}
function up() {
  const b = trail.value.pop()!;
  selectNode("条件", b);
}
function addTest() {
  const c = node.value.condition;
  c.join ||= "全部";
  (c.extra ??= []).push(freshCondition());
}

const step = computed<Row>(() => path.value?.steps[index.value]);
const yesNo = computed(() => (node.value.condition ? ["yes", "no"] : ["yes"]));
const approval = computed(() =>
  data.value.approvals.find((a: Row) => a.kind === path.value?.approval),
);
const field = computed(() =>
  form.value?.fields.find((f: Row) => f.key === node.value.condition?.field),
);
const icons: Row = { 通知: Bell, 等待: Timer, 报表: FileSpreadsheet };
const stats = [
  ["active", "启用流程"],
  ["today", "今日触发"],
  ["waiting", "等待审批"],
  ["failed", "执行失败"],
];
const message = computed(() =>
  plan.value.trigger === "每日" ? "计划发布人" : "表单提交人",
);
const sig = () => JSON.stringify([code.value, plan.value]);
const dirty = computed(() => !!original.value && sig() !== original.value);
const mismatch = computed(
  () => !!current.value && current.value.revision !== revision.value,
);
function canLeave() {
  return !dirty.value || confirm("离开会丢弃尚未发布的修改，继续吗？");
}
function warn(e: BeforeUnloadEvent) {
  if (dirty.value) {
    e.preventDefault();
    e.returnValue = "";
  }
}
defineExpose({ canLeave });
function setPlan(spec: Row, key: string, rev: number) {
  trail.value = [];
  plan.value = clone(spec);
  code.value = key;
  revision.value = rev;
  section.value = "触发";
  branch.value = "yes";
  index.value = 0;
  original.value = sig();
  sample.value = {};
  preview.value = undefined;
}
function reset() {
  filter.value = "";
  query.value = "";
  pages.value = [];
}
async function refresh(key = active.value, replace = false) {
  if (props.offline || busy.value) return;
  busy.value = true;
  error.value = "";
  try {
    const args = new URLSearchParams({
      flow: key,
      status: filter.value,
      q: query.value,
    });
    if (pages.value.length) args.set("before", String(pages.value.at(-1)));
    const r = await request("automation?" + args);
    data.value = r;
    loaded.value = true;
    if (replace) {
      active.value = key;
      if (current.value)
        setPlan(current.value.spec, key, current.value.revision);
      else setPlan(base(), "DAILY", 0);
    }
  } catch (e: any) {
    error.value = e.message;
  } finally {
    busy.value = false;
  }
}
function select(key: string, view = "流程设计") {
  if (!canLeave()) return;
  reset();
  ok.value = "";
  tab.value = view;
  refresh(key, true);
}
function selectNode(label: string, b = "yes", j = 0) {
  section.value = label;
  branch.value = b;
  index.value = j;
}
function switchTrigger() {
  trail.value = [];
  const x = plan.value;
  x.form = "";
  x.formVersion = 0;
  x.condition = null;
  x.no = null;
  x.yes = empty();
  if (x.trigger === "表单" && data.value.forms.length) {
    x.form = data.value.forms[0].code;
    changeForm();
  }
  selectNode("触发");
}
function changeForm() {
  trail.value = [];
  plan.value.formVersion = form.value?.version || 0;
  plan.value.condition = null;
  plan.value.no = null;
  plan.value.yes = empty();
  sample.value = {};
  selectNode("触发");
}
function toggleCondition() {
  const x = node.value;
  if (trail.value.length) {
    if (!confirm("移除此层条件，仅保留本层主分支，继续吗？")) return;
    const b = trail.value.pop()!;
    node.value[b] = x.yes;
    selectNode("条件");
    return;
  }
  if (x.condition) {
    if (!confirm("移除条件将只保留主分支，继续吗？")) return;
    if (x.yes.fork) Object.assign(x, x.yes.fork);
    else {
      x.condition = null;
      x.no = null;
    }
    selectNode("触发");
  } else {
    const f = form.value?.fields[0];
    if (!f) return;
    x.condition = { field: f.key, op: "等于", value: f.options?.[0] || "" };
    x.no = empty();
    selectNode("条件");
  }
}
function bindApproval() {
  const a = path.value;
  a.version = approval.value?.version || 0;
  a.amount = "";
  a.show = [];
}
function add(b: string, kind: string) {
  const a = node.value[b].steps;
  if (a.length >= 8) return;
  a.push(
    kind === "等待"
      ? { kind, minutes: 5 }
      : kind === "报表"
        ? { kind, report: null, revision: 0 }
        : { kind, text: "请查看最新记录" },
  );
  selectNode("动作", b, a.length - 1);
}
function move(b: string, from: number, to: number) {
  const a = node.value[b].steps;
  if (from < 0 || to < 0 || to >= a.length || from >= a.length) return;
  a.splice(to, 0, a.splice(from, 1)[0]);
  selectNode("动作", b, to);
}
function describe(s: Row) {
  if (s.kind === "等待") return s.minutes + " 分钟";
  if (s.kind === "报表")
    return (
      (data.value.reports.find((r: Row) => r.id === s.report)?.name ||
        "请选择有效报表") + (s.revision ? " · V" + s.revision : "")
    );
  return s.text;
}
function summary(b: Row): string {
  if (b.fork)
    return "分流（" + summary(b.fork.yes) + " / " + summary(b.fork.no) + "）";
  return [
    b.approval,
    b.approval ? "批准后" : "",
    ...b.steps.map((x: Row) => x.kind),
  ]
    .filter(Boolean)
    .join(" → ");
}
function ask(op: string, run?: Row) {
  operation.value = op;
  note.value = "";
  target.value = run;
  dialog.value?.showModal();
}
async function apply() {
  const op = operation.value,
    t = target.value;
  if (busy.value || props.offline) return;
  busy.value = true;
  dialog.value?.close();
  ok.value = "";
  error.value = "";
  try {
    const c = t?.code || code.value;
    const result = await request("automation", {
      op,
      code: c,
      revision: t?.revision ?? revision.value,
      note: note.value,
      run: t?.id || 0,
      plan: op === "publish" ? plan.value : null,
    });
    ok.value = result.label + "成功 · " + c;
    busy.value = false;
    if (op === "publish" || op === "pause") {
      reset();
      await refresh(c, true);
    } else {
      if (op === "today") {
        reset();
        tab.value = "执行日志";
      }
      await refresh();
    }
  } catch (e: any) {
    error.value = e.message;
  } finally {
    busy.value = false;
  }
}
async function simulate() {
  busy.value = true;
  error.value = "";
  ok.value = "";
  preview.value = undefined;
  try {
    preview.value = await request("automation", {
      op: "test",
      code: code.value,
      revision: revision.value,
      plan: plan.value,
      values: sample.value,
    });
  } catch (e: any) {
    error.value = e.message;
  } finally {
    busy.value = false;
  }
}
function list(n = 0) {
  if (!n) pages.value = [];
  else if (n > 0) pages.value.push(data.value.runs[19].id);
  else pages.value.pop();
  refresh();
}
function view(t: string) {
  tab.value = t;
  error.value = "";
  ok.value = "";
  if (t !== "流程设计" && t !== "模拟运行") refresh();
}
function restore(v: Row) {
  if (!canLeave()) return;
  setPlan(v.spec, active.value, current.value.revision);
  original.value = "history";
  tab.value = "流程设计";
}
watch(
  [plan, sample, code],
  () => {
    preview.value = undefined;
  },
  { deep: true },
);
onMounted(() => {
  window.addEventListener("beforeunload", warn);
  if (props.shortcut?.flow) tab.value = "执行日志";
  refresh(props.shortcut?.flow || "", true);
});
onBeforeUnmount(() => window.removeEventListener("beforeunload", warn));
watch(
  () => props.offline,
  (v) => {
    if (!v && !loaded.value) refresh("", true);
  },
);
</script>
<template>
  <div class="auto-desk">
    <div class="spread47">
      <div class="inline47">
        <span class="glyph"><Workflow /></span>
        <div>
          <h2>自动化工作室</h2>
          <small>本厂流程 · 北京时间</small>
        </div>
      </div>
      <div class="inline47">
        <button :disabled="busy || offline" @click="select(active, tab)">
          <RefreshCw />刷新</button
        ><button @click="select('')"><Plus />新建流程</button>
      </div>
    </div>
    <div class="stats">
      <div v-for="[k, label] in stats" :key="k">
        <small>{{ label }}</small
        ><b>{{ data[k] ?? "—" }}</b>
      </div>
    </div>
    <p v-if="offline" class="danger">当前离线，恢复联网后才能查询或发布。</p>
    <p v-if="error" class="danger" role="alert">{{ error }}</p>
    <p v-if="ok" class="success" role="status">{{ ok }}</p>
    <div v-if="loaded" class="frame47" :inert="busy">
      <div class="library47">
        <strong>流程目录</strong>
        <button :class="{ chosen: !active }" @click="select('', '执行日志')">
          <History />全部执行记录
        </button>
        <button
          v-for="f in data.flows"
          :key="f.code"
          :class="{ chosen: f.code === active }"
          @click="select(f.code)"
        >
          <component :is="f.form ? ClipboardList : Clock3" /><span
            >{{ f.spec.name
            }}<small
              >{{ f.code }} · V{{ f.version }} ·
              {{ !f.enabled ? "暂停" : f.stale ? "需更新" : "启用" }}</small
            ></span
          >
        </button>
        <p v-if="!data.flows.length">发布后可在这里管理流程。</p>
      </div>
      <div class="main47">
        <div class="spread47">
          <div class="tabs47 inline47">
            <button
              v-for="t in ['流程设计', '模拟运行', '执行日志', '历史版本']"
              :key="t"
              :class="{ chosen: tab === t }"
              @click="view(t)"
            >
              {{ t }}
            </button>
          </div>
          <div class="inline47" v-if="tab === '流程设计'">
            <small v-if="dirty">未发布</small>
            <button
              v-if="current?.enabled && !current.form"
              :disabled="dirty || offline || mismatch"
              @click="ask('today')"
            >
              执行今日计划
            </button>
            <button
              v-if="current?.enabled"
              :disabled="dirty || offline || mismatch"
              @click="ask('pause')"
            >
              <Pause />暂停
            </button>
            <button
              class="primary47"
              :disabled="offline || mismatch"
              @click="ask('publish')"
            >
              <Send />发布流程
            </button>
          </div>
        </div>
        <p class="danger" v-if="mismatch">
          流程已被其他管理员更新，刷新后核对最新版本。
        </p>
        <p class="danger" v-if="current?.enabled && current.stale">
          绑定的表单已更新或停用，重新选择当前表单版本并发布前无法提交。
        </p>
        <template v-if="tab === '流程设计'">
          <div class="meta47">
            <label
              >流程编码<input
                :disabled="!!active"
                v-model.trim="code"
                maxlength="24"
                placeholder="如 CHECK47"
            /></label>
            <label
              >流程名称<input v-model.trim="plan.name" maxlength="40"
            /></label>
            <div>
              <small>当前版本</small
              ><strong>{{
                current
                  ? "V" +
                    current.version +
                    " · " +
                    (current.enabled ? "启用中" : "已暂停")
                  : "尚未发布"
              }}</strong>
            </div>
          </div>
          <div class="editor47">
            <div class="graph47">
              <button
                class="node47 start47"
                :class="{ picked: section === '触发' }"
                @click="selectNode('触发')"
              >
                <component
                  :is="plan.trigger === '每日' ? CalendarClock : ClipboardList"
                /><span
                  >{{ plan.trigger === "每日" ? "每日定时" : "表单提交"
                  }}<small>{{
                    plan.trigger === "每日"
                      ? String(plan.hour).padStart(2, "0") + ":00"
                      : (form?.title || "请选择表单") +
                        " · V" +
                        plan.formVersion
                  }}</small></span
                >
              </button>
              <template v-if="plan.trigger === '表单'">
                <ChevronDown class="connector" />
                <button
                  class="node47 start47 decision47"
                  :class="{ picked: section === '条件' }"
                  @click="
                    node.condition ? selectNode('条件') : toggleCondition()
                  "
                  :disabled="!form"
                >
                  <GitBranch /><span
                    >{{ node.condition ? "条件分支" : "添加条件分支"
                    }}<small v-if="node.condition"
                      >{{ field?.label }} {{ node.condition.op }}
                      {{ node.condition.value
                      }}{{
                        node.condition.extra?.length
                          ? " · " +
                            node.condition.join +
                            (node.condition.extra.length + 1) +
                            " 项"
                          : ""
                      }}</small
                    ></span
                  >
                </button>
              </template>
              <div class="level48" v-if="trail.length">
                <button @click="up">返回上层</button>
                <strong
                  >{{
                    trail
                      .map((b) => (b === "yes" ? "成立" : "否则"))
                      .join(" → ")
                  }}
                  · 第 {{ trail.length + 1 }} 层</strong
                >
              </div>
              <div class="routes47" :class="{ forked: node.condition }">
                <div class="route47" v-for="b in yesNo" :key="b">
                  <em>{{
                    b === "no"
                      ? "否则"
                      : node.condition
                        ? "条件成立"
                        : "执行路径"
                  }}</em>
                  <button
                    v-if="node[b].fork"
                    class="node47 decision47"
                    @click="down(b)"
                  >
                    <GitBranch /><span
                      >进入下层<small>{{ summary(node[b]) }}</small></span
                    >
                  </button>
                  <template v-else>
                    <template v-if="plan.trigger === '表单'">
                      <button
                        class="node47 approval47"
                        :class="{ picked: section === '审批' && branch === b }"
                        @click="selectNode('审批', b)"
                      >
                        <ShieldCheck /><span
                          >{{ node[b].approval || "绑定审批"
                          }}<small>{{
                            node[b].approval
                              ? "V" + node[b].version + " · 批准后继续"
                              : "可选 · 不审批直接执行"
                          }}</small></span
                        >
                      </button>
                    </template>
                    <template v-for="(s, j) in node[b].steps" :key="j">
                      <ChevronDown class="connector" />
                      <button
                        class="node47"
                        :class="{
                          picked:
                            section === '动作' &&
                            branch === b &&
                            index === Number(j),
                        }"
                        draggable="true"
                        @dragstart="
                          branch = b;
                          drag = Number(j);
                        "
                        @dragend="drag = -1"
                        @dragover.prevent
                        @drop.prevent="branch === b && move(b, drag, Number(j))"
                        @click="selectNode('动作', b, Number(j))"
                      >
                        <component :is="icons[s.kind]" /><span
                          >{{ Number(j) + 1 }} · {{ s.kind
                          }}<small>{{ describe(s) }}</small></span
                        ><GripVertical class="grip" />
                      </button>
                    </template>
                    <div class="tools47 inline47">
                      <button
                        v-for="(icon, k) in icons"
                        :key="k"
                        :disabled="node[b].steps.length >= 8"
                        @click="add(b, String(k))"
                      >
                        <Plus />{{ k }}
                      </button>
                    </div>
                    <button
                      v-if="
                        node.condition &&
                        trail.length < 2 &&
                        form?.fields?.length
                      "
                      class="nest48"
                      @click="down(b)"
                    >
                      ＋ 添加下层判断
                    </button>
                  </template>
                </div>
              </div>
              <small>选择节点编辑属性，拖动动作调整顺序</small>
            </div>
            <div class="properties47">
              <strong>{{ section }}设置</strong>
              <template v-if="section === '触发'">
                <label
                  >触发方式<select
                    v-model="plan.trigger"
                    @change="switchTrigger"
                  >
                    <option value="表单">表单提交</option>
                    <option value="每日">每日定时</option>
                  </select></label
                >
                <template v-if="plan.trigger === '表单'">
                  <label
                    >绑定表单<select v-model="plan.form" @change="changeForm">
                      <option value="">请选择</option>
                      <option v-for="f in data.forms" :value="f.code">
                        {{ f.title }} · V{{ f.version }}
                      </option>
                    </select></label
                  >
                  <button
                    v-if="form && form.version !== plan.formVersion"
                    @click="changeForm"
                  >
                    更新至 V{{ form.version }} 并重设分支
                  </button>
                  <p>每张表单仅允许启用一个流程。调整绑定会重置条件和动作。</p>
                  <button @click="emit('go', 'extensions')">
                    前往表单工作室
                  </button>
                </template>
                <template v-else>
                  <label
                    >每日执行时间<select v-model="plan.hour">
                      <option v-for="n in 24" :value="n - 1">
                        {{ String(n - 1).padStart(2, "0") }}:00
                      </option>
                    </select></label
                  >
                  <p>
                    从下一次整点开始。手动执行和定时触发共用当天的执行记录。
                  </p>
                  <p v-if="current?.due">下次触发 {{ date(current.due) }}</p>
                </template>
              </template>
              <template v-else-if="section === '条件'">
                <label
                  >判断字段<select
                    v-model="node.condition.field"
                    @change="
                      node.condition.value = '';
                      node.condition.op = '等于';
                    "
                  >
                    <option v-for="f in form?.fields" :value="f.key">
                      {{ f.label }}
                    </option>
                  </select></label
                >
                <label
                  >比较方式<select v-model="node.condition.op">
                    <option>等于</option>
                    <option>不等于</option>
                    <template v-if="field?.kind === '数字'"
                      ><option>大于</option>
                      <option>小于</option></template
                    >
                  </select></label
                >
                <label
                  >比较值<select
                    v-if="field?.kind === '单选'"
                    v-model="node.condition.value"
                  >
                    <option v-for="o in field.options">{{ o }}</option></select
                  ><input
                    v-else
                    :type="field?.kind === '日期' ? 'date' : 'text'"
                    maxlength="100"
                    v-model.trim="node.condition.value"
                /></label>
                <label v-if="node.condition.extra?.length"
                  >匹配方式
                  <select v-model="node.condition.join">
                    <option>全部</option>
                    <option>任一</option>
                  </select>
                </label>
                <div
                  class="test48"
                  v-for="(part, j) in node.condition.extra"
                  :key="j"
                >
                  <div class="level48">
                    <b>条件 {{ Number(j) + 2 }}</b
                    ><button @click="node.condition.extra.splice(j, 1)">
                      删除条件
                    </button>
                  </div>
                  <label
                    >附加字段<select
                      v-model="part.field"
                      @change="
                        part.op = '等于';
                        part.value = '';
                      "
                    >
                      <option v-for="f in form?.fields" :value="f.key">
                        {{ f.label }}
                      </option>
                    </select></label
                  >
                  <label
                    >附加比较<select v-model="part.op">
                      <option>等于</option>
                      <option>不等于</option>
                      <template
                        v-if="
                          form?.fields.find((f: Row) => f.key === part.field)
                            ?.kind === '数字'
                        "
                        ><option>大于</option>
                        <option>小于</option></template
                      >
                    </select></label
                  >
                  <label
                    >附加值<select
                      v-if="
                        form?.fields.find((f: Row) => f.key === part.field)
                          ?.kind === '单选'
                      "
                      v-model="part.value"
                    >
                      <option
                        v-for="value in form.fields.find(
                          (f: Row) => f.key === part.field,
                        ).options"
                      >
                        {{ value }}
                      </option></select
                    ><input v-else v-model.trim="part.value" maxlength="100"
                  /></label>
                </div>
                <button
                  v-if="(node.condition.extra?.length || 0) < 4"
                  @click="addTest"
                >
                  添加并列条件
                </button>
                <p>
                  空字段不匹配。每层最多 5 条条件，最多 3
                  层。添加下层后原动作保留在成立分支。
                </p>
                <button @click="toggleCondition">移除条件</button>
              </template>
              <template v-else-if="section === '审批'">
                <label
                  >审批模板<select
                    v-model="path.approval"
                    @change="bindApproval"
                  >
                    <option value="">无需审批</option>
                    <option v-for="a in data.approvals" :value="a.kind">
                      {{ a.kind }} · V{{ a.version }}
                    </option>
                  </select></label
                >
                <template v-if="path.approval">
                  <button
                    v-if="approval && approval.version !== path.version"
                    @click="bindApproval"
                  >
                    更新模板至 V{{ approval.version }}
                  </button>
                  <label
                    >金额来源<select v-model="path.amount">
                      <option value="">不涉及金额 · 0 元</option>
                      <option
                        v-for="f in form?.fields.filter(
                          (x: Row) => x.required && x.kind === '数字',
                        )"
                        :value="f.key"
                      >
                        {{ f.label }}
                      </option>
                    </select></label
                  >
                  <strong>提供给审批人的字段</strong>
                  <label class="tick47" v-for="f in form?.fields"
                    ><input
                      type="checkbox"
                      :value="f.key"
                      v-model="path.show"
                    />{{ f.label }}</label
                  >
                  <small>最多 8 个字段。驳回或撤销后停止后续动作。</small>
                </template>
                <p>沿用模板的会签、或签和超时催办。申请人不能是审批人。</p>
                <button @click="emit('go', 'workflow')">前往流程审批</button>
              </template>
              <template v-else-if="step">
                <div class="inline47">
                  <button
                    aria-label="上移"
                    :disabled="index === 0"
                    @click="move(branch, index, index - 1)"
                  >
                    <ArrowUp /></button
                  ><button
                    aria-label="下移"
                    :disabled="index === path.steps.length - 1"
                    @click="move(branch, index, index + 1)"
                  >
                    <ArrowDown /></button
                  ><button
                    aria-label="删除动作"
                    @click="
                      path.steps.splice(index, 1);
                      selectNode('触发');
                    "
                  >
                    <Trash2 />移除
                  </button>
                </div>
                <template v-if="step.kind === '通知'">
                  <label
                    >站内消息<input v-model.trim="step.text" maxlength="100"
                  /></label>
                  <p>发送给{{ message }}，请勿包含密码或敏感信息。</p>
                </template>
                <template v-else-if="step.kind === '等待'">
                  <label
                    >等待分钟<input
                      type="number"
                      v-model.number="step.minutes"
                      min="1"
                      max="43200"
                  /></label>
                  <p>最长 30 天。等待后还需安排动作。</p>
                </template>
                <template v-else>
                  <label
                    >我的报表<select
                      v-model="step.report"
                      @change="
                        step.revision =
                          data.reports.find((x: Row) => x.id === step.report)
                            ?.revision || 0
                      "
                    >
                      <option :value="null">请选择</option>
                      <option v-for="r in data.reports" :value="r.id">
                        {{ r.name }} · V{{ r.revision }}
                      </option>
                    </select></label
                  >
                  <p>
                    按已保存的查询范围生成快照，仅投递给发布人。报表改版后请重新选择并发布。
                  </p>
                </template>
              </template>
            </div>
          </div>
        </template>
        <div v-else-if="tab === '模拟运行'" class="paper47">
          <h2>{{ plan.name }} · 路径预览</h2>
          <p>
            验证字段和条件，不创建审批单、不投递消息或报表。实际提交还会核对申请人与审批权限。
          </p>
          <ExtensionForm
            v-if="form && plan.trigger === '表单'"
            :spec="form"
            :values="sample"
          />
          <button :disabled="offline" class="primary47" @click="simulate">
            <Play />验证路径
          </button>
          <div v-if="preview" class="success">
            <strong
              >{{ trace(preview.route) }} · {{ summary(preview.path) }}</strong
            >
            <p v-if="preview.path.approval">审批金额 {{ preview.amount }} 元</p>
          </div>
        </div>
        <div v-else-if="tab === '执行日志'" class="paper47">
          <div class="inline47">
            <strong>{{ active || "全部流程" }}</strong>
            <select aria-label="运行状态" v-model="filter" @change="list()">
              <option value="">全部状态</option>
              <option
                v-for="s in [
                  '待审批',
                  '待执行',
                  '等待中',
                  '已完成',
                  '已驳回',
                  '已撤销',
                  '重试中',
                  '失败',
                  '已终止',
                ]"
              >
                {{ s }}
              </option>
            </select>
            <input
              v-model="query"
              maxlength="96"
              placeholder="单号、账号或流程编码"
              @keyup.enter="list()"
            /><button @click="list()"><Search />查询日志</button>
          </div>
          <p v-if="!data.runs.length">暂无执行记录</p>
          <details
            v-for="r in data.runs.slice(0, 20)"
            :key="r.id"
            class="run47"
          >
            <summary>
              <em :class="{ bad47: r.state === '失败' }">{{ r.state }}</em>
              {{ r.name }} · V{{ r.version }}　{{ r.event }}　<small
                >#{{ r.id }} · {{ date(r.created) }}</small
              >
            </summary>
            <p>
              {{ r.actor }} · {{ trace(r.route || (r.matched ? "Y" : "N")) }} ·
              {{ r.step }} 个动作已执行
              <span v-if="r.due"> · 下次执行 {{ date(r.due) }}</span>
            </p>
            <p v-if="r.ticket">
              审批 {{ r.ticket }} · {{ r.approval }}
              {{ r.state === "待审批" ? " · 截止 " + date(r.deadline) : "" }}
              {{ r.reminded ? " · 已超时催办" : "" }}
            </p>
            <div class="line47" v-for="h in r.logs" :key="h.id">
              <small>{{ date(h.at) }} · {{ h.actor }}</small
              ><span
                >{{ h.step ? "步骤 " + h.step : "触发" }} · {{ h.detail }}</span
              >
            </div>
            <div class="inline47" v-if="r.state === '失败'">
              <button :disabled="offline" @click="ask('retry', r)">
                重试失败步骤</button
              ><button :disabled="offline" @click="ask('stop', r)">
                终止任务
              </button>
            </div>
          </details>
          <div class="inline47">
            <button :disabled="!pages.length" @click="list(-1)">上一页</button
            >第 {{ pages.length + 1 }} 页<button
              :disabled="data.runs.length <= 20"
              @click="list(1)"
            >
              下一页
            </button>
          </div>
        </div>
        <div v-else class="paper47">
          <p v-if="!data.history.length">选择已发布流程查看最近 30 个版本。</p>
          <div class="run47" v-for="v in data.history" :key="v.version">
            <div class="spread47">
              <strong>V{{ v.version }} · {{ v.spec.name }}</strong
              ><button @click="restore(v)">载入此版本</button>
            </div>
            <p>{{ v.publisher }} · {{ date(v.created) }} · {{ v.note }}</p>
            <p>
              {{ v.spec.form || "每日 " + v.spec.hour + " 时" }} ·
              {{ summary(v.spec.yes) }}
            </p>
            <p v-if="v.spec.no">否则 · {{ summary(v.spec.no) }}</p>
          </div>
        </div>
      </div>
    </div>
    <dialog ref="dialog">
      <form @submit.prevent="apply">
        <h2>{{ labels[operation] }}</h2>
        <p>
          {{ target?.code || code }}
          {{ target ? " · 执行 #" + target.id : plan.name }}
        </p>
        <p v-if="operation === 'publish'">
          发布后新触发使用本版本。已启动的任务沿用原方案。
        </p>
        <p v-if="operation === 'pause'">
          暂停只阻止新触发，表单将可直接登记。已有审批和任务继续执行。
        </p>
        <label
          >操作说明<textarea
            v-model.trim="note"
            maxlength="200"
            rows="3"
            required
            placeholder="请填写至少 4 个字"
          />
        </label>
        <div class="inline47">
          <button type="button" @click="dialog?.close()">取消</button
          ><button
            class="primary47"
            :disabled="note.length < 4 || busy || offline"
          >
            确认{{ labels[operation] }}
          </button>
        </div>
      </form>
    </dialog>
  </div>
</template>
<style scoped>
.level48 {
  display: flex;
  gap: 12px;
  align-items: center;
  justify-content: center;
  font-size: 13px;
  color: #146858;
  margin-top: 8px;
}
.test48 {
  display: grid;
  gap: 8px;
  border-top: 1px solid #dce5e8;
  padding-top: 10px;
}
.auto-desk button.nest48 {
  margin-top: 10px;
  border-style: dashed;
  color: #127660;
  font-size: 12px;
}

.auto-desk {
  --edge: #dce5ed;
  --primary: #007962;
  --sub: #e8f7f2;
  display: flex;
  flex-direction: column;
  gap: 16px;
  color: #203950;
  overflow-wrap: anywhere;
}
.auto-desk svg {
  width: 16px;
  height: 16px;
  flex-shrink: 0;
}
.spread47,
.inline47,
.auto-desk button {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}
.spread47 {
  justify-content: space-between;
}
.glyph {
  width: 43px;
  height: 43px;
  border-radius: 11px;
  background: #037c68;
  color: white;
  display: grid;
  place-items: center;
}
.glyph svg {
  width: 23px;
  height: 23px;
}
.auto-desk button {
  justify-content: center;
  font-size: 13px;
  font-weight: 550;
  background: white;
  min-height: 35px;
  padding: 7px 11px;
  border: 1px solid var(--edge);
  border-radius: 8px;
}
.auto-desk button:hover:not(:disabled),
.auto-desk button.chosen {
  background: var(--sub);
  border-color: #b3ded1;
  color: var(--primary);
}
.auto-desk button.primary47 {
  background: var(--primary);
  color: white;
  border-color: var(--primary);
}
.auto-desk button.primary47:hover:not(:disabled) {
  background: #045b50;
  color: white;
}
.stats {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: 12px;
}
.stats div {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  background: white;
  border: 1px solid var(--edge);
  border-radius: 11px;
  padding: 10px 18px;
}
.stats b {
  font-size: 22px;
  color: #147460;
  font-variant-numeric: tabular-nums;
}
.stats div:last-child b {
  color: #b56029;
}
.stats small {
  font-size: 13px;
  color: #567086;
}
.frame47 {
  display: grid;
  grid-template-columns: 192px minmax(0, 1fr);
  align-items: start;
  gap: 14px;
}
.library47,
.main47,
.paper47,
.properties47,
.auto-desk form {
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 14px;
}
.library47,
.main47 {
  background: white;
  border: 1px solid var(--edge);
  border-radius: 13px;
  padding: 16px;
}
.library47 {
  gap: 6px;
  padding: 12px;
}
.library47 strong {
  padding: 4px 7px;
}
.library47 button,
.graph47 .node47 {
  text-align: left;
  justify-content: flex-start;
  flex-wrap: nowrap;
  padding: 10px;
  gap: 10px;
}
.library47 button {
  border-color: transparent;
}
.auto-desk small {
  display: block;
  font-weight: 400;
}
.auto-desk p {
  font-size: 13px;
}
.auto-desk .danger,
.success {
  padding: 11px 14px;
  border-radius: 10px;
  background: #fff0e4;
  color: #9b411f;
}
.success {
  background: var(--sub);
  color: var(--primary);
}
.tabs47 {
  background: #f2f6f8;
  padding: 4px;
  gap: 3px;
  border-radius: 10px;
}
.tabs47 button {
  background: none;
  border: 0;
  min-height: 31px;
  color: #59708a;
}
.tabs47 button.chosen {
  background: white;
  box-shadow: 0 1px 4px #1b354416;
}
.meta47 {
  display: grid;
  grid-template-columns: 1fr 1.5fr 1fr;
  gap: 14px;
  align-items: center;
}
.auto-desk :deep(label) {
  display: flex;
  flex-direction: column;
  min-width: 0;
  color: #526982;
  font-size: 13px;
  gap: 6px;
}
.auto-desk :deep(input:not([type="checkbox"])),
.auto-desk :deep(select),
.auto-desk :deep(textarea) {
  display: block;
  width: 100%;
  min-width: 0;
  padding: 8px 9px;
  color: #203950;
  border: 1px solid #d6e2ea;
  border-radius: 7px;
  background: white;
  font: inherit;
  min-height: 37px;
  resize: vertical;
}
.auto-desk .tick47 {
  flex-direction: row;
  align-items: center;
}
.tick47 input {
  width: 16px;
  height: 16px;
  accent-color: var(--primary);
}
.editor47 {
  display: grid;
  grid-template-columns: minmax(0, 1fr) 250px;
  border-top: 1px solid var(--edge);
  margin: 0 -16px -16px;
}
.graph47 {
  display: flex;
  flex-direction: column;
  align-items: center;
  padding: 21px 14px;
  min-width: 0;
  min-height: 480px;
  border-radius: 0 0 0 13px;
  background:
    radial-gradient(#d5e3ea 0.85px, transparent 1px) 0 0/14px 14px,
    #f4f8fb;
}
.graph47 .node47 {
  width: 100%;
  max-width: 290px;
  box-shadow: 0 2px 5px #172d4310;
  border-left: 3px solid #118971;
  min-height: 62px;
}
.node47 svg {
  color: #008572;
  width: 19px;
  height: 19px;
}
.node47 span {
  flex: 1;
  min-width: 0;
}
.node47 .grip {
  width: 15px;
  color: #91a9bd;
  cursor: grab;
}
.graph47 .approval47 {
  border-left-color: #7764bb;
}
.approval47 svg {
  color: #7764bb;
}
.graph47 .decision47 {
  border-left-color: #d99337;
}
.decision47 svg {
  color: #b07923;
}
.graph47 .picked {
  outline: 2px solid #55b9a4;
  outline-offset: 1px;
  background: #fafffd;
}
.graph47 .connector {
  width: 19px;
  height: 23px;
  color: #8aa6b6;
}
.routes47 {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 16px;
  width: 100%;
  position: relative;
  padding: 18px 0;
}
.routes47.forked {
  grid-template-columns: repeat(2, minmax(0, 1fr));
}
.route47 {
  position: relative;
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 1px;
}
.forked:before {
  content: "";
  position: absolute;
  top: 10px;
  height: 20px;
  left: calc(25% - 4px);
  right: calc(25% - 4px);
  border: 1px solid #a7c2d1;
  border-bottom: 0;
  border-radius: 9px 9px 0 0;
}
.route47 em,
.run47 em {
  padding: 3px 10px;
  border-radius: 7px;
  color: var(--primary);
  background: #def3eb;
  display: inline-block;
  font-size: 12px;
  font-weight: 600;
  font-style: normal;
  margin-bottom: 7px;
}
.route47:nth-child(2) em {
  background: #e5edf9;
  color: #406b99;
}
.tools47 {
  justify-content: center;
  gap: 4px;
  margin-top: 12px;
}
.tools47 button {
  padding: 4px 7px;
  font-size: 12px;
  min-height: 30px;
  border-style: dashed;
  gap: 3px;
}
.properties47 {
  border-left: 1px solid var(--edge);
  padding: 17px;
}
.paper47 {
  padding: 14px 3px;
}
.paper47 > .primary47 {
  align-self: flex-start;
}
.paper47 > .inline47 select,
.paper47 > .inline47 input {
  width: auto;
  max-width: 100%;
}
.run47 {
  border-top: 1px solid var(--edge);
  padding: 13px 0;
}
.run47 summary {
  cursor: pointer;
  font-weight: 600;
}
.run47 summary small {
  display: inline;
}
.run47 .bad47 {
  color: #a1452b;
  background: #fff0e4;
}
.line47 {
  padding: 9px 11px;
  border-left: 2px solid #71c4b6;
  margin: 8px;
  background: #f6fafc;
}
.auto-desk dialog {
  border: 0;
  width: min(92vw, 430px);
  padding: 23px;
  border-radius: 15px;
  color: inherit;
}
.auto-desk dialog::backdrop {
  background: #10273760;
}
.auto-desk form .inline47 {
  justify-content: flex-end;
}
@media (max-width: 1300px) {
  .frame47 {
    grid-template-columns: minmax(0, 1fr);
  }
  .library47 {
    flex-direction: row;
    align-items: center;
    flex-wrap: wrap;
    padding: 8px;
  }
  .library47 button {
    padding: 7px;
  }
}
@media (max-width: 950px) {
  .editor47 {
    grid-template-columns: 1fr;
  }
  .properties47 {
    border: 0;
  }
  .graph47 {
    min-height: 0;
  }
  .stats {
    grid-template-columns: 1fr 1fr;
    gap: 7px;
  }
  .stats div {
    padding: 6px 12px;
  }
  .meta47 {
    grid-template-columns: 1fr 1fr;
  }
  .meta47 div {
    grid-column: 1/-1;
  }
  .meta47 small {
    display: inline;
    margin-right: 7px;
  }
  .main47 {
    padding: 11px;
  }
  .editor47 {
    margin: 0 -11px -11px;
  }
  .graph47 {
    padding: 16px 8px;
  }
  .tabs47 button {
    font-size: 12px;
    padding: 5px 7px;
  }
  .route47 .node47 {
    gap: 4px;
    padding: 8px;
  }
  .node47 .grip {
    display: none;
  }
  .routes47 {
    gap: 9px;
  }
  .tools47 button {
    padding: 4px;
  }
  .tools47 svg {
    display: none;
  }
}
</style>
