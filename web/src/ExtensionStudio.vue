<script setup lang="ts">
import { computed, ref, onMounted, onUnmounted, watch } from "vue";
import {
  Blocks,
  Plus,
  Save,
  Send,
  RefreshCcw,
  GripVertical,
  ArrowUp,
  ArrowDown,
  Trash2,
  ClipboardList,
  GitBranch,
  TextCursorInput,
  Hash,
  CalendarDays,
  ListChecks,
  AlignLeft,
  Check,
  Layers,
  ChevronRight,
} from "lucide-vue-next";
import { type Row, date, request } from "./api";
import PageDesigner from "./PageDesigner.vue";
import BusinessList from "./BusinessList.vue";
import ExtensionForm from "./ExtensionForm.vue";
const p = defineProps<{
  admin: boolean;
  onsite: boolean;
  offline: boolean;
  shortcut?: Row;
}>();
const kinds = [
  ["文本", TextCursorInput],
  ["数字", Hash],
  ["日期", CalendarDays],
  ["单选", ListChecks],
  ["多行", AlignLeft],
] as const;
const roles: Row = {
  leader: "生产主管",
  operator: "线长",
  worker: "操作员",
  warehouse: "仓管",
  qc: "质检",
  viewer: "厂长（只读）",
  data: "资料",
  buyer: "采购",
  finance: "财务",
  sales: "销售",
  mechanic: "维修",
  rd: "研发",
  hr: "人事",
};
const starter = () => ({
  title: "产线巡检记录",
  menu: "产线巡检",
  section: "现场管理",
  sort: 10,
  columns: 2,
  prefix: "XC",
  digits: 4,
  cycle: "每日",
  link: "无",
  roles: ["leader", "operator", "qc"],
  share: false,
  fields: [
    { key: "station", label: "巡检工位", kind: "文本", required: true },
    { key: "day", label: "检查日期", kind: "日期", required: true },
    {
      key: "temperature",
      label: "温度（℃）",
      kind: "数字",
      min: -50,
      max: 150,
    },
    {
      key: "result",
      label: "检查结果",
      kind: "单选",
      options: ["正常", "异常"],
      required: true,
    },
    { key: "memo", label: "异常说明", kind: "多行", wide: true },
  ],
  rules: [
    {
      field: "result",
      op: "等于",
      value: "异常",
      effect: "必填",
      target: "memo",
      message: "检查异常时请填写异常说明",
    },
  ],
});
const data = ref<Row>({ menus: [] }),
  design = ref<Row>(starter()),
  original = ref(""),
  active = ref(""),
  code = ref("INSPECT"),
  tab = ref("设计"),
  side = ref("配置"),
  selected = ref(0),
  drag = ref(-1),
  success = ref(""),
  error = ref(""),
  busy = ref(false),
  query = ref(""),
  pages = ref<number[]>([]),
  values = ref<Row>({}),
  reference = ref(""),
  selectedVersion = ref(0),
  note = ref(""),
  modal = ref<HTMLDialogElement>(),
  op = ref(""),
  defVersion = ref(0),
  pending = ref(""),
  stamp = ref(""),
  loaded = ref(false);
const sample = ref<Row>({});
const catalog = ref<HTMLDialogElement>(),
  keyword = ref("");
const applications = computed<Row[]>(() =>
  (data.value.apps || []).filter((x: Row) =>
    [x.menu, x.title, x.code, x.section].some((k) =>
      k.toLowerCase().includes(keyword.value.trim().toLowerCase()),
    ),
  ),
);
function launch(code: string) {
  if (busy.value || !canLeave()) return;
  catalog.value?.close();
  pages.value = [];
  query.value = "";
  load(code, "台账");
}

const form = computed(() => data.value.form),
  live = computed(() => form.value?.definition),
  field = computed(() => design.value.fields[selected.value]);
const signature = () => JSON.stringify([code.value, design.value]);
const dirty = computed(() => original.value !== signature());
const groups = computed(() => [
  ...new Set<string>(data.value.menus.map((x: Row) => x.section)),
]);
const options = computed(() => [
  ...(p.admin ? ["设计", "应用页面", "试填"] : []),
  ...(form.value?.enabled ? ["填写"] : []),
  ...(live.value ? ["台账"] : []),
  ...(p.admin && form.value ? ["版本"] : []),
]);
const templates = computed<Row[]>(() => data.value.templates || []);
const source = computed(() =>
  templates.value.find((x) => x.code === active.value),
);
const clone = (s: Row) => JSON.parse(JSON.stringify(s));
const fieldName = (key: string) =>
  design.value.fields.find((f: Row) => f.key === key)?.label || key;
