<script setup lang="ts">
import { computed, ref, watch, onBeforeUnmount } from 'vue';
import {
  ScanLine,
  PackageCheck,
  ClipboardCheck,
  Truck,
  Boxes,
  ArrowRightLeft,
  Printer,
  Smartphone,
  ChevronRight,
  RefreshCw,
  ClipboardList,
  ShieldCheck,
  X,
} from 'lucide-vue-next';
import { request, type Row, date } from './api';
import CameraScan from './CameraScan.vue';

const p = defineProps<{
  session: Row;
  offline: boolean;
  onsite: boolean;
  paired?: Row;
  device: string;
  pending: number;
  inbox: Row;
  menus: string[];
}>();
const emit = defineEmits(['go', 'reload', 'toast']);
const admin = computed(() => p.session.roleKey === 'admin');
const scan = ref(''),
  pair = ref(''),
  error = ref(''),
  fleet = ref<Row>({}),
  site = ref(p.session.factoryCode),
  q = ref(''),
  page = ref(0),
  loading = ref(false);
const view = ref('work'),
  modal = ref<HTMLDialogElement>(),
  change = ref<Row>({}),
  activation = ref(''),
  busy = ref(false),
  failure = ref('');
const tasks = computed(() =>
  [
    {
      title: '扫码投料',
      icon: ScanLine,
      k: 'feed',
      local: true,
      roles: ['worker', 'operator', 'leader', 'admin'],
    },
    {
      title: '采购收货',
      icon: PackageCheck,
      k: 'purchase',
      tab: '待收货',
      roles: ['warehouse', 'admin'],
    },
    {
      title: '扫码上架',
      icon: Boxes,
      k: 'wms',
      tab: 'staging',
      roles: ['warehouse', 'admin'],
    },
    {
      title: '拣货下架',
      icon: Truck,
      k: 'wms',
      tab: 'pallets',
      roles: ['warehouse', 'admin'],
    },
    {
      title: '循环盘点',
      icon: ClipboardList,
      k: 'wms',
      tab: 'cycle',
      roles: ['warehouse', 'admin'],
    },
    {
      title: '移库调拨',
      icon: ArrowRightLeft,
      k: 'wms',
      tab: 'pallets',
      roles: ['warehouse', 'admin'],
    },
    {
      title: '跨厂调拨',
      icon: ArrowRightLeft,
      k: 'group',
      tab: 'route',
      roles: ['warehouse', 'admin', 'leader'],
    },
    {
      title: '质检拍照',
      icon: ShieldCheck,
      k: 'qc',
      roles: ['qc', 'admin', 'leader'],
    },
    {
      title: '标签打印',
      icon: Printer,
      k: 'print',
      roles: ['warehouse', 'admin', 'leader', 'operator', 'worker'],
    },
    {
      title: '采购审批',
      icon: ClipboardCheck,
      k: 'purchase',
      tab: '待审批',
      remote: true,
      roles: ['admin', 'leader'],
    },
  ].filter(
    (t) =>
      p.menus.includes(t.k) &&
      (p.onsite || t.remote) &&
      (p.session.can
        ? t.k !== 'purchase' ||
          p.session.can(t.remote ? 'poApprove' : 'poReceive')
        : t.roles.includes(p.session.roleKey)),
  ),
);
const labels: Row = {
  issue: '登记终端',
  minimum: '设置最低版本',
  renew: '重发激活码',
  disable: '停用终端',
  activate: '激活终端',
};
function jump(t: Row) {
  emit('go', t.k, { tab: t.tab, scan: scan.value.trim() });
}
let token = 0;
async function read(reset = false) {
  if (!admin.value || p.offline) return;
  if (reset) page.value = 0;
  const n = ++token;
  loading.value = true;
  error.value = '';
  fleet.value = { sites: fleet.value.sites };
  try {
    const data = await request(
      'pda/fleet?' +
        new URLSearchParams({
          factory: site.value,
          q: q.value,
          page: String(page.value),
        }),
    );
    if (n === token) fleet.value = data;
  } catch (e: any) {
    if (n === token) error.value = e.message;
  } finally {
    if (n === token) loading.value = false;
  }
}
watch([view, () => p.offline], () => {
  if (view.value === 'fleet') read();
});
onBeforeUnmount(() => {
  token++;
});
function open(action: string, r?: Row) {
  failure.value = '';
  activation.value = '';
  change.value = {
    action,
    code: r?.code || '',
    name: r?.name || '',
    site: site.value,
    minimum: r?.minimum || 30600,
    revision: r?.revision || 0,
    reason: '',
  };
  modal.value?.showModal();
}
async function save() {
  if (busy.value || p.offline) return;
  busy.value = true;
  failure.value = '';
  try {
    const d = await request('pda/manage', change.value);
    activation.value = d.activation || '';
    if (!activation.value) {
      modal.value?.close();
      emit('toast', '终端策略已更新');
    }
    await read();
  } catch (e: any) {
    failure.value = e.message;
  } finally {
    busy.value = false;
  }
}
async function bind() {
  if (busy.value || p.offline) return;
  busy.value = true;
  error.value = '';
  try {
    const d = await request('terminal', { mode: 'activate', code: pair.value });
    emit('toast', '绑定成功 · ' + d.line + ' 号线 ' + d.device);
    pair.value = '';
    emit('reload');
  } catch (e: any) {
    error.value = e.message;
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <section class="pdaDesk">
    <div class="line">
      <div>
        <h2>移动工作台</h2>
        <small
          >{{ session.factoryName }} · {{ session.user }} ·
          {{ session.handheld || '浏览器' }}</small
        >
      </div>
      <button
        v-if="admin"
        :disabled="offline && view === 'work'"
        class="btn"
        @click="view = view === 'work' ? 'fleet' : 'work'"
      >
        <Smartphone :size="16" />{{ view === 'work' ? '终端管理' : '返回作业' }}
      </button>
    </div>
    <p v-if="error" class="warning" role="alert">{{ error }}</p>

    <template v-if="view === 'work'">
      <div class="status">
        <div>
          <small>当前工位</small
          ><strong>{{
            paired ? paired.line + ' 号线 · ' + paired.device : '未绑定产线'
          }}</strong>
        </div>
        <div>
          <small>待补传</small><strong>{{ pending }} 笔</strong>
        </div>
        <div>
          <small>连接</small
          ><strong>{{ offline ? '离线' : onsite ? '厂内' : '远程' }}</strong>
        </div>
      </div>
      <small v-if="!offline && inbox.unavailable"
        >待办暂时无法读取，请刷新重试。</small
      >
      <div
        class="messages"
        v-if="!offline && (inbox.workflows || inbox.pending || (onsite && inbox.arriving))"
      >
        <button v-if="inbox.workflows && menus.includes('workflow')" @click="emit('go','workflow')">
          流程待审 {{inbox.workflows}} 笔 · 超时 {{inbox.overdue}} 笔 <ChevronRight :size="16" />
        </button>
        <button
          v-if="inbox.pending"
          @click="emit('go', 'purchase', { tab: '待审批' })"
        >
          采购待审批 {{ inbox.pending }} 笔 <ChevronRight :size="16" />
        </button>
        <button
          v-if="inbox.arriving && onsite"
          @click="emit('go', 'purchase', { tab: '待收货' })"
        >
          待收货 {{ inbox.arriving }} 笔 <ChevronRight :size="16" />
        </button>
      </div>
      <div v-if="onsite" class="scanBox">
        <ScanLine :size="22" /><input
          v-model.trim="scan"
          aria-label="扫描单号或批号"
          placeholder="扫描单号或批号"
          maxlength="80"
          @keydown.enter.prevent
        />
        <button
          class="plain"
          aria-label="清空扫码"
          v-if="scan"
          @click="scan = ''"
        >
          <X :size="16" />
        </button>
        <CameraScan :disabled="false" lookup @read="(v) => (scan = v)" />
      </div>
      <small v-if="onsite"
        >先扫条码，再选作业。扫码结果用于检索，投料需在产线页面确认。</small
      >
      <div class="tasks">
        <button
          v-for="t in tasks"
          :key="t.title"
          :disabled="offline && !t.local"
          @click="jump(t)"
        >
          <component :is="t.icon" :size="23" /><b>{{ t.title }}</b
          ><ChevronRight :size="14" />
        </button>
      </div>
      <p v-if="!tasks.length">请从菜单进入已授权的业务页面。</p>
      <details v-if="onsite && !paired && session.roleKey !== 'custom'">
        <summary>产线工位配对</summary>
        <form class="line" @submit.prevent="bind">
          <input
            required
            v-model.trim="pair"
            aria-label="工位配对码"
            maxlength="16"
            placeholder="输入 16 位工位配对码"
          /><button class="btn" :disabled="busy || offline">绑定工位</button>
        </form>
        <small>管理员在产线设备管理中生成。整机激活和工位配对分别授权。</small>
      </details>
    </template>
    <template v-else>
      <form class="line filters" @submit.prevent="read(true)">
        <select aria-label="所属工厂" v-model="site" @change="read(true)">
          <option v-for="s in fleet.sites" :value="s.code">
            {{ s.name }} · {{ s.code }}
          </option>
        </select>
        <input
          v-model.trim="q"
          maxlength="80"
          placeholder="设备、型号或账号"
        /><button class="btn" :disabled="loading || offline">
          <RefreshCw :size="15" />查询
        </button>
        <button
          type="button"
          class="primary"
          :disabled="loading || offline"
          @click="open('issue')"
        >
          登记终端
        </button>
      </form>
      <small
        >90 秒内有请求视为在线。终端应用版本 3.6.0 对应
        30600。停用会阻断联网操作，离线设备须现场隔离。</small
      >
      <p v-if="loading">正在读取终端…</p>
      <p v-else-if="!fleet.devices?.length">当前工厂没有匹配的终端。</p>
      <article v-for="r in fleet.devices" :key="site + r.code">
        <div class="line">
          <b>{{ r.name }} · {{ r.code }}</b
          ><strong>{{ r.status }}</strong>
        </div>
        <p>
          {{ r.model || '尚未激活' }} · 版本 {{ r.version || '—' }} / 最低
          {{ r.minimum }} ·
          {{ r.line ? r.line + ' 号线 ' + r.device : '无工位' }} · 离线预留
          {{ r.grants }} 笔
        </p>
        <div class="line">
          <small
            >{{ r.last_login || '无登录记录' }} · {{ date(r.last_seen) }}</small
          >
          <div class="ops">
            <button
              v-if="['待激活', '已过期', '已停用'].includes(r.status)"
              class="btn"
              :disabled="offline"
              @click="open('renew', r)"
            >
              重发激活码
            </button>
            <button class="btn" :disabled="offline" @click="open('minimum', r)">
              最低版本
            </button>
            <button
              class="btn"
              v-if="r.status !== '已停用'"
              :disabled="offline"
              @click="open('disable', r)"
            >
              停用终端
            </button>
          </div>
        </div>
        <details>
          <summary>登记历史 · 最近十次</summary>
          <p v-for="h in r.history">
            {{ date(h.at) }} · {{ h.home }} / {{ h.actor }} ·
            {{ labels[h.action] }} · {{ h.reason }} · 最低 {{ h.minimum }}
          </p>
        </details>
      </article>
      <div class="line" v-if="page || fleet.more">
        <button
          class="btn"
          :disabled="!page || loading"
          @click="
            page--;
            read();
          "
        >
          上一页</button
        >第 {{ page + 1 }} 页<button
          class="btn"
          :disabled="!fleet.more || loading"
          @click="
            page++;
            read();
          "
        >
          下一页
        </button>
      </div>
      <dialog
        ref="modal"
        @cancel="busy && $event.preventDefault()"
        @close="activation = ''"
      >
        <h3>{{ labels[change.action] }} · {{ change.site }}</h3>
        <template v-if="activation"
          ><p>请在对应工厂的 PDA 输入以下激活码，10 分钟内仅可用一次。</p>
          <output>{{ activation }}</output
          ><button class="primary" @click="modal?.close()">
            已保存激活码
          </button></template
        >
        <form v-else @submit.prevent="save">
          <label
            >设备编号<input
              required
              v-model.trim="change.code"
              :disabled="change.action !== 'issue'"
              placeholder="如 PDA-01"
              maxlength="24"
          /></label>
          <label v-if="change.action === 'issue'"
            >设备名称<input required v-model.trim="change.name" maxlength="50"
          /></label>
          <label v-if="['issue', 'minimum'].includes(change.action)"
            >最低版本号<input
              type="number"
              required
              min="1"
              max="99999999"
              v-model.number="change.minimum"
          /></label>
          <p v-if="change.action === 'disable'" class="warning">
            停用将解除工位绑定并阻断离线额度。请先核对设备和未补传记录。
          </p>
          <label
            >操作原因<input
              required
              minlength="2"
              maxlength="160"
              v-model.trim="change.reason"
          /></label>
          <p role="alert" v-if="failure" class="warning">{{ failure }}</p>
          <div class="line">
            <button
              type="button"
              class="btn"
              :disabled="busy"
              @click="modal?.close()"
            >
              取消</button
            ><button class="primary" :disabled="busy || offline">
              确认{{ labels[change.action] }}
            </button>
          </div>
        </form>
      </dialog>
    </template>
  </section>
</template>
<style scoped>
.pdaDesk {
  max-width: 1050px;
  margin: 0 auto;
  display: grid;
  gap: 16px;
  min-width: 0;
}
.pdaDesk h2,
.pdaDesk h3,
.pdaDesk p {
  margin: 0;
}
.pdaDesk small,
.pdaDesk p {
  color: #5b7185;
  line-height: 1.65;
}
.pdaDesk button {
  min-height: 42px;
}
.pdaDesk input,
.pdaDesk select {
  max-width: 100%;
  min-width: 0;
  min-height: 44px;
  border: 1px solid #dae3eb;
  border-radius: 9px;
  padding: 8px;
  background: white;
}
.line,
.ops,
.scanBox,
.messages,
.messages button {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 9px;
  flex-wrap: wrap;
}
.line input,
.filters select {
  flex: 1 1 145px;
}
.status {
  background: linear-gradient(120deg, #075b59, #067f76);
  display: flex;
  justify-content: space-between;
  padding: 20px;
  border-radius: 16px;
  color: white;
}
.status strong {
  display: block;
  font-size: 18px;
  margin-top: 5px;
}
.status small {
  color: #c7efea;
}
.tasks {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(195px, 100%), 1fr));
  gap: 12px;
}
.tasks button,
article,
.scanBox,
.messages button,
details {
  background: white;
  border: 1px solid #dce5eb;
  border-radius: 13px;
  padding: 16px;
}
.tasks button {
  display: flex;
  align-items: center;
  gap: 10px;
  color: #193c54;
  min-height: 84px;
  font-size: 16px;
}
.tasks button:hover {
  border-color: #069383;
}
.tasks svg:first-child,
.scanBox > svg,
article strong {
  color: #008577;
}
.tasks svg:last-child {
  margin-left: auto;
  color: #8194a6;
}
.scanBox {
  padding: 8px 12px;
}
.scanBox input {
  border: 0;
  flex: 1 1 90px;
}
.messages button {
  color: #865607;
  background: #fff6df;
  border-color: #f6dfac;
  flex: 1 1 auto;
  padding: 8px 12px;
}
article {
  display: grid;
  gap: 10px;
  overflow-wrap: anywhere;
}
summary {
  cursor: pointer;
  font-weight: 600;
}
details form,
details p {
  margin-top: 12px !important;
}
article details {
  padding: 10px;
}
dialog {
  border: 0;
  border-radius: 18px;
  color: inherit;
  width: min(92vw, 420px);
  padding: 22px;
}
dialog::backdrop {
  background: #0a234477;
}
dialog form,
dialog label {
  display: grid;
  gap: 9px;
  margin-top: 12px;
}
output {
  display: block;
  background: #e1f7f0;
  padding: 13px;
  font: 600 17px monospace;
  margin: 15px 0;
  overflow-wrap: anywhere;
}
@media (max-width: 540px) {
  .tasks {
    grid-template-columns: 1fr 1fr;
    gap: 9px;
  }
  .tasks button {
    padding: 12px;
    gap: 6px;
    font-size: 15px;
    min-height: 72px;
  }
  .tasks svg:last-child {
    display: none;
  }
  .status {
    padding: 14px;
  }
  .status strong {
    font-size: 16px;
  }
  .pdaDesk {
    gap: 12px;
  }
}
</style>
