<script setup lang="ts">
import { ref, computed, watch, nextTick, onBeforeUnmount } from 'vue';
import {
  GitBranch,
  RefreshCw,
  Plus,
  ArrowDown,
  ArrowUp,
  Trash2,
  Clock3,
  ChevronRight,
  X,
  Send,
  Users,
  Search,
} from 'lucide-vue-next';
import { request, type Row } from './api';
const props = defineProps<{ offline: boolean; shortcut?: Row }>();
const emit = defineEmits<{ done: [] }>();
const tab = ref(props.shortcut?.tab==='我发起的' ? '我发起的' : '待我审批'),
  q = ref(props.shortcut?.scan || ''),
  page = ref(0),
  data = ref<Row>({}),
  busy = ref(false),
  fail = ref(''),
  notice = ref('');
const board = computed<Row>(() => data.value.board || {}),
  admin = computed(() => data.value.admin),
  actor = computed(() => data.value.actor);
const tabs = computed(() => [
  '待我审批',
  '我发起的',
  '我经办的',
  ...(admin.value ? ['全部流程', '流程设计', '发布记录'] : []),
]);
const labels: Row = {
  approve: '同意',
  reject: '驳回',
  delegate: '委托',
  assign: '改派',
  remind: '催办',
  withdraw: '撤销',
  submit: '发起申请',
  publish: '发布流程',
};
const templates = computed<Row[]>(() => board.value.templates || []);
const kind = ref('采购'),
  branches = ref<Row[]>([]),
  testZone = ref('原料库'),
  testAmount = ref(1000);
const selected = computed(() =>
  templates.value.find((t) => t.kind === kind.value),
);
const forms = computed(() =>
  templates.value.filter(
    (t) => t.enabled && data.value.kinds?.indexOf(t.kind) >= 3,
  ),
);
const preview = computed(
  () =>
    branches.value
      .filter(
        (b) =>
          b.minimum <= testAmount.value &&
          (!b.zone || b.zone === testZone.value),
      )
      .sort(
        (a, b) => b.minimum - a.minimum || Number(!!b.zone) - Number(!!a.zone),
      )[0],
);
function node() {
  return { name: '主管审核', mode: '或签', minutes: 1440, people: [] };
}
function branch(minimum = 0) {
  return { minimum, zone: '', steps: [node()] };
}
function loadTemplate() {
  branches.value = selected.value?.branches
    ? JSON.parse(JSON.stringify(selected.value.branches))
    : [branch()];
}
const people = (k: string): Row[] =>
  (data.value.people || []).filter((p: Row) =>
    k === '采购'
      ? p.purchase
      : ['付款', '退款'].includes(k)
        ? p.finance
        : p.general,
  );
const fmt = (value: string) =>
  new Date(value).toLocaleString('zh-CN', { hour12: false });
const money = (value: number) =>
  value.toLocaleString('zh-CN', {
    minimumFractionDigits: 2,
    maximumFractionDigits: 7,
  });
const move = (list: Row[], i: number, offset: number) =>
  list.splice(i + offset, 0, ...list.splice(i, 1));
const person = (login: string) =>
  data.value.people?.find((p: Row) => p.login === login)?.name || login;
const current = (r: Row) => r.route.steps[r.step];
const tasks = (r: Row) =>
  r.tasks.filter((t: Row) => t.step === r.step && !t.voted);
const myTask = (r: Row) =>
  tasks(r).find((t: Row) => t.assignee === actor.value);
const dialog = ref<HTMLDialogElement>(),
  command = ref<Row>({}),
  row = ref<Row>(),
  problem = ref(''),
  retry = ref<Row>();