const names: Row = {
  save: "保存草稿",
  publish: "发布版本",
  pause: "停用表单",
  rollback: "回滚发布",
  inherit: "继承模板",
  discard: "撤销草稿",
};
const changes = computed(() => {
  const other =
    (tab.value === "版本" ? data.value.snapshot : null) ||
    data.value.standard ||
    live.value;
  if (!other) return [];
  const labels: Row = {
    ...(data.value.head ? { share: "共享模板" } : {}),
    title: "标题",
    section: "分组",
    menu: "菜单",
    sort: "排序",
    columns: "列数",
    roles: "岗位",
    cycle: "周期",
    digits: "流水位数",
    prefix: "前缀",
    link: "关联业务",
    rules: "业务规则",
    page: "应用页面与录入权限",
  };
  const diff: string[] = [];
  const fmt = (x: any) =>
    typeof x === "object" ? JSON.stringify(x) : String(x);
  for (const k in labels)
    if (fmt(other[k]) !== fmt(design.value[k]))
      diff.push(
        labels[k] + " · " + fmt(other[k]) + " → " + fmt(design.value[k]),
      );
  for (const f of other.fields) {
    const now = design.value.fields.find((x: Row) => x.key === f.key);
    if (!now) diff.push("移除 · " + f.label);
    else
      for (const k of [
        "label",
        "kind",
        "min",
        "max",
        "options",
        "required",
        "wide",
      ])
        if (fmt(now[k] ?? "") !== fmt(f[k] ?? ""))
          diff.push(
            f.label +
              " · " +
              (
                {
                  label: "名称",
                  kind: "类型",
                  min: "下限",
                  max: "上限",
                  options: "选项",
                  required: "必填",
                  wide: "整行",
                } as Row
              )[k] +
              " " +
              fmt(f[k] ?? "—") +
              " → " +
              fmt(now[k] ?? "—"),
          );
  }
  for (const f of design.value.fields)
    if (!other.fields.some((x: Row) => x.key === f.key))
      diff.push("新增 · " + f.label);
  if (
    other.fields.map((x: Row) => x.key).join() !==
    design.value.fields.map((x: Row) => x.key).join()
  )
    diff.push("字段顺序或组成已变化");
  return diff;
});
function canLeave() {
  return (
    (!dirty.value && !Object.keys(values.value).length && !reference.value) ||
    confirm("切换将丢弃尚未保存的内容，继续吗？")
  );
}
function warning(e: BeforeUnloadEvent) {
  if (dirty.value || Object.keys(values.value).length || reference.value) {
    e.preventDefault();
    e.returnValue = "";
  }
}
function setDesign(next: Row, key: string) {
  sample.value = {};
  code.value = key;
  design.value = clone(next);
  selected.value = 0;
  side.value = "配置";
  original.value = signature();
}
function blank(empty = false) {
  if (!canLeave()) return;
  active.value = "";
  data.value = {
    ...data.value,
    form: null,
    history: [],
    snapshot: null,
    standard: null,
    items: [],
  };
  const f = starter();
  if (empty) {
    f.title = "新建表单";
    f.menu = "自定义表单";
    f.prefix = "ZD";
    f.fields = [];
    f.rules = [];
  }
  setDesign(f, empty ? "" : "INSPECT");
  tab.value = "设计";
  success.value = "";
  error.value = "";
  values.value = {};
  reference.value = "";
  candidates.value = [];
  lookup.value = "";
}
async function fetchData(key: string, version = 0) {
  const args = new URLSearchParams();
  if (key) args.set("code", key);
  if (version) args.set("version", String(version));
  if (query.value) args.set("q", query.value);
  if (pages.value.length) args.set("before", String(pages.value.at(-1)));
  return request("extensions?" + args);
}
async function load(key: string, preferred = "", message = "") {
  if (p.offline) return;
  busy.value = true;
  error.value = "";
  success.value = message;
  try {
    const focus =
      (key === active.value || key === p.shortcut?.form) &&
      preferred === "台账";
    if (!focus) {
      pages.value = [];
      query.value = "";
    }
    let res = await fetchData(key);
    if (!key && res.menus.length) {
      key = res.menus[0].code;
      res = await fetchData(key);
    }
    data.value = res;
    active.value = key;
    selectedVersion.value = 0;
    setDesign(
      res.form?.draft || res.form?.definition || res.standard || starter(),
      key || "INSPECT",
    );
    values.value = {};
    reference.value = "";
    candidates.value = [];
    lookup.value = "";
    stamp.value = "";
    tab.value = options.value.includes(preferred)
      ? preferred
      : !p.admin && live.value?.page
        ? "台账"
        : options.value[0] || "填写";
    loaded.value = true;
  } catch (e: any) {
    error.value = e.message;
  } finally {
    busy.value = false;
  }
}
const candidates = ref<Row[]>([]),
  lookup = ref("");
