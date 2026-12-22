<script setup lang="ts">
import { ref, computed, watch, onBeforeUnmount } from 'vue';
import {
  Activity,
  ArrowDownToLine,
  ArrowUpFromLine,
  CheckCircle2,
  TriangleAlert,
  Plus,
  RefreshCw,
  X,
  Unplug,
} from 'lucide-vue-next';
import { request, date, type Row } from './api';
const p = defineProps<{ session: Row; onsite: boolean; offline: boolean }>();
const admin = computed(() => p.session.roleKey === 'admin');
const tabs = computed(() =>
  admin.value
    ? ['回传对账', '接收单据', '接入系统', '调用日志']
    : ['回传对账', '接入系统'],
);
const tab = ref('回传对账'),
  client = ref(''),
  q = ref(''),
  status = ref(''),
  page = ref(0);
const model = ref<Row>({}),
  message = ref(''),
  busy = ref(false),
  loading = ref(false),
  stamp = ref('');
const clients = computed<Row[]>(() => model.value.clients || []);
const dialog = ref<HTMLDialogElement>(),
  form = ref<Row>({}),
  failure = ref(''),
  secret = ref('');
const statusList = ['待发送', '发送中', '待重试', '已对账', '有差异', '待处理'];
const incoming: Row = {
  material: '物料建档',
  vendor: '供应商',
  customer: '客户',
  purchase: '采购申请',
  sale: '销售订单',
  work: '生产排单',
};
const outgoing: Row = {
  inventory: '收货与领退料',
  completion: '完工入库',
  delivery: '销售发运',
  purchaseStatus: '采购状态',
  finance: '成本凭证',
};
const labels: Row = {
  ...incoming,
  ...outgoing,
  create: '新增接入',
  disable: '停用',
  enable: '启用',
  rotate: '轮换密钥',
  retry: '复核重发',
  push: '主动推送',
  ack: '接收回执',
  claim: '领取消息',
  timeout: '回执超时',
  exception: '对账异常',
};
const cards = [
  ['received', '接收入账', ArrowDownToLine],
  ['pending', '待传与在途', ArrowUpFromLine],
  ['matched', '已对账', CheckCircle2],
  ['exceptions', '差异与待处理', TriangleAlert],
] as const;
const listing = computed<Row[]>(
  () =>
    model.value[
      tab.value === '调用日志'
        ? 'logs'
        : tab.value === '接收单据'
          ? 'receipts'
          : 'messages'
    ] || [],
);
function poller(r: Row) {
  return r.scopes.some((k: string) => !!outgoing[k]);
}
function key(r: Row) {
  return r.result.wo || r.result.sale || r.result.po || r.result.key || '—';
}
function money(v: string | number) {
  return v == null ? '—' : String(v);
}
let seq = 0;
async function read(reset = false, auto = false) {
  if (reset) page.value = 0;
  const gen = ++seq;
  if (p.offline) {
    message.value = '接口监控需要联网';
    return;
  }
  loading.value = true;
  if (!auto) {
    message.value = '';
    model.value = { clients: clients.value };
  }
  try {
    const params = new URLSearchParams({
      client: client.value,
      q: q.value.trim(),
      page: String(page.value),
      status: tab.value === '回传对账' ? status.value : '',
    });
    const data = await request('integration?' + params);
    if (gen === seq) {
      model.value = data;
      message.value = '';
      stamp.value = new Date().toLocaleTimeString('zh-CN', { hour12: false });
    }
  } catch (e: any) {
    if (gen === seq) message.value = e.message;
  } finally {
    if (gen === seq) loading.value = false;
  }
}
function choose(t: string) {
  tab.value = t;
  q.value = '';
  status.value = '';
  read(true);
}
function inspect(c: string) {
  client.value = c;
  choose('回传对账');
}
function open(action: string, row?: Row) {
  failure.value = '';
  secret.value = '';
  form.value = {
    action,
    revision: row?.revision || 0,
    code: row?.code || '',
    id: row?.id,
    note: '',
    name: row?.name || '',
    adapter: '标准 JSON',
    scopes: [],
    push: false,
  };
  dialog.value?.showModal();
}
async function save() {
  if (busy.value || p.offline) return;
  busy.value = true;
  failure.value = '';
  try {
    const { action, id, note, revision } = form.value;
    const r =
      action === 'retry'
        ? await request('integration/retry', { id, note, revision })
        : await request('integration/clients', form.value);
    if (r.secret) {
      secret.value = r.secret;
      tab.value = '接入系统';
      client.value = '';
      q.value = '';
    } else dialog.value?.close();
    await read(true);
  } catch (e: any) {
    failure.value = e.message;
  } finally {
    busy.value = false;
  }
}
watch(
  () => p.offline,
  () => read(),
  { immediate: true },
);
const timer = window.setInterval(() => {
  if (
    !document.hidden &&
    !loading.value &&
    !dialog.value?.open &&
    !p.offline &&
    page.value === 0 &&
    !q.value
  )
    read(false, true);
}, 20000);
onBeforeUnmount(() => {
  seq++;
  clearInterval(timer);
});
</script>
<template>
  <section class="erpDesk">
    <div class="line">
      <div>
        <h2>ERP 集成与开放接口</h2>
        <small
          >{{ session.factoryName }} ·
          {{ stamp ? '更新于 ' + stamp : '正在连接' }}</small
        >
      </div>
      <div class="ops">
        <button class="btn" :disabled="offline || loading" @click="read()">
          <RefreshCw :size="15" />刷新
        </button>
        <button
          v-if="admin && onsite"
          class="primary"
          :disabled="offline"
          @click="open('create')"
        >
          <Plus :size="16" />新增接入
        </button>
      </div>
    </div>
    <p v-if="message" role="alert" class="warning">{{ message }}</p>
    <div class="metrics">
      <div v-for="[field, title, icon] in cards" :key="field" :class="field">
        <component :is="icon" :size="20" /><span>{{ title }}</span
        ><strong>{{ model[field] ?? '—' }}</strong>
      </div>
    </div>
    <div class="tabs">
      <button
        v-for="t in tabs"
        :class="{ chosen: tab === t }"
        @click="choose(t)"
      >
        {{ t }}
      </button>
    </div>
    <form
      class="filters"
      v-if="tab !== '接入系统'"
      @submit.prevent="read(true)"
    >
      <select aria-label="接入系统筛选" v-model="client" @change="read(true)">
        <option value="">全部系统</option>
        <option v-for="c in clients" :value="c.code">
          {{ c.name }} · {{ c.code }}
        </option>
      </select>
      <select
        v-if="tab === '回传对账'"
        aria-label="回传状态"
        v-model="status"
        @change="read(true)"
      >
        <option value="">全部状态</option>
        <option v-for="v in statusList">{{ v }}</option>
      </select>
      <input
        v-model="q"
        maxlength="96"
        :placeholder="
          tab === '调用日志'
            ? '单号、操作或账号'
            : tab === '接收单据'
              ? '来源单号、MES 单号或操作号'
              : '消息 ID 或业务单号'
        "
      />
      <button class="btn" :disabled="offline || loading">查询</button>
    </form>
    <div class="empty" v-if="!clients.length && !loading && !message">
      <Unplug :size="30" />
      <h3>尚未接入 ERP</h3>
      <p>在厂内由管理员创建接入系统，按业务选择允许接收和回传的单据。</p>
    </div>
    <template v-else-if="tab === '接入系统'">
      <p v-if="!onsite">接入配置和密钥管理仅限厂内入口。</p>
      <article v-for="r in clients" :key="r.code">
        <div class="line">
          <b>{{ r.name }} · {{ r.code }}</b
          ><span
            class="badge"
            :class="{ warn: !r.enabled || (poller(r) && !r.connected) }"
            >{{
              !r.enabled
                ? '已停用'
                : !poller(r)
                  ? '仅接收'
                  : r.connected
                    ? '近期有轮询'
                    : '未检测到轮询'
            }}</span
          >
        </div>
        <small
          >{{ r.adapter }} · {{ r.push ? 'Worker 推送' : '对端拉取' }} ·
          配置版本 {{ r.revision }}
          <template v-if="r.seen"
            >· 最近轮询 {{ date(r.seen) }}</template
          ></small
        >
        <div class="scopes">
          <span v-for="k in r.scopes">{{ labels[k] }}</span>
        </div>
        <code>/api/v1/open/{{ r.code }}/submit</code>
        <div class="ops">
          <button class="btn" @click="inspect(r.code)">查看对账</button>
          <template v-if="admin && onsite"
            ><button class="btn" :disabled="offline" @click="open('rotate', r)">
              轮换密钥
            </button>
            <button
              class="btn"
              :disabled="offline"
              @click="open(r.enabled ? 'disable' : 'enable', r)"
            >
              {{ r.enabled ? '停用' : '启用' }}
            </button></template
          >
        </div>
      </article>
    </template>
    <template v-else>
      <small v-if="tab === '回传对账'"
        >每页 30 条 · 按消息编号去重。差异单请先核对 ERP
        原单，再决定是否重发。</small
      >
      <div class="empty" v-if="!listing.length && clients.length">
        {{ loading ? '正在读取…' : '没有符合条件的记录' }}
      </div>
      <article v-for="(r, index) in listing.slice(0, 30)" :key="r.id || index">
        <template v-if="tab === '回传对账'">
          <div class="line">
            <b
              >{{ r.client }} · {{ labels[r.topic] }}
              <template v-if="r.payload">
                ·
                {{
                  r.payload.voucher ||
                  r.payload.po ||
                  r.payload.slip ||
                  r.payload.batch ||
                  r.payload.lot
                }}</template
              ></b
            >
            <strong
              class="badge"
              :class="{
                warn: ['有差异', '待处理', '待重试'].includes(r.status),
              }"
              >{{ r.status }}</strong
            >
          </div>
          <small
            >消息 {{ r.id }} · {{ date(r.created) }} · 发送
            {{ r.attempts_total }} 次</small
          >
          <div class="summary" v-if="r.payload">
            <span
              >MES
              {{
                r.topic === 'finance'
                  ? money(r.payload.amount) + ' 元'
                  : money(r.payload.qty) + ' ' + (r.payload.unit || '')
              }}</span
            >
            <span
              >ERP
              {{
                r.evidence?.Accepted
                  ? r.topic === 'finance'
                    ? money(r.evidence.Amount) +
                      ' ' +
                      (r.evidence.Currency || '')
                    : money(r.evidence.Qty)
                  : '—'
              }}</span
            >
            <span>回执单号 {{ r.remote || '—' }}</span>
          </div>
          <div class="line">
            <p v-if="r.reason" class="reason">{{ r.reason }}</p>
            <small v-if="r.status === '待重试'"
              >下次尝试 {{ date(r.due) }}</small
            >
            <button
              v-if="admin && ['待处理', '待重试', '有差异'].includes(r.status)"
              :disabled="offline"
              class="btn"
              @click="open('retry', r)"
            >
              复核重发
            </button>
          </div>
          <details v-if="r.payload">
            <summary>业务字段</summary>
            <pre>{{ JSON.stringify(r.payload, null, 2) }}</pre>
          </details>
        </template>
        <template v-else-if="tab === '接收单据'">
          <div class="line">
            <b>{{ r.client }} · {{ labels[r.topic] }} · {{ r.reference }}</b
            ><strong class="badge">MES {{ key(r) }}</strong>
          </div>
          <small>{{ date(r.created) }} · 操作号 {{ r.operation }}</small>
        </template>
        <template v-else>
          <div class="line">
            <b
              >{{ r.client }} · {{ labels[r.action] || r.action }} ·
              {{ r.actor }}</b
            ><strong
              class="badge"
              :class="{ warn: r.result === '拒绝' || r.action === 'exception' }"
              >{{ r.result }}</strong
            >
          </div>
          <p>{{ r.detail }}</p>
          <small>{{ date(r.created) }} · {{ r.reference || '系统配置' }}</small>
        </template>
      </article>
      <div
        v-if="page || (tab === '回传对账' ? model.more : listing.length > 30)"
        class="line"
      >
        <button
          class="btn"
          :disabled="page === 0 || loading"
          @click="
            page--;
            read();
          "
        >
          上一页</button
        >第 {{ page + 1 }} 页<button
          class="btn"
          :disabled="
            loading || (tab === '回传对账' ? !model.more : listing.length <= 30)
          "
          @click="
            page++;
            read();
          "
        >
          下一页
        </button>
      </div>
    </template>
    <dialog
      ref="dialog"
      @cancel="busy && $event.preventDefault()"
      @close="secret = ''"
    >
      <div class="line">
        <h3>
          {{ labels[form.action] }} · {{ form.code || session.factoryCode }}
        </h3>
        <button
          class="plain"
          :disabled="busy"
          @click="dialog?.close()"
          aria-label="关闭"
        >
          <X :size="20" />
        </button>
      </div>
      <template v-if="secret"
        ><p>密钥只显示一次，请直接存入对端密钥库。关闭后无法再次读取。</p>
        <output>{{ secret }}</output
        ><button class="primary" @click="dialog?.close()">
          已安全保存
        </button></template
      >
      <form v-else @submit.prevent="save">
        <template v-if="form.action === 'create'">
          <div class="fields">
            <label
              >系统编码<input
                required
                maxlength="24"
                v-model.trim="form.code"
                placeholder="如 ERP-01"
            /></label>
            <label
              >系统名称<input
                required
                maxlength="60"
                v-model.trim="form.name"
                placeholder="如 总部采购"
            /></label>
            <label
              >接口适配器<select v-model="form.adapter">
                <option>标准 JSON</option>
                <option>金蝶网关</option>
                <option>用友网关</option>
              </select></label
            >
            <label
              >回传方式<select v-model="form.push">
                <option :value="false">对端拉取</option>
                <option :value="true">Worker 推送</option>
              </select></label
            >
          </div>
          <p v-if="form.push">
            需在本厂 Worker 配置 MES_ERP_TARGETS。仅向运维指定的 HTTPS
            网关发送。
          </p>
          <fieldset v-for="(group, i) in [incoming, outgoing]">
            <legend>{{ i === 0 ? 'ERP 下发到 MES' : 'MES 回传给 ERP' }}</legend>
            <label v-for="(name, k) in group"
              ><input type="checkbox" :value="k" v-model="form.scopes" />{{
                name
              }}</label
            >
          </fieldset>
          <small
            >每项授权覆盖本厂对应业务。网关字段请按接入手册配置，范围和回传方式创建后固定。</small
          >
        </template>
        <p v-if="form.action === 'retry'">
          请核实 ERP 是否已入账。重发使用相同消息编号，接收端必须去重。<br />{{
            form.id
          }}
        </p>
        <p v-if="form.action === 'rotate'">
          提交后旧密钥立即失效，须同步更新对端配置。
        </p>
        <p v-if="form.action === 'disable'">
          停用后不再接受新请求或派发新任务，保留未结任务和后续业务消息。已发出的请求仍可能完成。
        </p>
        <label
          >操作原因<input
            required
            minlength="2"
            maxlength="160"
            v-model.trim="form.note"
        /></label>
        <p role="alert" v-if="failure" class="warning">{{ failure }}</p>
        <div class="ops">
          <button
            type="button"
            class="btn"
            :disabled="busy"
            @click="dialog?.close()"
          >
            取消</button
          ><button
            class="primary"
            :disabled="
              busy ||
              offline ||
              (form.action === 'create' && !form.scopes.length)
            "
          >
            确认{{ labels[form.action] }}
          </button>
        </div>
      </form>
    </dialog>
  </section>