const pending = computed(() => board.value.pending || 0);
const showing = computed(
  () => tab.value !== '流程设计' && tab.value !== '发布记录',
);
let generation = 0;
function reset() {
  data.value = {};
  branches.value = [];
  notice.value = '';
  fail.value = '';
  dialog.value?.close();
  row.value = undefined;
  command.value = {};
  retry.value = undefined;
}
async function read() {
  if (props.offline) return;
  const id = ++generation;
  busy.value = true;
  fail.value = '';
  try {
    const next = await request(
      'workflow?' +
        new URLSearchParams({
          tab: showing.value ? tab.value : '待我审批',
          q: q.value,
          page: String(page.value),
        }),
    );
    if (id !== generation) return;
    data.value = next;
    if (tab.value === '流程设计') loadTemplate();
  } catch (e) {
    if (id === generation) {
      reset();
      fail.value = (e as Error).message;
    }
  } finally {
    if (id === generation) busy.value = false;
  }
}
function select(name: string) {
  tab.value = name;
  page.value = 0;
  q.value = '';
  notice.value = '';
  read();
}
function open(action: string, r?: Row, enabled = true) {
  if (busy.value || props.offline) return;
  row.value = r;
  problem.value = '';
  retry.value = undefined;
  const c: Row = { action, id: crypto.randomUUID(), note: '' };
  if (r) {
    c.ticket = r.ticket;
    c.revision = r.revision;
  }
  if (action === 'publish')
    Object.assign(c, {
      kind: kind.value,
      enabled,
      branches: branches.value,
      revision: selected.value?.version || 0,
    });
  if (action === 'submit')
    Object.assign(c, { kind: forms.value[0]?.kind, amount: 0, title: '' });
  if (action === 'assign') c.owner = tasks(r!)[0]?.owner;
  command.value = c;
  nextTick(() => dialog.value?.showModal());
}
async function send() {
  if (props.offline || busy.value) return;
  const c = retry.value || JSON.parse(JSON.stringify(command.value));
  busy.value = true;
  problem.value = '';
  const id = generation;
  try {
    const result = await request('workflow', c);
    if (generation !== id) return;
    dialog.value?.close();
    if (c.action === 'submit') {
      tab.value = '我发起的';
      q.value = '';
      page.value = 0;
    }
    notice.value =
      c.action === 'publish'
        ? (c.enabled ? '已发布' : '已停用') +
          ' · ' +
          c.kind +
          ' v' +
          result.version
        : labels[c.action] + '成功 · ' + result.status;
    retry.value = undefined;
    emit('done');
    await read();
  } catch (e: any) {
    if (generation !== id) return;
    if (!e.status || e.status >= 500) {
      retry.value = c;
      problem.value = '未确认办理结果，请使用原操作号重试。';
    } else problem.value = e.message;
  } finally {
    if (id === generation) busy.value = false;
  }
}
watch(
  () => props.offline,
  (off) => {
    ++generation;
    busy.value = false;
    reset();
    if (!off) read();
  },
  { immediate: true },
);
const timer = setInterval(() => {
  if (
    !busy.value &&
    showing.value &&
    !dialog.value?.open &&
    !props.offline &&
    !document.hidden
  )
    read();
}, 30000);
onBeforeUnmount(() => {
  ++generation;
  clearInterval(timer);
});
</script>
<template>
  <section class="flowdesk">
    <div class="wfbar">
      <div>
        <h2>流程审批</h2>
        <small>当前工厂 · 在线办理 · 审批全程留痕</small>
      </div>
      <div class="wfbuttons">
        <button :disabled="busy || offline" @click="read">
          <RefreshCw :size="15" />刷新
        </button>
        <button
          class="wfprimary"
          :disabled="busy || offline || !forms.length"
          @click="open('submit')"
        >
          <Plus :size="16" />发起申请
        </button>
      </div>
    </div>
    <p v-if="offline" class="wferror">已离线，恢复连接后才能查看和办理审批。</p>
    <template v-else>
      <div class="wftabs">
        <button
          v-for="t in tabs"
          :key="t"
          :class="{ on: tab === t }"
          :disabled="busy"
          @click="select(t)"
        >
          {{ t }}<b v-if="t === '待我审批' && pending">{{ pending }}</b>
        </button>
      </div>
      <p v-if="fail" role="alert" class="wferror">{{ fail }}</p>
      <p v-else-if="notice" class="wfok" role="status">{{ notice }}</p>
      <template v-if="admin && tab === '流程设计'">
        <article>
          <div class="wfbar">
            <label
              >业务类型<select
                aria-label="业务类型"
                v-model="kind"
                @change="loadTemplate"
              >
                <option v-for="k in data.kinds" :key="k">{{ k }}</option>
              </select></label
            >
            <div>
              <span class="wfchip">{{
                selected?.enabled ? '已启用' : '未启用'
              }}</span>
              当前版本 v{{ selected?.version || 0 }}
            </div>
            <div class="wfbuttons">
              <button
                v-if="selected?.enabled"
                class="wfdanger"
                @click="open('publish', undefined, false)"
              >
                停用模板
              </button>
              <button class="wfprimary" @click="open('publish')">
                <Send :size="15" />发布流程
              </button>
            </div>
          </div>
          <p v-if="kind === '采购'">
            启用后采购需填单价，金额按数量乘单价计算。审批人须有采购批准和驳回权限。
          </p>
          <p v-else-if="['付款', '退款'].includes(kind)">
            应付登记提交后暂不入账，最后批准时校验凭证与余额。审批人须有付款权限。
          </p>
          <p v-else>
            用于内部申请，批准后留存结果，不会自动记账、排班或发出维修单。
          </p>
          <small
            >按金额选择满足条件的最高档位，金额相同时指定仓区优先。同一路径不能重复选人，申请人不得担任审批人。发布仅影响新单，离开此页或刷新会重置未发布修改。</small
          >
        </article>
        <div class="wfbar">
          <h3><GitBranch :size="18" />金额分支</h3>
          <button
            :disabled="branches.length >= 8"
            @click="
              branches.push(
                branch(Number(branches.at(-1)?.minimum || 0) + 1000),
              )
            "
          >
            <Plus :size="14" />增加金额分支
          </button>
        </div>
        <article
          v-for="(b, i) in branches"
          :key="i"
          :class="{ wfmatch: preview === b }"
        >
          <div class="wfbar">
            <div class="wfbuttons">
              <label v-if="kind === '采购'"
                >适用仓区<select
                  aria-label="适用仓区"
                  v-model="b.zone"
                  :disabled="i === 0"
                >
                  <option value="">全部仓区</option>
                  <option>原料库</option>
                  <option>冷库</option>
                  <option>包材库</option>
                </select></label
              >
              <b>分支 {{ i + 1 }}</b
              ><label
                >金额 ≥<input
                  aria-label="分支起点"
                  type="number"
                  min="0"
                  step=".01"
                  :disabled="i === 0"
                  v-model.number="b.minimum"
                />
                元</label
              ><span v-if="preview === b" class="wfchip">预览命中</span>
            </div>
            <button v-if="i" @click="branches.splice(i, 1)" class="wfdanger">
              删除分支
            </button>
          </div>
          <div v-for="(n, j) in b.steps" :key="j" class="wfnode">
            <div class="wfbar">
              <strong>第 {{ Number(j) + 1 }} 级</strong>
              <div class="wfbuttons">
                <button
                  aria-label="上移"
                  :disabled="!j"
                  @click="move(b.steps, Number(j), -1)"
                >
                  <ArrowUp :size="15" />
                </button>
                <button
                  aria-label="下移"
                  :disabled="j === b.steps.length - 1"
                  @click="move(b.steps, Number(j), 1)"
                >
                  <ArrowDown :size="15" />
                </button>
                <button
                  aria-label="删除节点"
                  :disabled="b.steps.length === 1"
                  @click="b.steps.splice(j, 1)"
                >
                  <Trash2 :size="15" />
                </button>
              </div>
            </div>
            <div class="wfinputs">
              <label>节点名称<input maxlength="36" v-model="n.name" /></label>
              <label
                >签核方式<select v-model="n.mode">
                  <option>或签</option>
                  <option>会签</option>
                </select></label
              >
              <label
                >时限（分钟）<input
                  type="number"
                  min="1"
                  max="43200"
                  v-model.number="n.minutes"
              /></label>
            </div>
            <div class="wfpeople">
              <label v-for="u in people(kind)" :key="u.login"
                ><input type="checkbox" v-model="n.people" :value="u.login" />{{
                  u.name
                }}
                · {{ u.login }}</label
              >
            </div>
            <small
              >{{
                n.mode === '会签' ? '全部同意才通过' : '任意一人同意即可'
              }}，一人驳回即终止。已选 {{ n.people.join('、') || '无' }}</small
            >
          </div>
          <button :disabled="b.steps.length >= 8" @click="b.steps.push(node())">
            <Plus :size="15" />增加审批节点
          </button>
        </article>
        <article>
          <label v-if="kind === '采购'"
            >试算仓区<select aria-label="试算仓区" v-model="testZone">
              <option>原料库</option>
              <option>冷库</option>
              <option>包材库</option>
            </select></label
          >
          <label
            >试算金额<input
              aria-label="试算金额"
              v-model.number="testAmount"
              type="number"
              min="0"
              step=".01"
            />
            元</label
          >
          <div class="wfpath">
            <b>发起</b
            ><template v-for="(n, j) in preview?.steps" :key="j"
              ><ChevronRight :size="15" /><span
                >{{ n.name }} · {{ n.mode }}（{{ n.people.length }} 人）</span
              ></template
            ><ChevronRight :size="15" /><b>办结</b>
          </div>
        </article>
      </template>
      <template v-else-if="admin && tab === '发布记录'">
        <small>最近 50 次模板变更</small>
        <article v-for="r in board.versions" :key="r.kind + r.version">
          <div class="wfbar">
            <strong
              >{{ r.kind }} · v{{ r.version }} ·
              {{ r.enabled ? '启用' : '停用' }}</strong
            ><small>{{ r.actor }} · {{ fmt(r.created) }}</small>
          </div>
          <p>{{ r.note }}</p>
          <details>
            <summary>查看版本</summary>
            <div v-for="b in r.branches" :key="b.minimum" class="wfpath">
              {{ b.zone }} ≥ {{ b.minimum }} 元
              <span v-for="n in b.steps" :key="n.name"
                >{{ n.name }} · {{ n.mode }} · {{ n.people.join('、') }} ·
                {{ n.minutes }} 分钟</span
              >
            </div>
          </details>
        </article>
      </template>
      <template v-else-if="data.actor">
        <div class="wfbar">
          <div class="wfbuttons">
            <b>{{ pending }} 笔待我审批</b
            ><span v-if="board.overdue" class="wflate"
              ><Clock3 :size="14" />超时 {{ board.overdue }} 笔</span
            >
          </div>
          <form
            class="wfbuttons"
            @submit.prevent="
              page = 0;
              read();
            "
          >
            <input
              aria-label="查询流程"
              placeholder="单号、申请人或主题"
              v-model="q"
            /><button><Search :size="15" />查询</button>
          </form>
        </div>
        <article v-if="!board.items?.length" class="wfblank">
          <Users :size="25" />
          <h3>{{ busy ? '正在加载' : '当前没有符合条件的流程' }}</h3>
          <p>采购与付款从原业务页面提交，内部申请从本页发起。</p>
          <small v-if="!forms.length">管理员发布内部申请模板后即可发起。</small>
        </article>
        <article v-for="r in board.items" :key="r.ticket">
          <div class="wfbar">
            <div>
              <small
                >{{ r.kind }} · v{{ r.version }}　{{ r.requester }} 提交于
                {{ fmt(r.created) }}</small
              >
              <h3>{{ r.title }}</h3>
            </div>
            <div class="wfbuttons">
              <strong>¥ {{ money(r.amount) }}</strong
              ><span :class="r.overdue ? 'wflate' : 'wfchip'">{{
                r.status
              }}</span>
            </div>
          </div>
          <div v-if="r.payload.form" class="flow-fields">
            <strong>扩展表单 · {{ r.payload.form }} · V{{r.payload.version}}</strong>
            <p v-for="f in r.payload.fields" :key="f.label">{{ f.label }}　{{ f.value || '未填写' }}</p>
          </div>
          <p v-if="r.payload.note">{{ r.payload.note }}</p>
          <p v-if="r.kind === '采购'">
            {{ r.payload.zone }} · 数量 {{ r.payload.qty }} · 单价
            {{ r.payload.price }} 元 · 交期 {{ r.payload.due }}
          </p>
          <p v-if="r.payload.booked">
            凭证 {{ r.payload.reference }} · 记账日 {{ r.payload.booked }}
          </p>
          <div class="wfpath">
            <template v-for="(n, j) in r.route.steps" :key="j">
              <ChevronRight v-if="j" :size="16" /><span
                :class="{
                  wfnow: r.step === j && r.status === '待审批',
                  wffinished: r.step > j || r.status === '已批准',
                }"
                >{{ Number(j) + 1 }}. {{ n.name }} · {{ n.mode }}</span
              >
            </template>
          </div>
          <div v-if="r.status === '待审批'" class="wfbar">
            <div>
              <p>
                待
                {{
                  tasks(r)
                    .map(
                      (t: Row) => person(t.assignee) + ' (' + t.assignee + ')',
                    )
                    .join('、')
                }}
                审批
              </p>
              <small :class="{ wflate: r.overdue }"
                >{{ r.overdue ? '已超时' : '截止' }} {{ fmt(r.due) }}</small
              >
              <b
                v-if="
                  r.history.some(
                    (h: Row) =>
                      h.step === r.step && h.decision.includes('催办'),
                  )
                "
                class="wflate"
                >已催办</b
              >
            </div>
            <div class="wfbuttons">
              <template v-if="r.mine">
                <button class="wfprimary" @click="open('approve', r)">
                  同意
                </button>
                <button class="wfdanger" @click="open('reject', r)">
                  驳回
                </button>
                <button
                  v-if="myTask(r)?.owner === actor"
                  @click="open('delegate', r)"
                >
                  委托
                </button>
              </template>
              <button
                v-if="r.requester === actor"
                class="wfdanger"
                @click="open('withdraw', r)"
              >
                撤销
              </button>
              <button
                v-if="r.requester === actor || admin"
                @click="open('remind', r)"
              >
                催办
              </button>
              <button v-if="admin" @click="open('assign', r)">改派</button>
            </div>
          </div>
          <details>
            <summary>审批记录 · {{ r.history.length }} 条</summary>
            <small>{{ r.ticket }} · 命中金额 ≥ {{ r.route.minimum }} 元</small>
            <div class="wfhistory" v-for="h in r.history" :key="h.operation">
              <b>{{ h.actor }} · {{ h.decision }}</b
              >　<small>{{ fmt(h.created) }} · 第 {{ h.step + 1 }} 级</small>
              <p>{{ h.note }}</p>
            </div>
          </details>
        </article>
        <div class="wfbuttons" v-if="page || board.more">
          <button
            :disabled="!page"
            @click="
              page--;
              read();
            "
          >
            上一页</button
          >第 {{ page + 1 }} 页<button
            :disabled="!board.more"
            @click="
              page++;
              read();
            "
          >
            下一页
          </button>
        </div>
      </template>
    </template>
    <dialog ref="dialog" @cancel="busy && $event.preventDefault()">
      <form @submit.prevent="send">
        <div class="wfbar">
          <h3>
            {{
              command.action === 'publish' && !command.enabled
                ? '停用模板'
                : labels[command.action]
            }}
          </h3>
          <button
            type="button"
            aria-label="关闭"
            :disabled="busy"
            @click="dialog?.close()"
          >
            <X :size="15" />
          </button>
        </div>
        <p v-if="row">
          {{ row.title }} · ¥ {{ money(row.amount) }} · {{ current(row).name }}
        </p>
        <p v-if="command.action === 'publish'">
          {{ command.kind }} · v{{
            command.revision + 1
          }}，已发起流程仍按原版本办理。
        </p>
        <fieldset :disabled="busy || !!retry">
          <template v-if="command.action === 'submit'">
            <label
              >申请类别<select v-model="command.kind" required>
                <option v-for="t in forms" :key="t.kind">{{ t.kind }}</option>
              </select></label
            >
            <label
              >申请主题<input
                v-model.trim="command.title"
                maxlength="80"
                required
            /></label>
            <label
              >申请金额（元）<input
                type="number"
                v-model.number="command.amount"
                min="0"
                step=".01"
                required
            /></label>
          </template>
          <label v-if="command.action === 'assign' && row"
            >原审批席位<select v-model="command.owner">
              <option v-for="t in tasks(row)" :key="t.owner" :value="t.owner">
                {{ t.owner }} · 当前 {{ t.assignee }}
              </option>
            </select></label
          >
          <label v-if="['delegate', 'assign'].includes(command.action) && row"
            >交给<select v-model="command.target" required>
              <option
                v-for="p in people(row.kind).filter(
                  (x) => x.login !== row?.requester,
                )"
                :key="p.login"
                :value="p.login"
              >
                {{ p.name }} · {{ p.login }}
              </option>
            </select></label
          >
          <label
            >办理说明<textarea
              v-model.trim="command.note"
              minlength="2"
              maxlength="200"
              required
              rows="3"
            ></textarea>
          </label>
        </fieldset>
        <p v-if="problem" class="wferror" role="alert">{{ problem }}</p>
        <button class="wfprimary" :disabled="busy || offline">
          {{
            retry
              ? '原操作号重试'
              : command.action === 'publish' && !command.enabled
                ? '确认停用'
                : '确认' + labels[command.action]
          }}
        </button>
      </form>
    </dialog>
  </section>
