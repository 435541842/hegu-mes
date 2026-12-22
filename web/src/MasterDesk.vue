<script setup lang="ts">
import { ref, computed, onMounted, watch } from "vue";
import {
  Database,
  Files,
  GitMerge,
  Send,
  Plus,
  ChevronRight,
  ChevronLeft,
  RefreshCw,
  Search,
  Upload,
  Download,
  Network,
  ShieldCheck,
  Boxes,
  X,
  ArrowRight,
} from "lucide-vue-next";
import { request, date, type Row } from "./api";
import { download, masterColumns, parse } from "./excel";
const props = defineProps<{ offline: boolean; shortcut?: Row }>();
const kinds = ["物料", "产品", "客户", "供应商"];
const board = ref<Row>({ items: [] }),
  kind = ref(""),
  query = ref(""),
  filter = ref(""),
  page = ref(0);
const busy = ref(false),
  error = ref(""),
  success = ref("");
const dialog = ref<HTMLDialogElement>(),
  file = ref<HTMLInputElement>();
const mode = ref(""),
  note = ref(""),
  item = ref<Row>({}),
  form = ref<Row>({}),
  target = ref(""),
  plant = ref(""),
  ticket = ref(""),
  local = ref("");
const cleaned = ref<Row[]>([]),
  originals = ref<Row[]>([]),
  segment = ref(0);
const chosen = computed(() =>
  item.value.targets?.find((t: Row) => t.code === target.value),
);
const rows = computed<Row[]>(() =>
  filter.value === "审批"
    ? board.value.requests || []
    : filter.value === "分发"
      ? board.value.deliveries || []
      : board.value.items,
);
const more = computed(() =>
  ["审批", "分发"].includes(filter.value)
    ? rows.value.length > 20
    : board.value.matched > (page.value + 1) * 20,
);
const tabs = computed(() => [
  ["", "数据目录"],
  ["异常", "质量异常"],
  ["重复", "疑似重复"],
  ["标准", "已发布"],
  ["别名", "已合并"],
  ["审批", "变更审批"],
  ...(board.value.admin ? [["分发", "集团分发"]] : []),
]);
const details = computed<Row[]>(() =>
  mode.value === "变更审核" ? item.value.entries || [] : cleaned.value,
);
const prev = (r: Row) =>
  item.value.previous?.find((x: Row) => x.code === r.code && x.kind === r.kind);
function open(name: string) {
  mode.value = name;
  error.value = "";
  success.value = "";
  note.value = "";
  target.value = "";
  plant.value = "";
  segment.value = 0;
  local.value = item.value.local || "";
  if (!dialog.value?.open) dialog.value?.showModal();
  dialog.value?.scrollTo(0, 0);
}
async function action(fn: () => Promise<void>) {
  if (busy.value) return;
  error.value = "";
  success.value = "";
  if (props.offline) {
    error.value = "主数据管理需要联网";
    return;
  }
  busy.value = true;
  try {
    await fn();
  } catch (e: any) {
    error.value = e.message;
  } finally {
    busy.value = false;
  }
}
async function fetchBoard() {
  const args = new URLSearchParams({
    kind: kind.value,
    filter: filter.value,
    page: String(page.value),
    q: query.value,
  });
  board.value = await request("mdm?" + args);
}
function load(n = 0) {
  return action(async () => {
    page.value = n;
    await fetchBoard();
  });
}
function choose(k: string) {
  if (busy.value) return;
  filter.value = k;
  query.value = "";
  if (["审批", "分发"].includes(k)) kind.value = "";
  load();
}
function inspect(x: Row) {
  action(async () => {
    if (filter.value === "审批") {
      item.value = await request("mdm?ticket=" + x.id);
      open("变更审核");
    } else if (filter.value === "分发") {
      item.value = x;
      open("分发详情");
    } else {
      item.value = await request(
        "mdm?" +
          new URLSearchParams({ kind: x.kind, code: x.code, local: x.local }),
      );
      open("血缘与影响");
    }
  });
}
function edit(r?: Row) {
  form.value = {
    kind: r?.kind || kind.value || "物料",
    code: r?.code || "",
    name: r?.name || "",
    category: r?.category || "",
    local: r?.local || "",
    version: r?.version || 0,
  };
  item.value = r || {};
  open(
    !r
      ? "新增标准"
      : r.redirect
        ? "解除合并"
        : r.code
          ? "修订标准"
          : "纳入管理",
  );
}
async function preview(rows: Row[]) {
  await action(async () => {
    const res = await request("mdm", {
      op: "preview",
      rows,
      id: crypto.randomUUID(),
    });
    originals.value = rows;
    cleaned.value = res.rows;
    ticket.value = crypto.randomUUID();
    open("清洗与确认");
  });
}
async function upload() {
  const f = file.value?.files?.[0];
  if (!f) return;
  file.value!.value = "";
  try {
    await preview(await parse(f, false, true));
  } catch (e: any) {
    error.value = e.message;
  }
}
function merge() {
  const r = item.value;
  preview([
    {
      kind: r.kind,
      code: r.code,
      version: r.version,
      name: r.name,
      category: r.category,
      local: r.local,
      redirect: target.value,
      targetVersion: chosen.value.version,
    },
  ]);
}
async function apply(op: string) {
  await action(async () => {
    const r = item.value;
    const args: Row =
      op === "submit"
        ? { rows: cleaned.value, id: ticket.value }
        : op === "send"
          ? {
              id: crypto.randomUUID(),
              kind: r.kind,
              code: r.code,
              version: r.version,
              destination: plant.value,
            }
          : { id: r.id, version: r.existing || 0, local: local.value };
    const res = await request("mdm", { op, note: note.value, ...args });
    dialog.value?.close();
    mode.value = "";
    query.value = "";
    kind.value = "";
    page.value = 0;
    filter.value =
      op === "submit"
        ? "审批"
        : ["send", "accept", "decline"].includes(op)
          ? "分发"
          : op === "approve"
            ? "标准"
            : "审批";
    success.value = res.label + "成功 · " + res.count + " 条";
    await fetchBoard();
  });
}
const template = () =>
  download("主数据导入模板", [
    masterColumns,
    ["物料", "M-DEMO-01", "示例原料", "主料", "", "0"],
  ]);