async function findParent() {
  if (busy.value || p.offline) return;
  busy.value = true;
  error.value = "";
  candidates.value = [];
  const link = live.value.page.source;
  try {
    const r = await request(
      "extensions?" + new URLSearchParams({ code: link.code, q: lookup.value }),
    );
    if (!r.form?.enabled || r.form.version !== link.version)
      throw new Error("来源对象不可用或已更新，请联系管理员重新绑定");
    candidates.value = r.items
      .filter((x: Row) => x.version === link.version)
      .slice(0, 20);
    if (!candidates.value.length)
      throw new Error("未找到当前版本的授权单据，请输入完整单号查询");
  } catch (e: any) {
    error.value = e.message;
  } finally {
    busy.value = false;
  }
}
function pickParent(row?: Row) {
  reference.value = row?.number || "";
  for (const m of live.value.page.source.copies) {
    if (row) values.value[m.to] = row.payload[m.from] || "";
    else delete values.value[m.to];
  }
  candidates.value = [];
}
async function choose(k: string) {
  if (!busy.value && canLeave()) await load(k);
}
function add(kind: string) {
  const list: Row[] = design.value.fields;
  let n = list.length + 1;
  while (list.some((x) => x.key === "field" + n || x.label === kind + n)) n++;
  list.push({
    key: "field" + n,
    label: kind + n,
    kind,
    wide: kind === "多行",
    required: false,
    ...(kind === "单选" ? { options: ["选项一", "选项二"] } : {}),
  });
  pick(list.length - 1);
}
function pick(i: number) {
  selected.value = i;
  side.value = "字段";
}
function move(from: number, to: number) {
  const a = design.value.fields;
  if (from < 0 || to < 0 || to >= a.length) return;
  a.splice(to, 0, a.splice(from, 1)[0]);
  pick(to);
  drag.value = -1;
}
function remove() {
  const key = field.value.key;
  if (
    design.value.rules.some((r: Row) => r.field === key || r.target === key)
  ) {
    error.value = "请先移除关联的业务规则";
    return;
  }
  design.value.fields.splice(selected.value, 1);
  selected.value = 0;
  if (!field.value) side.value = "配置";
}
function ask(action: string, version = 0) {
  if (
    (Object.keys(values.value).length || reference.value) &&
    !confirm("操作后将重载表单并清除未提交的录入，继续吗？")
  )
    return;
  op.value = action;
  defVersion.value = version;
  note.value = "";
  modal.value?.showModal();
}
async function apply() {
  if (busy.value || p.offline) return;
  modal.value?.close();
  busy.value = true;
  error.value = "";
  success.value = "";
  try {
    const action = op.value;
    const res = await request("extensions/design", {
      code: code.value,
      op: action,
      revision: form.value?.revision || 0,
      note: note.value,
      version: defVersion.value,
      design: action === "save" ? design.value : null,
    });
    await load(
      res.code,
      action === "publish" || action === "rollback"
        ? "填写"
        : action === "save" && tab.value === "应用页面"
          ? "应用页面"
          : "设计",
      res.label + "成功 · " + res.code,
    );
  } catch (e: any) {
    error.value = e.message;
  } finally {
    busy.value = false;
  }
}
async function trial() {
  if (busy.value || p.offline) return;
  busy.value = true;
  error.value = "";
  success.value = "";
  try {
    const input = Object.fromEntries(
      design.value.fields.map((f: Row) => [f.key, sample.value[f.key] || ""]),
    );
    const reply = await request("extensions/trial", {
      design: design.value,
      values: input,
    });
    success.value =
      "规则验证通过 · 已填写 " + reply.fields + " 项 · 未生成单据";
  } catch (e: any) {
    error.value = e.message;
  } finally {
    busy.value = false;
  }
}
defineExpose({ canLeave });
async function send() {
  if (
    busy.value ||
    dirty.value ||
    !p.onsite ||
    p.offline ||
    !data.value.writable
  )
    return;
  busy.value = true;
  error.value = "";
  success.value = "";
  const input = {
    code: active.value,
    version: form.value.version,
    values: values.value,
    reference: reference.value,
  };
  if (JSON.stringify(input) !== stamp.value) {
    pending.value = crypto.randomUUID();
    stamp.value = JSON.stringify(input);
  }
  try {
    const res = await request("extensions/submit", {
      ...input,
      id: pending.value,
    });
    query.value = "";
    pages.value = [];
    values.value = {};
    reference.value = "";
    candidates.value = [];
    lookup.value = "";
    stamp.value = "";
    await load(active.value, "台账", "已登记 · " + res.number);
  } catch (e: any) {
    error.value = e.message;
  } finally {
    busy.value = false;
  }
}
async function inspect(version = 0) {
  busy.value = true;
  error.value = "";
  try {
    const res = await fetchData(active.value, version);
    if (res.form?.revision !== form.value?.revision)
      throw new Error("配置已更新，请刷新后核对");
    data.value = res;
    selectedVersion.value = version;
  } catch (e: any) {
    error.value = e.message;
  } finally {
    busy.value = false;
  }
}
function search(direction = 0) {
  if (direction === 0) pages.value = [];
  if (direction > 0) pages.value.push(data.value.items[19].id);
  if (direction < 0) pages.value.pop();
  inspect();
}
onMounted(() => {
  window.addEventListener("beforeunload", warning);
  query.value = p.shortcut?.number || "";
  load(p.shortcut?.form || "", p.shortcut?.number ? "台账" : "");
});
onUnmounted(() => window.removeEventListener("beforeunload", warning));
watch(
  () => p.offline,
  (v) => {
    if (!v && !loaded.value) load("");
  },
);
</script>
<template>
  <div class="ext">
    <div class="extbar">
      <div class="title">
        <span class="logo"><Blocks :size="22" /></span>
        <div>
          <h2>表单工作室</h2>
          <small
            >{{ data.site || "本厂" }} · {{ data.menus.length }} 张表单 ·
            {{ admin ? "应用配置与发布" : "业务录入" }}</small
          >
        </div>
      </div>
      <div class="row">
        <button
          class="main"
          :disabled="!loaded || busy || offline"
          @click="
            keyword = '';
            catalog?.showModal();
          "
        >
          <Blocks />应用中心
        </button>
        <button :disabled="busy || offline" @click="choose(active)">
          <RefreshCcw />刷新
        </button>
        <button v-if="admin" :disabled="busy" @click="blank(true)">
          <Plus />新建表单
        </button>
        <button v-if="admin" :disabled="busy" @click="blank()">
          <ClipboardList />巡检示例
        </button>
      </div>
    </div>
    <dialog ref="catalog" aria-label="应用中心" class="catalog48">
      <div class="extbar">
        <h2>应用中心</h2>
        <button @click="catalog?.close()">关闭</button>
      </div>
      <input
        placeholder="搜索应用、编码或分组"
        v-model="keyword"
        maxlength="50"
      />
      <p v-if="!applications.length">
        {{
          keyword
            ? "暂无匹配应用"
            : admin
              ? "在「应用页面」启用并发布后，即可在此进入应用。"
              : "暂无授权应用"
        }}
      </p>
      <div class="appGrid48">
        <button v-for="x in applications" :key="x.code" @click="launch(x.code)">
          <small>{{ x.section }} · {{ x.style }} · V{{ x.version }}</small>
          <strong><Blocks /> {{ x.menu }} <ChevronRight /></strong>
          <small>{{ x.title }} · {{ x.code }}</small>
        </button>
      </div>
    </dialog>
    <p v-if="offline" class="warn">
      当前离线，扩展配置和录入需要联网。请保留本页，恢复后重试。
    </p>
    <p v-if="error" role="alert" class="warn">{{ error }}</p>
    <p v-if="success" role="status" class="good"><Check />{{ success }}</p>
    <div v-if="loaded" class="shell" :inert="busy">
      <div class="library">
        <strong><Layers />业务菜单</strong>
        <p v-if="!groups.length">
          {{ admin ? "保存首张草稿后显示菜单" : "暂无授权表单" }}
        </p>
        <div v-for="g in groups" :key="g">
          <small>{{ g }}</small>
          <button
            v-for="m in data.menus.filter((x: Row) => x.section === g)"
            :key="m.code"
            :class="{ on: m.code === active }"
            @click="choose(m.code)"
          >
            <span
              >{{ m.menu }}<i v-if="m.app">应用</i
              ><small>{{ m.code }}</small></span
            ><i v-if="admin && m.draft">草稿</i
            ><i v-else-if="!m.enabled">停用</i><ChevronRight v-else />
          </button>
        </div>
        <template v-if="admin && !data.head"
          ><strong><GitBranch />总部模板</strong>
          <button v-for="t in templates" :key="t.code" @click="choose(t.code)">
            <span
              >{{ t.title }}<small>{{ t.code }} · V{{ t.version }}</small></span
            >
          </button>
          <p v-if="!templates.length">暂无共享模板</p></template
        >
      </div>
      <div class="area" v-if="admin || form">
        <div class="extbar">
          <div class="row tabs">
            <button
              v-for="t in options"
              :key="t"
              :class="{ on: tab === t }"
              @click="
                tab = t;
                success = '';
                error = '';
              "
            >
              {{ t }}
            </button>
          </div>
          <div class="row">
            <small v-if="dirty">未保存</small
            ><i v-if="form?.version"
              >V{{ form.version }} · {{ form.enabled ? "使用中" : "已停用" }}</i
            ><i v-if="form?.draft">有草稿</i>
            <button
              v-if="admin && (tab === '设计' || tab === '应用页面')"
              :disabled="offline || !!(source && !form)"
              @click="ask('save')"
            >
              <Save />保存草稿
            </button>
            <button
              class="main"
              v-if="admin && (tab === '设计' || tab === '应用页面')"
              :disabled="!form?.draft || dirty || offline"
              @click="ask('publish')"
            >
              <Send />发布版本
            </button>
          </div>
        </div>
        <div v-if="source && tab === '设计'" class="good">
          总部 V{{ source.version }} ·
          {{ form?.inherited ? "已继承 V" + form.inherited : "尚未继承" }} ·
          {{ changes.length }} 项差异
          <button
            :disabled="offline || dirty"
            @click="ask('inherit', source.version)"
          >
            继承模板
          </button>
          <details v-if="changes.length">
            <summary>查看差异</summary>
            <p v-for="c in changes">{{ c }}</p>
          </details>
        </div>
        <div v-if="admin && tab === '设计'" class="designer">
          <div class="work">
            <div class="toolbox">
              <small>添加字段</small>
              <button
                v-for="[k, icon] in kinds"
                :key="k"
                :disabled="design.fields.length >= 40"
                @click="add(k)"
              >
                <component :is="icon" />{{ k }}
              </button>
            </div>
            <div class="canvas">
              <div class="breadcrumb">
                {{ design.section }} <ChevronRight /> {{ design.menu }}
              </div>
              <h2>{{ design.title || "未命名表单" }}</h2>
              <small
                >{{ design.prefix }}-{{
                  design.cycle === "连续"
                    ? ""
                    : design.cycle === "每日"
                      ? "年月日-"
                      : "年月-"
                }}{{
                  "1".padStart(Math.min(9, Math.max(1, design.digits)), "0")
                }}　·　{{ design.fields.length }} 个字段</small
              >
              <p v-if="design.link !== '无'" class="link">
                关联{{ design.link }} · 提交时校验本厂编号
              </p>
              <div class="fields" :style="{ '--cols': design.columns }">
                <button
                  v-for="(f, j) in design.fields"
                  :key="j"
                  :class="{
                    wide: f.wide,
                    chosen: j === selected && side === '字段',
                  }"
                  draggable="true"
                  @dragstart="drag = Number(j)"
                  @dragend="drag = -1"
                  @dragover.prevent
                  @drop.prevent="move(drag, Number(j))"
                  @click="pick(Number(j))"
                >
                  <span
                    ><GripVertical />{{ f.label }}
                    <b v-if="f.required">*</b></span
                  >
                  <span class="control" :class="{ multi: f.kind === '多行' }">{{
                    f.kind === "单选"
                      ? (f.options || []).join(" / ")
                      : f.kind === "数字"
                        ? (f.min ?? "不限") + " 至 " + (f.max ?? "不限")
                        : f.kind === "日期"
                          ? "年 / 月 / 日"
                          : "请输入" + f.label
                  }}</span>
                </button>
              </div>
              <p v-if="!design.fields.length">
                点击上方字段类型，开始设计表单。
              </p>
              <div v-for="r in design.rules" class="hint">
                <GitBranch />当{{ fieldName(r.field) }}{{ r.op }}「{{
                  r.value
                }}」，{{
                  r.effect === "必填"
                    ? fieldName(r.target) + "必填"
                    : "阻止提交"
                }}
              </div>
            </div>
            <small>点击字段编辑属性，拖动或使用上下箭头调整顺序。</small>
          </div>
          <div class="inspector">
            <div class="tabs row">
              <button
                v-for="t in ['配置', '字段', '规则']"
                :key="t"
                :class="{ on: t === side }"
                @click="side = t"
              >
                {{ t }}
              </button>
            </div>
            <template v-if="side === '配置'">
              <label
                >表单编码<input
                  v-model.trim="code"
                  :disabled="!!active"
                  maxlength="24"
                  placeholder="如 INSPECT"
              /></label>
              <label
                >表单标题<input v-model.trim="design.title" maxlength="40"
              /></label>
              <div class="pair">
                <label
                  >菜单分组<input
                    v-model.trim="design.section"
                    maxlength="16" /></label
                ><label
                  >菜单名称<input v-model.trim="design.menu" maxlength="20"
                /></label>
              </div>
              <div class="pair">
                <label
                  >显示顺序<input
                    type="number"
                    min="0"
                    max="999"
                    v-model.number="design.sort"
                /></label>
                <label
                  >每行列数<select v-model="design.columns">
                    <option v-for="n in 3" :value="n">{{ n }} 列</option>
                  </select></label
                >
              </div>
              <label
                >关联业务<select v-model="design.link">
                  <option v-for="x in ['无', '工单', '原料批号', '成品批号']">
                    {{ x }}
                  </option>
                </select></label
              >
              <strong><Hash />单据编码</strong>
              <div class="pair">
                <label
                  >前缀<input v-model.trim="design.prefix" maxlength="12"
                /></label>
                <label
                  >流水位数<select v-model="design.digits">
                    <option v-for="n in 7" :value="n + 2">
                      {{ n + 2 }} 位
                    </option>
                  </select></label
                >
              </div>
              <label
                >重置周期<select v-model="design.cycle">
                  <option v-for="c in ['每日', '每月', '连续']">{{ c }}</option>
                </select></label
              >
              <label class="check" v-if="data.head"
                ><input
                  type="checkbox"
                  v-model="design.share"
                />共享给分厂管理员</label
              >
              <strong>使用岗位</strong>
              <div class="pair">
                <label v-for="(name, k) in roles" class="check"
                  ><input type="checkbox" :value="k" v-model="design.roles" />{{
                    name
                  }}</label
                >
              </div>
              <small>管理员默认可用，动态岗位还需授予菜单和提交权限。</small>
            </template>
            <template v-else-if="side === '字段' && field">
              <div class="extbar">
                <strong>{{ field.kind }} · {{ selected + 1 }}</strong>
                <div class="row">
                  <button
                    aria-label="上移"
                    :disabled="!selected"
                    @click="move(selected, selected - 1)"
                  >
                    <ArrowUp /></button
                  ><button
                    aria-label="下移"
                    :disabled="selected === design.fields.length - 1"
                    @click="move(selected, selected + 1)"
                  >
                    <ArrowDown /></button
                  ><button aria-label="删除字段" @click="remove">
                    <Trash2 />
                  </button>
                </div>
              </div>
              <label
                >字段编码<input v-model.trim="field.key" maxlength="30"
              /></label>
              <label
                >字段名称<input v-model.trim="field.label" maxlength="30"
              /></label>
              <label class="check"
                ><input type="checkbox" v-model="field.required" />必填</label
              >
              <label class="check"
                ><input type="checkbox" v-model="field.wide" />独占整行</label
              >
              <div v-if="field.kind === '数字'" class="pair">
                <label
                  >下限<input
                    type="number"
                    :value="field.min"
                    @input="
                      field.min =
                        ($event.target as HTMLInputElement).value === ''
                          ? null
                          : Number(($event.target as HTMLInputElement).value)
                    " /></label
                ><label
                  >上限<input
                    type="number"
                    :value="field.max"
                    @input="
                      field.max =
                        ($event.target as HTMLInputElement).value === ''
                          ? null
                          : Number(($event.target as HTMLInputElement).value)
                    "
                /></label>
              </div>
              <label v-if="field.kind === '单选'"
                >选项，每行一个<textarea
                  :value="field.options.join('\n')"
                  rows="6"
                  @input="
                    field.options = (
                      $event.target as HTMLTextAreaElement
                    ).value.split('\n')
                  "
                />
              </label>
              <small
                >修改编码后，请核对关联的业务规则。历史单据保留旧版字段。</small
              >
            </template>
            <template v-else-if="side === '规则'">
              <button
                :disabled="!design.fields.length || design.rules.length >= 24"
                @click="
                  design.rules.push({
                    field: design.fields[0].key,
                    op: '等于',
                    value: '',
                    effect: '阻止',
                    target: '',
                    message: '',
                  })
                "
              >
                <Plus />添加规则
              </button>
              <div class="rule" v-for="(r, j) in design.rules" :key="j">
                <div class="extbar">
                  <strong>规则 {{ Number(j) + 1 }}</strong
                  ><button
                    aria-label="移除规则"
                    @click="design.rules.splice(j, 1)"
                  >
                    <Trash2 />
                  </button>
                </div>
                <label
                  >当字段<select v-model="r.field">
                    <option v-for="f in design.fields" :value="f.key">
                      {{ f.label }}
                    </option>
                  </select></label
                >
                <div class="pair">
                  <label
                    >条件<select v-model="r.op">
                      <option v-for="x in ['等于', '不等于', '大于', '小于']">
                        {{ x }}
                      </option>
                    </select></label
                  ><label
                    >比较值<input v-model.trim="r.value" maxlength="100"
                  /></label>
                </div>
                <label
                  >执行动作<select v-model="r.effect">
                    <option value="必填">要求填写</option>
                    <option value="阻止">阻止提交</option>
                  </select></label
                >
                <label v-if="r.effect === '必填'"
                  >目标字段<select v-model="r.target">
                    <option v-for="f in design.fields" :value="f.key">
                      {{ f.label }}
                    </option>
                  </select></label
                >
                <label
                  >提示语<input v-model.trim="r.message" maxlength="100"
                /></label>
              </div>
            </template>
            <p v-else>请先添加或选择字段。</p>
          </div>
        </div>
        <PageDesigner
          v-else-if="tab === '应用页面' && admin"
          :key="active + ':' + form?.revision"
          :spec="design"
          :roles="roles"
          :menus="data.menus"
          :code="code"
        />
        <div v-else-if="tab === '试填' && admin" class="paper">
          <h2>{{ design.title }} · 试填</h2>
          <p>
            验证当前设计的字段和业务规则。试填不校验关联单号，不生成流水，结果不会保存。
          </p>
          <ExtensionForm :spec="design" :values="sample" />
          <button class="main" :disabled="offline" @click="trial">
            验证规则
          </button>
        </div>
        <div v-else-if="tab === '填写' && live" class="paper">
          <div class="extbar">
            <h2>{{ live.title }}</h2>
            <i>{{ live.prefix }} · 提交后自动编号</i>
          </div>
          <p>
            填写已发布版本 V{{
              form.version
            }}，关联单据仅用于查询，不改变业务状态。
          </p>
          <label v-if="live.link !== '无'"
            >关联{{ live.link }} *<input
              v-model.trim="reference"
              maxlength="100"
              placeholder="输入本厂完整编号"
          /></label>
          <div v-if="live.page?.source" class="relation48">
            <b
              >来源单据 · {{ live.page.source.code }} V{{
                live.page.source.version
              }}
              *</b
            >
            <div v-if="reference" class="row">
              {{ reference }}<button @click="pickParent()">重新选择</button>
            </div>
            <template v-else>
              <div class="row">
                <input
                  v-model.trim="lookup"
                  maxlength="80"
                  placeholder="单号或来源字段"
                  @keyup.enter="findParent"
                /><button @click="findParent">查找来源</button>
              </div>
              <button
                v-for="x in candidates"
                :key="x.id"
                @click="pickParent(x)"
              >
                {{ x.number }} ·
                {{ Object.values(x.payload).join(" / ").slice(0, 70) }}
              </button>
            </template>
          </div>
          <ExtensionForm :spec="live" :values="values" linked />
          <p v-if="!onsite || !data.writable || dirty">
            {{
              dirty
                ? "请先保存设计变更"
                : !onsite
                  ? "现场录入仅限厂内入口"
                  : "当前岗位仅可查看"
            }}
          </p>
          <button
            class="main"
            :disabled="
              offline ||
              !onsite ||
              !data.writable ||
              dirty ||
              (!!live.page?.source && !reference)
            "
            @click="send"
          >
            <Send />提交单据
          </button>
        </div>
        <div v-else-if="tab === '台账'" class="paper">
          <div class="extbar">
            <h2>{{ live.title }} · {{ admin ? "本厂记录" : "我的记录" }}</h2>
            <div class="row">
              <input
                :placeholder="
                  live.page ? '单号、账号或字段内容' : '单号、关联编号或账号'
                "
                maxlength="80"
                v-model="query"
                @keyup.enter="search()"
              /><button @click="search()">查询单据</button>
            </div>
          </div>
          <p v-if="!data.items.length">暂无匹配记录</p>
          <BusinessList
            v-if="live.page && data.items.length"
            :spec="live"
            :items="data.items.slice(0, 20)"
          />
          <template v-if="!live.page">
            <details v-for="x in data.items.slice(0, 20)" :key="x.id">
              <summary>
                {{ x.number }}
                <i v-if="x.automation">{{ x.automation.state }}</i
                >　<small
                  >V{{ x.version }} · {{ x.actor }} · {{ date(x.created) }}　{{
                    x.reference
                  }}</small
                >
              </summary>
              <p v-if="x.automation">
                流程 {{ x.automation.code }}　{{ x.automation.ticket }}
              </p>
              <p v-if="x.reference">{{ x.link }} · {{ x.reference }}</p>
              <div class="detail" v-for="(val, k) in x.payload">
                <span>{{ x.labels[k] }}</span
                ><strong>{{ val }}</strong>
              </div>
            </details>
          </template>
          <div class="row">
            <button :disabled="!pages.length" @click="search(-1)">上一页</button
            ><small>第 {{ pages.length + 1 }} 页</small
            ><button :disabled="data.items.length <= 20" @click="search(1)">
              下一页
            </button>
          </div>
        </div>
        <div v-else-if="tab === '版本'" class="paper">
          <div class="extbar">
            <h2>发布历史</h2>
            <div class="row">
              <button
                v-if="form.draft && form.version"
                :disabled="offline || dirty"
                @click="ask('discard')"
              >
                撤销草稿
              </button>
              <button
                v-if="form.enabled"
                :disabled="offline || dirty"
                @click="ask('pause')"
              >
                停用表单
              </button>
            </div>
          </div>
          <p>
            回滚会生成新的发布版本，保留原单据和流水号。{{
              form.draft ? "请先发布或撤销已有草稿。" : ""
            }}
          </p>
          <p v-if="!data.history?.length">当前仅有草稿</p>
          <div v-for="v in data.history" class="version">
            <div class="extbar">
              <div>
                <strong>V{{ v.version }}　{{ v.reason }}</strong
                ><small
                  >{{ date(v.published) }} · {{ v.actor }}
                  {{ v.restored ? " · 恢复自 V" + v.restored : "" }}
                  {{ v.inherited ? " · 总部 V" + v.inherited : "" }}</small
                >
              </div>
              <div class="row">
                <button @click="inspect(v.version)">
                  对比 V{{ v.version }}
                </button>
                <button
                  :disabled="
                    offline ||
                    dirty ||
                    !!form.draft ||
                    (v.version === form.version && form.enabled)
                  "
                  @click="ask('rollback', v.version)"
                >
                  恢复 V{{ v.version }}
                </button>
              </div>
            </div>
            <div
              v-if="selectedVersion === v.version && data.snapshot"
              class="hint"
            >
              <strong>V{{ v.version }} → 当前设计</strong>
              <p v-if="!changes.length">配置一致</p>
              <p v-for="c in changes">{{ c }}</p>
            </div>
          </div>
        </div>
      </div>
      <p class="paper" v-else>暂无可用表单，请联系管理员配置使用岗位。</p>
    </div>
    <dialog ref="modal">
      <form @submit.prevent="apply">
        <h2>{{ names[op] }} {{ defVersion ? "V" + defVersion : "" }}</h2>
        <p>{{ code }} · {{ design.title }}</p>
        <p v-if="op === 'inherit'">
          覆盖本厂草稿，保留线上版本。请核对差异后再发布。
        </p>
        <p v-if="op === 'publish' || op === 'rollback'">
          发布后立即生效，旧版本不能再提交单据。
        </p>
        <p v-if="op === 'pause'">停止新的录入，保留历史记录。</p>
        <label
          >操作说明<textarea
            rows="3"
            maxlength="200"
            v-model.trim="note"
            required
            placeholder="填写操作原因，至少 4 个字"
          />
        </label>
        <div class="row">
          <button type="button" @click="modal?.close()">取消</button
          ><button class="main" :disabled="busy || offline || note.length < 4">
            确认{{ names[op] }}
          </button>
        </div>
      </form>
    </dialog>
  </div>