</template>
<style scoped>
.flowdesk {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 14px;
  overflow-wrap: anywhere;
}
.wfbar,
.wfbuttons,
.wfpeople,
.wfpath,
.wftabs,
.flowdesk h3,
.flowdesk button,
.flowdesk label,
.wflate {
  display: flex;
  align-items: center;
  gap: 9px;
  flex-wrap: wrap;
}
.wfbar {
  justify-content: space-between;
}
h2,
h3,
p {
  margin: 0;
}
h2 {
  font-size: 21px;
}
h3 {
  font-size: 16px;
}
.flowdesk small {
  color: #597088;
}
.flowdesk button,
.flowdesk select,
.flowdesk input,
.flowdesk textarea {
  border: 1px solid #d4e0e9;
  border-radius: 9px;
  min-height: 39px;
  padding: 8px 13px;
  background: white;
  color: #234361;
  max-width: 100%;
  min-width: 0;
  font: inherit;
}
.flowdesk button {
  justify-content: center;
  font-weight: 550;
}
.flowdesk button:hover {
  background: #eff8f7;
}
.flowdesk .wfprimary {
  background: #007f70;
  color: white;
  border-color: #007f70;
}
.flowdesk .wfprimary:hover {
  background: #006456;
}
.flowdesk .wfdanger,
.wferror {
  color: #ac381e;
}
.flowdesk button:disabled {
  opacity: 0.46;
}
.flowdesk article {
  background: white;
  border: 1px solid #d9e5ed;
  border-radius: 14px;
  padding: 18px;
}
.flowdesk .wfmatch {
  border-color: #319d8c;
}
.flowdesk .wftabs {
  border-bottom: 1px solid #cfdee6;
  gap: 10px;
}
.flowdesk .wftabs button {
  border: none;
  background: none;
  border-radius: 0;
  border-bottom: 3px solid transparent;
  padding: 10px;
}
.flowdesk .wftabs button.on {
  color: #007665;
  border-bottom-color: #007665;
}
.flowdesk .wftabs b,
.wfchip,
.wfok,
.wflate,
.wferror {
  padding: 4px 10px;
  border-radius: 8px;
  background: #e4f7f1;
  color: #007663;
  font-size: 13px;
}
.wflate,
.wferror {
  color: #ab471c;
  background: #fff0e2;
}
.wflate {
  display: inline-flex;
  margin-right: 6px;
}
.flowdesk p {
  margin: 8px 0;
}
.wfpath {
  padding: 12px 0;
  color: #547189;
}
.wfpath span {
  padding: 6px 12px;
  border-radius: 7px;
  background: #f0f4f8;
}
.wfpath .wfnow {
  color: #85500e;
  background: #fff0db;
  border: 1px solid #f2c887;
}
.wfpath .wffinished {
  color: #007c6a;
  background: #e2f6ee;
}
.flowdesk details {
  border-top: 1px solid var(--line);
  margin-top: 14px;
  padding-top: 11px;
}
.flowdesk summary {
  cursor: pointer;
  color: #007666;
}
.wfhistory,
.wfnode {
  border-left: 3px solid #67b6ab;
  background: #f4f9fa;
  border-radius: 4px 11px 11px 4px;
  padding: 13px;
  margin: 12px 0;
}
.wfinputs {
  display: grid;
  grid-template-columns: 2fr 1fr 1fr;
  gap: 14px;
  margin: 10px 0;
}
.wfinputs label,
.flowdesk fieldset label {
  display: grid;
  gap: 5px;
  min-width: 0;
}
.flowdesk input[type='number'] {
  max-width: 150px;
}
.wfpeople {
  padding: 6px 0;
  max-height: 180px;
  overflow: auto;
}
.wfpeople label {
  background: white;
  padding: 6px 10px;
  border-radius: 6px;
}
.flowdesk input[type='checkbox'] {
  min-height: 16px;
  width: 16px;
  height: 16px;
  accent-color: var(--green);
}
.wfblank {
  text-align: center;
  color: #516a81;
}
.wfblank h3 {
  justify-content: center;
}
.flowdesk dialog {
  width: min(440px, 94vw);
  max-height: 90vh;
  border: none;
  border-radius: 14px;
  padding: 22px;
  color: var(--ink);
}
.flowdesk dialog::backdrop {
  background: #0e26396e;
}
.flowdesk fieldset {
  display: grid;
  padding: 0;
  gap: 12px;
  border: 0;
  margin: 16px 0;
  min-width: 0;
}
@media (max-width: 720px) {
  .flowdesk article {
    padding: 13px;
  }
  .wfinputs {
    grid-template-columns: minmax(0, 1fr);
  }
  .flowdesk .wftabs {
    gap: 3px;
  }
  .flowdesk .wftabs button {
    padding: 7px 5px;
    font-size: 13px;
  }
  .wfbar {
    gap: 10px;
  }
  .wfbuttons {
    max-width: 100%;
  }
  .wfbuttons input {
    flex: 1;
  }
  .flowdesk button {
    min-height: 42px;
  }
}
</style>