onMounted(async () => {
  const s = props.shortcut;
  if (s?.message && s.scan) filter.value = "审批";
  if (s?.local) kind.value = s.kind;
  await load();
  if (error.value) return;
  if (s?.message && s.scan) inspect({ id: s.scan });
  else if (s?.local) inspect({ kind: s.kind, local: s.local, code: "" });
});
watch(
  () => props.offline,
  (v) => {
    if (!v && !mode.value) load();
  },
);
</script>
<template>
  <section class="master49">
    <div class="bar49 top49">
      <div class="brand49"><Database /></div>
      <div class="grow49">
        <h2>主数据中心</h2>
        <small
          >{{ board.site || "本厂" }}　/　{{
            board.head ? "集团总部" : "工厂档案"
          }}
          · 标准与数据质量</small
        >
      </div>
      <button :disabled="busy || offline" @click="load(page)">
        <RefreshCw />刷新
      </button>
      <template v-if="board.canSubmit">
        <button @click="template"><Download />下载模板</button>
        <input hidden type="file" accept=".xlsx" ref="file" @change="upload" />
        <button :disabled="busy || offline" @click="file?.click()">
          <Upload />Excel 清洗
        </button>
        <button :disabled="busy || offline" class="primary49" @click="edit()">
          <Plus />新增标准
        </button>
      </template>
    </div>
    <p class="alert49" v-if="offline">
      离线时不支持主数据查询和变更。请联网后刷新。
    </p>
    <p class="alert49" role="alert" v-if="error && !mode">{{ error }}</p>
    <p class="ok49" role="status" v-if="success">{{ success }}</p>
    <div class="stats49">
      <div>
        <small>质量均分</small><b>{{ board.score ?? "—" }}<em> / 100</em></b
        ><progress :value="board.score || 0" max="100" />
      </div>
      <div>
        <small>有效标准 / 全部记录</small
        ><b
          >{{ board.governed || 0 }}<em> / {{ board.total || 0 }}</em></b
        >
      </div>
      <div>
        <small>疑似重复记录</small
        ><b class="warn49">{{ board.duplicates || 0 }}</b>
      </div>
      <div>
        <small>待审批申请 · 全厂</small><b>{{ board.pending || 0 }}</b>
      </div>
    </div>
    <div class="sheet49">
      <div class="bar49 tabs49">
        <button
          v-for="[k, label] in tabs"
          :disabled="busy"
          :key="k"
          @click="choose(k)"
          :class="{ on49: filter === k }"
        >
          {{ label }}
        </button>
      </div>
      <div class="bar49 filters49">
        <select
          v-if="!['审批', '分发'].includes(filter)"
          aria-label="数据类别"
          v-model="kind"
          @change="load()"
          :disabled="busy"
        >
          <option value="">全部类别</option>
          <option v-for="k in kinds">{{ k }}</option>
        </select>
        <input
          v-model.trim="query"
          :disabled="busy"
          maxlength="100"
          placeholder="搜索名称或编码"
          @keyup.enter="load()"
        />
        <button @click="load()" :disabled="busy || offline">
          <Search />查询
        </button>
        <button
          v-if="filter === '' || filter === '未纳管'"
          :disabled="busy"
          :class="{ on49: filter === '未纳管' }"
          @click="choose(filter ? '' : '未纳管')"
        >
          仅未纳管
        </button>
        <small class="grow49"></small
        ><small v-if="!['审批', '分发'].includes(filter)"
          >共 {{ board.matched || 0 }} 条</small
        >
      </div>
      <div class="scroll49">
        <table v-if="filter === '审批'">
          <thead>
            <tr>
              <th>申请类型</th>
              <th>主编码 / 数量</th>
              <th>提交人</th>
              <th>提交时间</th>
              <th>状态</th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="x in rows.slice(0, 20)" :key="x.id">
              <td>{{ x.operation }}</td>
              <td>{{ x.code }} · {{ x.amount }} 条</td>
              <td>{{ x.actor }}</td>
              <td>{{ date(x.created) }}</td>
              <td>
                <mark>{{
                  x.approved == null
                    ? "待审批"
                    : x.approved
                      ? "已批准"
                      : "已驳回"
                }}</mark>
              </td>
              <td>
                <button :disabled="busy || offline" @click="inspect(x)">
                  {{
                    x.approved == null &&
                    board.canReview &&
                    x.actor !== board.login
                      ? "审核"
                      : "查看"
                  }}
                </button>
              </td>
            </tr>
          </tbody>
        </table>
        <table v-else-if="filter === '分发'">
          <thead>
            <tr>
              <th>标准</th>
              <th>总部版本</th>
              <th>接收工厂</th>
              <th>分发时间</th>
              <th>回执</th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="x in rows.slice(0, 20)" :key="x.id">
              <td>
                {{ x.name }}<small>{{ x.code }}</small>
              </td>
              <td>V{{ x.version }}</td>
              <td>{{ x.destination }}</td>
              <td>{{ date(x.sent) }}</td>
              <td>
                <mark>{{
                  x.accepted == null
                    ? x.stale
                      ? "已过期"
                      : "待接收"
                    : x.accepted
                      ? "已接收"
                      : "已退回"
                }}</mark>
              </td>
              <td><button :disabled="busy || offline" @click="inspect(x)">分发详情</button></td>
            </tr>
          </tbody>
        </table>
        <table v-else class="directory49">
          <thead>
            <tr>
              <th>类别</th>
              <th>档案名称 / 主编码</th>
              <th>分类规格</th>
              <th>本厂标识</th>
              <th>质量分</th>
              <th>状态与异常</th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="x in rows" :key="x.kind + x.code + '|' + x.local">
              <td>
                <span class="kind49">{{ x.kind }}</span>
              </td>
              <td>
                <strong>{{ x.name }}</strong
                ><small>{{
                  x.code ? x.code + " · V" + x.version : "待分配主编码"
                }}</small>
              </td>
              <td>{{ x.category }}</td>
              <td>{{ x.local || "—" }}</td>
              <td>
                <b :class="{ warn49: x.score < 100 }">{{ x.score }}</b>
              </td>
              <td>
                <mark :class="{ neutral49: !x.version }">{{
                  x.redirect
                    ? "并入 " + x.redirect
                    : x.origin
                      ? "总部同步"
                      : x.version
                        ? "已发布"
                        : "未纳管"
                }}</mark>
                <small class="warn49" v-if="x.issue">{{ x.issue }}</small>
                <small class="warn49" v-if="!x.redirect && x.peers > 1"
                  >同名 {{ x.peers }} 条</small
                >
              </td>
              <td>
                <button :disabled="busy || offline" @click="inspect(x)">详情<ChevronRight /></button>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
      <p class="empty49" v-if="!rows.length">
        {{ busy ? "正在读取…" : "暂无匹配记录" }}
      </p>
      <div class="bar49 foot49">
        <small class="grow49">每页 20 条</small
        ><button :disabled="busy || !page" @click="load(page - 1)">
          <ChevronLeft />上一页
        </button>
        {{ page + 1 }}
        <button :disabled="busy || !more" @click="load(page + 1)">
          下一页<ChevronRight />
        </button>
      </div>
    </div>
    <small
      >每条记录从 100 分起评，未纳管扣 30 分，未关联或来源异常扣 30
      分，未合并的同类同名记录扣 40 分。疑似重复须人工核对。</small
    >
    <dialog
      ref="dialog"
      @close="
        mode = '';
        error = '';
      "
      @cancel="busy && $event.preventDefault()"
    >
      <div class="bar49">
        <h2 class="grow49">{{ mode }}</h2>
        <button
          aria-label="关闭主数据窗口"
          :disabled="busy"
          @click="dialog?.close()"
        >
          <X />
        </button>
      </div>
      <div class="body49" v-if="mode">
        <template v-if="mode === '血缘与影响'">
          <div class="intro49">
            <b>{{ item.name }}</b
            ><small
              >{{ item.kind }} · {{ item.category }} ·
              {{ item.code || "未纳管" }}
              {{ item.version ? "V" + item.version : "" }}</small
            >
          </div>
          <div class="bar49 path49">
            <Boxes /> {{ item.local || "未绑定" }} <ArrowRight />
            {{ item.code || "待建标准" }}
            <template v-if="item.redirect"
              ><ArrowRight /> {{ item.redirect }}</template
            >
          </div>
          <small
            >本厂名称 {{ item.original || "—" }}　{{ item.issue }}　{{
              item.origin ? "来源 " + item.origin + " V" + item.upstream : ""
            }}</small
          >
          <div class="bar49">
            <button
              class="primary49"
              v-if="board.canSubmit && (!item.origin || !item.local)"
              @click="edit(item)"
            >
              {{
                item.redirect ? "解除合并" : item.code ? "修订标准" : "纳入管理"
              }}
            </button>
            <button
              v-if="
                board.admin &&
                board.head &&
                item.code &&
                !item.redirect &&
                board.plants?.length
              "
              @click="open('分发标准')"
            >
              <Send />分发标准
            </button>
          </div>
          <h3><Network />影响范围 · 含已合并档案</h3>
          <p v-if="!item.impact">暂无直接关联的业务单据</p>
          <div class="line49" v-for="x in item.impact">
            <b>{{ x.label }} · {{ x.amount }} 条</b
            ><small>{{ x.samples.join("、") }}</small>
          </div>
          <div class="line49" v-for="x in item.family">
            <span>{{ x.code }} · {{ x.name }}　{{ x.local || "未绑定" }}</span
            ><mark>{{ x.redirect ? "别名" : "主档" }}</mark>
          </div>
          <template
            v-if="
              item.targets?.length &&
              board.canSubmit &&
              item.code &&
              !item.redirect &&
              !item.origin
            "
          >
            <h3><GitMerge />重复标准合并</h3>
            <label
              >保留主档<select v-model="target">
                <option value="">选择同类同名标准</option>
                <option v-for="t in item.targets" :value="t.code">
                  {{ t.code }} · {{ t.name }} · {{ t.local || "未绑定" }}
                </option>
              </select></label
            >
            <small
              >当前主编码将成为别名，保留来源和业务单据，不合计库存或改写配方。</small
            >
            <button :disabled="!chosen" @click="merge">预检合并</button>
          </template>
          <h3 v-if="item.history"><Files />版本轨迹</h3>
          <div class="line49" v-for="h in item.history">
            <div>
              <b>V{{ h.version }}　{{ h.name }}</b>
              {{ h.redirect ? "并入 " + h.redirect : h.category
              }}<small
                >{{ h.applicant || h.origin }} → {{ h.actor }}　{{
                  date(h.published)
                }}</small
              ><small>{{ h.note }}　{{ h.decision }}</small>
            </div>
          </div>
        </template>
        <template
          v-else-if="
            ['新增标准', '修订标准', '纳入管理', '解除合并'].includes(mode)
          "
        >
          <div class="form49">
            <label
              >类别<select v-model="form.kind" :disabled="!!item.kind">
                <option v-for="k in kinds">{{ k }}</option>
              </select></label
            >
            <label
              >主编码<input
                v-model="form.code"
                :disabled="!!item.code"
                maxlength="32"
                placeholder="例如 MAT-001"
            /></label>
            <label
              >标准名称<input
                v-model="form.name"
                :disabled="!!item.origin"
                maxlength="100"
            /></label>
            <label
              >分类规格<input
                v-model="form.category"
                :disabled="!!item.origin"
                maxlength="60"
            /></label>
          </div>
          <label
            >本厂标识<input
              v-model="form.local"
              :disabled="!!item.local"
              maxlength="160"
              placeholder="可选，填写现有物料、产品编码或客户、供应商原名"
          /></label>
          <p>
            主编码按类别唯一。绑定后不可换绑，发布不会新建或修改原业务档案。
          </p>
          <button class="primary49" @click="preview([form])" :disabled="busy">
            清洗预检
          </button>
        </template>
        <template v-else-if="details.length">
          <p v-if="mode === '变更审核'">
            {{ item.actor }} · {{ date(item.created) }}　{{ item.note }}
          </p>
          <p v-else>
            已标准化
            {{ details.length }}
            条。核对每一行后提交，由另一位有审核权限的人员审批。
          </p>
          <div class="scroll49">
            <table>
              <thead>
                <tr>
                  <th>类别 / 编码</th>
                  <th>标准名称</th>
                  <th>分类规格</th>
                  <th>本厂标识</th>
                  <th>变更</th>
                </tr>
              </thead>
              <tbody>
                <tr
                  v-for="(x, j) in details.slice(
                    segment * 20,
                    segment * 20 + 20,
                  )"
                >
                  <td>
                    {{ x.kind }}<small>{{ x.code }}</small>
                  </td>
                  <td>
                    {{ x.name
                    }}<small v-if="prev(x)"
                      >原 {{ prev(x)?.name }} / {{ prev(x)?.category }}</small
                    >
                    <small
                      v-if="
                        mode === '清洗与确认' &&
                        originals[segment * 20 + j]?.name !== x.name
                      "
                      >清洗前 {{ originals[segment * 20 + j]?.name }}</small
                    >
                  </td>
                  <td>{{ x.category }}</td>
                  <td>{{ x.local || "—" }}</td>
                  <td>
                    {{
                      x.redirect
                        ? "并入 " + x.redirect
                        : prev(x)?.redirect
                          ? "解除合并"
                          : x.version
                            ? "V" + x.version + " → V" + (x.version + 1)
                            : "新增"
                    }}
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
          <div v-if="details.length > 20" class="bar49">
            <button :disabled="segment === 0" @click="segment--">
              前 20 条</button
            >{{ segment + 1 }} / {{ Math.ceil(details.length / 20)
            }}<button
              :disabled="(segment + 1) * 20 >= details.length"
              @click="segment++"
            >
              后 20 条
            </button>
          </div>
          <p v-if="mode === '变更审核' && item.approved != null">
            {{ item.approved ? "已批准" : "已驳回" }} · {{ item.reviewer }}　{{
              item.decision
            }}
          </p>
          <template
            v-else-if="
              mode === '清洗与确认' ||
              (board.canReview && board.login !== item.actor)
            "
          >
            <label
              >处理依据<textarea
                v-model.trim="note"
                maxlength="200"
                placeholder="至少 4 个字，避免填写敏感信息"
              ></textarea>
            </label>
            <div class="bar49" v-if="mode === '变更审核'">
              <button
                class="primary49"
                :disabled="busy || note.length < 4"
                @click="apply('approve')"
              >
                <ShieldCheck />批准发布</button
              ><button
                :disabled="busy || note.length < 4"
                @click="apply('reject')"
              >
                驳回申请
              </button>
            </div>
            <button
              v-else
              class="primary49"
              :disabled="busy || note.length < 4"
              @click="apply('submit')"
            >
              提交变更
            </button>
          </template>
          <small v-else>等待其他有权限的人员审核</small>
        </template>
        <template v-else-if="mode === '分发标准' || mode === '分发详情'">
          <div class="intro49">
            {{ item.code }} · V{{ item.version }}　{{ item.name
            }}<small>{{ item.category }}</small>
          </div>
          <label v-if="mode === '分发标准'"
            >接收工厂<select v-model="plant">
              <option value="">选择分厂</option>
              <option v-for="x in board.plants" :value="x.code">
                {{ x.name }} · {{ x.code }}
              </option>
            </select></label
          >
          <template v-else>
            <p>{{ item.actor }} → {{ item.destination }}　{{ item.note }}</p>
            <p v-if="item.accepted != null">
              {{ item.accepted ? "已接收" : "已退回" }} ·
              {{ item.reviewer }}　{{ item.feedback }}
            </p>
            <p v-else-if="item.stale">总部已发布新版本，此版本不能接收。</p>
            <template v-else-if="!board.head">
              <p>
                {{
                  item.existing
                    ? "本地 V" + item.existing + " · " + item.before
                    : "本地暂无同编码标准"
                }}
              </p>
              <label
                >本厂标识<input
                  v-model="local"
                  :disabled="!!item.local"
                  placeholder="选填，本厂已有编码或客户供应商原名"
              /></label>
            </template>
          </template>
          <template
            v-if="mode === '分发标准' || (!board.head && item.accepted == null)"
          >
            <label
              >处理依据<textarea v-model.trim="note" maxlength="200"></textarea>
            </label>
            <button
              class="primary49"
              v-if="mode === '分发标准'"
              :disabled="busy || !plant || note.length < 4"
              @click="apply('send')"
            >
              确认分发
            </button>
            <div class="bar49" v-else>
              <button
                class="primary49"
                :disabled="busy || item.stale || note.length < 4"
                @click="apply('accept')"
              >
                接收标准</button
              ><button
                :disabled="busy || note.length < 4"
                @click="apply('decline')"
              >
                退回标准
              </button>
            </div>
          </template>
        </template>
        <p class="alert49" role="alert" v-if="error">{{ error }}</p>
      </div>
    </dialog>
  </section>