</template>
<style scoped>
.erpDesk {
  display: grid;
  gap: 16px;
  min-width: 0;
}
.line,
.filters,
.ops,
.tabs,
.summary,
.scopes {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}
.line {
  justify-content: space-between;
}
.erpDesk h2,
.erpDesk p,
.erpDesk h3 {
  margin: 0;
}
.erpDesk small,
.erpDesk p {
  color: #597088;
  line-height: 1.65;
}
.metrics,
.fields {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 12px;
}
.metrics div {
  display: grid;
  grid-template-columns: 24px 1fr;
  background: white;
  border: 1px solid #dce6ed;
  border-radius: 14px;
  padding: 18px;
  align-items: center;
  gap: 8px;
  color: #486887;
}
.metrics strong {
  grid-column: 1/-1;
  font-size: 28px;
  color: #15324e;
}
.metrics .matched svg,
.badge {
  color: #067764;
}
.metrics .exceptions svg,
.reason,
.warn {
  color: #b65210 !important;
}
.tabs {
  border-bottom: 1px solid #dbe6ee;
  gap: 20px;
}
.tabs button {
  color: #577088;
  padding: 9px 1px;
  border: 0;
  border-bottom: 3px solid transparent;
  background: none;
  font-weight: 600;
}
.tabs button.chosen {
  color: #008470;
  border-color: #008470;
}
.erpDesk input:not([type='checkbox']),
.erpDesk select {
  border: 1px solid #d6e1ea;
  padding: 10px;
  border-radius: 9px;
  min-height: 42px;
  min-width: 0;
  max-width: 100%;
  background: white;
  color: #183750;
}
.filters input {
  flex: 1 1 170px;
}
article,
.empty {
  background: white;
  border: 1px solid #dce6ed;
  padding: 18px;
  border-radius: 14px;
  display: grid;
  gap: 10px;
  overflow-wrap: anywhere;
  min-width: 0;
}
.empty {
  justify-items: center;
  padding: 44px 20px;
  text-align: center;
  color: #407970;
}
.summary,
.scopes span,
.badge,
pre {
  background: #eff6f9;
  padding: 9px 12px;
  border-radius: 9px;
}
.badge {
  background: #e0f6ef;
}
.badge.warn {
  background: #fff3df;
}
.summary {
  gap: 12px 26px;
}
.scopes span,
.badge {
  font-size: 13px;
  padding: 5px 9px;
}
summary {
  cursor: pointer;
  color: #496883;
  font-size: 13px;
}
pre,
output {
  white-space: pre-wrap;
  overflow-wrap: anywhere;
}
dialog {
  color: inherit;
  border: 0;
  border-radius: 18px;
  width: min(93vw, 580px);
  padding: 22px;
}
dialog::backdrop {
  background: #12243988;
}
dialog form,
dialog label {
  display: grid;
  gap: 9px;
  margin-top: 12px;
}
dialog .fields,
fieldset {
  grid-template-columns: repeat(2, minmax(0, 1fr));
}
fieldset {
  display: grid;
  border: 1px solid #dce5ec;
  border-radius: 10px;
  padding: 8px 14px 14px;
}
fieldset label {
  display: flex;
  align-items: center;
}
fieldset input {
  width: 18px;
  height: 18px;
  accent-color: #087969;
}
output {
  display: block;
  margin: 16px 0;
  padding: 14px;
  background: #edf8f5;
  font-family: monospace;
  user-select: all;
}
@media (max-width: 620px) {
  .metrics {
    grid-template-columns: 1fr 1fr;
    gap: 8px;
  }
  .metrics div {
    padding: 12px;
    gap: 6px;
  }
  .tabs {
    gap: 10px;
  }
  .tabs button {
    font-size: 14px;
  }
  .filters select {
    flex: 1;
  }
  .erpDesk {
    gap: 11px;
  }
  .erpDesk article {
    padding: 13px;
  }
  dialog .fields {
    grid-template-columns: 1fr;
  }
}
</style>