</template>
<style scoped>
.ext dialog.catalog48 {
  width: min(810px, 94vw);
  max-height: 80vh;
}
.catalog48 input {
  width: 100%;
  margin: 16px 0;
}
.appGrid48 {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(min(220px, 100%), 1fr));
  gap: 12px;
}
.ext .appGrid48 button {
  display: grid;
  gap: 10px;
  text-align: left;
  justify-content: stretch;
  padding: 15px;
  border-radius: 12px;
  overflow-wrap: anywhere;
}
.appGrid48 strong {
  display: flex;
  align-items: center;
  gap: 6px;
  color: var(--green);
  font-size: 15px;
}
.appGrid48 strong svg:last-child {
  margin-left: auto;
}

.relation48 {
  padding: 16px;
  display: grid;
  gap: 10px;
  background: #f2f8f7;
  border: 1px solid #d1e9e2;
  border-radius: 10px;
  font-size: 13px;
}
.relation48 input {
  max-width: 260px;
}
.relation48 button {
  overflow-wrap: anywhere;
}
.library i {
  margin-left: 4px;
}

.ext {
  --edge: #dce6ed;
  --green: #007c68;
  --tint: #e6f6f2;
  color: #1e354b;
  min-width: 0;
  overflow-wrap: anywhere;
}
.ext,
.area,
.library,
.work,
.inspector,
.paper,
.rule,
.ext form {
  display: flex;
  flex-direction: column;
  gap: 14px;
}
.ext :deep(svg) {
  width: 16px;
  height: 16px;
  flex-shrink: 0;
}
.extbar,
.row,
.title,
.good,
.hint,
.ext strong,
.breadcrumb,
.toolbox,
.ext button,
.fields span,
.ext :deep(label.check) {
  display: flex;
  align-items: center;
  gap: 7px;
}
.extbar,
.row,
.good,
.toolbox {
  flex-wrap: wrap;
}
.extbar {
  justify-content: space-between;
  gap: 10px;
}
.logo {
  display: grid;
  place-items: center;
  background: #077c6b;
  color: white;
  border-radius: 11px;
  width: 42px;
  height: 42px;
  margin-right: 5px;
}
.logo svg {
  width: 24px;
  height: 24px;
}
.shell {
  display: grid;
  grid-template-columns: 184px minmax(0, 1fr);
  gap: 14px;
  align-items: start;
}
.ext button {
  background: white;
  border: 1px solid var(--edge);
  border-radius: 8px;
  min-height: 35px;
  justify-content: center;
  padding: 6px 11px;
  font-size: 13px;
  line-height: 1.4;
  font-weight: 500;
}
.ext button:hover:not(:disabled),
.ext button.on {
  background: var(--tint);
  border-color: #a6ded2;
  color: var(--green);
}
.ext button.main {
  background: var(--green);
  border-color: var(--green);
  color: white;
}
.ext button.main:hover:not(:disabled) {
  background: #086858;
  color: white;
}
.good,
.warn,
.hint,
.link {
  font-size: 13px;
  border-radius: 8px;
  padding: 10px 12px;
  color: var(--green);
  background: var(--tint);
}
.warn {
  background: #fff0e6;
  color: #a64614;
}
.hint,
.link {
  display: block;
  color: #316089;
  background: #eef5fd;
  margin-top: 12px;
}
.hint svg {
  vertical-align: middle;
  margin-right: 6px;
}
.library,
.area,
.paper {
  min-width: 0;
  background: white;
  border: 1px solid var(--edge);
  border-radius: 13px;
  padding: 15px;
}
.library {
  gap: 16px;
  padding: 15px 10px;
}
.library strong,
.library div > small {
  padding: 0 7px;
}
.library button {
  width: 100%;
  justify-content: space-between;
  text-align: left;
  border-color: transparent;
  margin: 4px 0;
  padding: 9px;
  font-weight: 600;
}
.library button small,
.version small {
  display: block;
  font-weight: 400;
  margin-top: 3px;
}
.library p,
.paper p {
  font-size: 13px;
}
i,
.breadcrumb {
  font-size: 12px;
  color: var(--green);
  font-style: normal;
}
i {
  background: var(--tint);
  padding: 3px 7px;
  border-radius: 5px;
  white-space: nowrap;
}
.tabs {
  background: #f2f5f8;
  padding: 4px;
  border-radius: 9px;
  gap: 3px;
}
.tabs button {
  border: 0;
  background: transparent;
  color: #596c80;
  min-height: 30px;
}
.tabs button.on {
  background: white;
  box-shadow: 0 1px 5px #223c5814;
  font-weight: 650;
}
.designer {
  display: grid;
  grid-template-columns: minmax(0, 1fr) 265px;
  border-top: 1px solid var(--edge);
  margin: 0 -15px -15px;
}
.work {
  background:
    radial-gradient(#d8e4ec 0.8px, transparent 0.8px) 0 0/14px 14px,
    #f4f8fb;
  padding: 16px;
  border-radius: 0 0 0 13px;
  min-width: 0;
}
.toolbox button {
  padding: 5px 8px;
  min-height: 32px;
}
.canvas {
  background: white;
  border-radius: 10px;
  border: 1px solid #dfebef;
  box-shadow: 0 4px 16px #15345808;
  padding: 20px;
}
.canvas h2 {
  margin: 10px 0 2px;
  font-size: 19px;
}
.fields {
  display: grid;
  grid-template-columns: repeat(var(--cols), minmax(0, 1fr));
  gap: 5px;
  margin: 16px -8px 8px;
}
.fields button {
  display: block;
  text-align: left;
  padding: 10px;
  border: 1px dashed transparent;
  min-width: 0;
}
.fields button.chosen {
  border-color: var(--green);
  background: #f3fcf9;
}
.fields svg {
  color: #91a6b6;
  cursor: grab;
}
.fields b {
  color: #c15136;
}
.fields .wide {
  grid-column: 1/-1;
}
.fields .control {
  color: #8294a7;
  border: 1px solid var(--edge);
  border-radius: 7px;
  padding: 10px;
  margin-top: 7px;
  min-height: 40px;
  background: #fcfdfe;
}
.fields .multi {
  align-items: start;
  min-height: 76px;
}
.inspector {
  padding: 15px;
  border-left: 1px solid var(--edge);
  min-width: 0;
  gap: 12px;
}
.inspector .tabs button {
  flex: 1;
}
.inspector strong {
  font-size: 13px;
  padding-top: 6px;
}
.ext :deep(label) {
  display: flex;
  flex-direction: column;
  gap: 5px;
  font-size: 13px;
  color: #506277;
  min-width: 0;
}
.ext :deep(label.check) {
  flex-direction: row;
  align-items: center;
}
.pair {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 9px;
  min-width: 0;
}
.ext :deep(input:not([type="checkbox"])),
.ext :deep(select),
.ext :deep(textarea) {
  display: block;
  min-width: 0;
  width: 100%;
  min-height: 37px;
  border: 1px solid #d6e1e9;
  border-radius: 7px;
  background: white;
  color: #1e354b;
  padding: 7px 9px;
  font: inherit;
  resize: vertical;
}
.ext :deep(input[type="checkbox"]) {
  accent-color: var(--green);
  width: 15px;
  height: 15px;
  margin: 0;
}
.rule,
.version,
details {
  padding: 12px 0;
  border-top: 1px solid var(--edge);
}
.paper {
  border: none;
  padding: 15px 4px;
  gap: 18px;
}
.paper > .main {
  align-self: flex-start;
}
.paper .row input {
  width: 190px;
}
.detail {
  display: grid;
  grid-template-columns: 32% 1fr;
  gap: 10px;
  margin: 10px 0;
  font-size: 13px;
  white-space: pre-wrap;
}
.detail span {
  color: #60798f;
}
summary {
  cursor: pointer;
  color: #107461;
  font-weight: 600;
}
.ext dialog {
  width: min(92vw, 430px);
  border: 0;
  border-radius: 15px;
  padding: 24px;
  color: inherit;
}
.ext dialog::backdrop {
  background: #10273760;
}
.ext form .row {
  justify-content: flex-end;
}
@media (max-width: 1250px) {
  .shell {
    grid-template-columns: minmax(0, 1fr);
  }
  .library {
    display: flex;
    flex-direction: row;
    align-items: center;
    flex-wrap: wrap;
    padding: 10px;
  }
  .library div {
    display: contents;
  }
  .library button {
    width: auto;
    margin: 0;
    padding: 6px;
  }
  .library button small {
    display: none;
  }
}
@media (max-width: 850px) {
  .designer {
    grid-template-columns: 1fr;
  }
  .work {
    padding: 10px;
  }
  .canvas {
    padding: 14px;
  }
  .inspector {
    border: 0;
  }
  .fields {
    grid-template-columns: 1fr;
  }
  .ext button {
    padding: 7px 9px;
  }
  .area {
    padding: 12px;
  }
  .designer {
    margin: 0 -12px -12px;
  }
  .fields .multi {
    min-height: 48px;
  }
}
</style>