</template>

<style scoped>
.master49 {
  --ink: #19394a;
  --sub: #607589;
  --green: #087969;
  --border: #dbe6eb;
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 16px;
  color: var(--ink);
  font-size: 14px;
  min-width: 0;
}
.master49 :is(h2, h3, p) {
  margin: 0;
}
.master49 h2 {
  font-size: 20px;
  letter-spacing: 0.2px;
}
.master49 h3 {
  font-size: 15px;
  margin-top: 10px;
}
.master49 :is(small, em) {
  color: var(--sub);
  font-size: 12px;
  font-weight: 400;
  font-style: normal;
  line-height: 1.65;
}
.master49 small {
  display: block;
}
.bar49,
.master49 button,
.master49 h3,
.line49 {
  display: flex;
  align-items: center;
  gap: 8px;
}
.bar49 {
  flex-wrap: wrap;
}
.grow49 {
  flex: 1;
}
.top49 .grow49 {
  min-width: 165px;
}
.master49 svg {
  width: 16px;
  height: 16px;
  flex-shrink: 0;
}
.brand49 {
  width: 46px;
  height: 46px;
  background: var(--green);
  color: white;
  display: grid;
  place-items: center;
  border-radius: 14px;
  margin-right: 5px;
}
.brand49 svg {
  width: 23px;
  height: 23px;
}
.master49 button {
  font-size: 13px;
  font-weight: 550;
  border-radius: 8px;
  min-height: 36px;
  padding: 7px 13px;
  background: white;
  border: 1px solid var(--border);
  color: var(--ink);
  justify-content: center;
}
.master49 button:hover:not(:disabled),
.master49 button.on49 {
  background: #e6f6f0;
  color: var(--green);
  border-color: #a7d4c7;
}
.master49 button.primary49 {
  background: var(--green);
  color: white;
  border-color: var(--green);
}
.master49 button.primary49:hover:not(:disabled) {
  background: #066451;
  color: white;
}
.stats49 {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 14px;
}
.stats49 > div,
.sheet49 {
  min-width: 0;
  background: white;
  border-radius: 13px;
  border: 1px solid var(--border);
  overflow: hidden;
}
.stats49 > div {
  padding: 16px 20px;
  display: grid;
  gap: 4px;
}
.stats49 b {
  font-size: 26px;
  font-variant-numeric: tabular-nums;
}
.stats49 > div:first-child b {
  color: var(--green);
}
.stats49 progress {
  accent-color: var(--green);
  width: 100%;
  height: 5px;
}
.master49 .warn49 {
  color: #b6621d;
}
.tabs49 {
  padding: 9px 16px;
  border-bottom: 1px solid var(--border);
  gap: 4px;
}
.tabs49 button {
  border-color: transparent;
}
.filters49,
.foot49 {
  padding: 15px 18px;
}
.master49 :is(input:not([hidden]), select, textarea) {
  max-width: 100%;
  min-width: 0;
  min-height: 36px;
  border: 1px solid #d0dee6;
  border-radius: 8px;
  padding: 8px 10px;
  font: inherit;
  background: white;
  color: var(--ink);
}
.filters49 input {
  width: min(230px, 100%);
}
.filters49 select {
  width: auto;
}
.master49 label {
  display: grid;
  gap: 6px;
  font-size: 13px;
  font-weight: 550;
}
.master49 textarea {
  min-height: 68px;
}
.scroll49 {
  overflow: auto;
  max-width: 100%;
}
.master49 table {
  font-size: 13px;
  width: 100%;
  border-collapse: collapse;
}
.master49 :is(td, th) {
  text-align: left;
  padding: 12px 16px;
  border-bottom: 1px solid #ebf0f2;
  white-space: normal;
  overflow-wrap: anywhere;
  min-width: 88px;
  max-width: 275px;
}
.master49 th {
  background: #f4f8fa;
  color: var(--sub);
  font-weight: 550;
  white-space: nowrap;
}
.master49 td button {
  border: 0;
  background: transparent;
  color: var(--green);
  padding: 4px;
  white-space: nowrap;
}
.master49 tbody tr:hover {
  background: #f9fcfb;
}
.master49 td small {
  margin-top: 4px;
}
.master49 mark,
.kind49 {
  display: inline-flex;
  color: var(--green);
  background: #e4f6ef;
  padding: 4px 9px;
  font-size: 12px;
  border-radius: 6px;
  font-weight: 500;
}
.master49 .neutral49 {
  color: #697b8b;
  background: #eff3f5;
}
.kind49 {
  color: #34658d;
  background: #edf4fb;
}
.master49 .empty49 {
  padding: 46px;
  color: var(--sub);
  text-align: center;
}
.master49 dialog {
  width: min(680px, 94vw);
  max-height: 88vh;
  padding: 22px;
  border: 0;
  border-radius: 16px;
  color: inherit;
}
.master49 dialog::backdrop {
  background: #102f4566;
}
.body49 {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 15px;
  padding-top: 16px;
  overflow-wrap: anywhere;
}
.body49 p {
  font-size: 13px;
  line-height: 1.7;
  color: #4e657a;
}
.body49 .bar49 button {
  flex: 1;
}
.intro49,
.path49,
.master49 .alert49,
.master49 .ok49 {
  padding: 12px 14px;
  border-radius: 10px;
  line-height: 1.7;
  background: #f1f6fa;
}
.intro49 b {
  font-size: 18px;
}
.path49,
.master49 .ok49 {
  background: #e9f8f1;
  color: #096957;
}
.master49 .alert49 {
  color: #ae462d;
  background: #fff2ec;
}
.line49 {
  padding: 10px 0;
  justify-content: space-between;
  border-bottom: 1px solid var(--border);
}
.form49 {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 15px;
}
@media (max-width: 800px) {
  .stats49 {
    grid-template-columns: 1fr 1fr;
    gap: 9px;
  }
  .stats49 > div {
    padding: 11px;
  }
  .stats49 b {
    font-size: 21px;
  }
  .master49 :is(td, th) {
    padding: 10px;
    min-width: 76px;
  }
  .tabs49,
  .filters49,
  .foot49 {
    padding: 10px;
  }
  .master49 button {
    padding: 6px 9px;
  }
  .form49 {
    grid-template-columns: 1fr;
  }
  .top49 .grow49 {
    flex-basis: 70%;
  }
  .master49 dialog {
    padding: 15px;
  }
  .master49 .filters49 input:not([hidden]) {
    flex: 1 1 120px;
    min-width: 108px;
  }
  .directory49 thead {
    display: none;
  }
  .master49 .directory49 tbody {
    display: grid;
    gap: 8px;
    padding: 10px;
  }
  .master49 .directory49 tr {
    border: 1px solid var(--border);
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 9px;
    border-radius: 11px;
    padding: 12px;
  }
  .master49 .directory49 td {
    min-width: 0;
    padding: 0;
    border: 0;
  }
  .directory49 td:nth-child(2) {
    width: 70%;
  }
  .directory49 td:nth-child(5)::after {
    content: " 分";
  }
  .directory49 td:last-child {
    margin-left: auto;
  }
}
</style>
