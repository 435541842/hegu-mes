<script setup lang="ts">
import { computed, ref, watch, onBeforeUnmount, nextTick } from 'vue';
import {
  RefreshCw,
  Plus,
  Search,
  X,
  ArrowRight,
  ClipboardCheck,
} from 'lucide-vue-next';
import { actions, date, fmt, request, terminal, type Row } from './api';
const p = defineProps<{
  incoming: boolean;
  session: Row;
  onsite: boolean;
  offline: boolean;
  device: string;
  clock?: string;
}>();
const emit = defineEmits(['toast', 'reload', 'purchase']);
const sections = p.incoming
  ? ['待检', '合格', '不合格', '全部'].map((t) => [t, t])
  : [
      ['vendors', '供应商档案'],
      ['inquiries', '询价比价'],
      ['prices', '采购价格历史'],
      ['performance', '供应商绩效'],
      ['bills', '采购对账'],
    ];
const section = ref(sections[0][0]),
  search = ref(''),
  page = ref(0),
  data = ref<Row>({}),
  error = ref(''),
  loading = ref(false);
const rows = computed<Row[]>(() => data.value.rows || []);
const hints: Record<string, string> = {
  vendors:
    '登记联系人和资质有效期。停用或过期的已建档供应商无法报价、新增采购、获批或按单收货。',
  inquiries:
    '同一物料、数量和仓区，按有效含税到仓单价从低到高排列。选用后提交采购审批。',
  prices:
    '展示已批准采购的约定单价。涨跌按同一供应商、同一物料的上次采购价计算。',
  performance:
    '累计统计。准时率按已收齐订单的最后到货日计算，合格率按已判定批次计算，含换货批次。',
  bills:
    '按订单核对。净认可量为合格及历史到货扣除退换出库，加上已通过检验的换入数量。金额按订单四舍五入到分。',
};
const modal = ref<HTMLDialogElement>(),
  command = ref(''),
  busy = ref(false),
  failure = ref(''),
  form = ref<Row>({}),
  target = ref<Row>({}),
  retry = ref<Row>();
const money = (n: number, digits = 2) =>
  n == null
    ? '未定价'
    : '¥' +
      n.toLocaleString('zh-CN', {
        minimumFractionDigits: digits,
        maximumFractionDigits: digits,
      });
const rate = (n: number, d: number) =>
  d ? ((100 * n) / d).toFixed(1) + '%' : '—';
function may(k: string) {
  if (p.session.can) return p.session.can(k);
  const role = p.session.roleKey;
  return k === 'incomingCheck'
    ? p.onsite && ['admin', 'qc'].includes(role)
    : ['admin', 'leader'].includes(role);
}
let ticket = 0,
  timer = 0;
async function read() {
  const id = ++ticket;
  clearTimeout(timer);
  if (p.offline) return;
  loading.value = true;
  try {
    const response = await request(
      (p.incoming ? 'incoming?' : 'sourcing?') +
        new URLSearchParams({
          section: section.value,
          q: search.value,
          page: String(page.value),
        }),
    );
    if (ticket === id) {
      data.value = response;
      error.value = '';
    }
  } catch (e: any) {
    if (ticket === id) {
      error.value = e.message;
      data.value = {};
    }
  } finally {
    if (ticket === id) loading.value = false;
  }
}
watch([search, section], () => {
  ticket++;
  page.value = 0;
  data.value = {};
  clearTimeout(timer);
  timer = window.setTimeout(read, 200);
});
watch(page, read);
watch(
  () => [p.offline, p.clock],
  () => {
    if (!command.value && !loading.value) read();
  },
  { immediate: true },
);
onBeforeUnmount(() => {
  ticket++;
  clearTimeout(timer);
});
const kind = computed(
  () =>
    data.value.materials?.find((m: Row) => m.code === form.value.material)
      ?.kind,
);
function open(k: string, r: Row = {}, o: Row = {}) {
  if (!may(k) || busy.value || p.offline) return;
  target.value = r;
  command.value = k;
  failure.value = '';
  retry.value = undefined;
  const defaults: Record<string, Row> = {
    vendorSave: {
      supplier: r.supplier || '',
      contact: r.contact,
      phone: r.phone,
      certificate: r.certificate,
      valid: r.valid,
      revision: r.revision || 0,
      enabled: r.enabled ?? true,
    },
    inquire: { zone: '原料库', due: data.value.today, material: '' },
    quote: {
      inquiry: r.code,
      delivery: r.due,
      valid: data.value.today,
      supplier: '',
    },
    poCreate: {
      material: r.material,
      offer: o.code,
      supplier: o.supplier,
      qty: r.qty,
      price: o.price,
      zone: r.zone,
      due: o.delivery,
      note: '询价选用 ' + r.code,
    },
    incomingCheck: { lot: r.lot, verdict: '' },
    matchBill: { po: r.code, previous: r.previous, snapshot: r.snapshot },
  };
  form.value = {
    id: crypto.randomUUID(),
    terminal,
    device: p.device,
    note: '',
    ...defaults[k],
  };
  nextTick(() => modal.value?.showModal());
}
function close() {
  if (!busy.value) {
    modal.value?.close();
    command.value = '';
    retry.value = undefined;
  }
}
async function save() {
  const k = command.value;
  if (!may(k) || busy.value || p.offline) return;
  const body = retry.value || { ...form.value };
  busy.value = true;
  failure.value = '';
  try {
    const result = await request('actions/' + k, body);
    if (!result.ok || result.id !== body.id) throw Error('请核对操作回执');
    emit(
      'toast',
      actions[k] +
        '成功 ' +
        (result.po || result.inquiry || result.verdict || result.status || ''),
    );
    busy.value = false;
    close();
    await read();
    emit('reload');
  } catch (e: any) {
    if (!e.status || e.status >= 500) {
      retry.value = body;
      failure.value = '回执未确认，请使用原操作号重试。';
    } else {
      failure.value = e.message;
      retry.value = undefined;
    }
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <section class="supply">
    <div class="supply-row">
      <div>
        <h1>{{ incoming ? '来料检验' : '供应商协同' }}</h1>
        <p>
          {{
            incoming
              ? '按单收货及关联换货先冻结。合格后解冻，不合格品保留隔离并交仓库退换。'
              : '供应商准入、询价、履约跟踪与采购对账'
          }}
        </p>
      </div>
      <div class="supply-row">
        <button class="btn" @click="read" :disabled="offline || loading">
          <RefreshCw :size="15" />刷新
        </button>
        <button
          v-if="!incoming && (session.menu?.('purchase') ?? true)"
          class="btn"
          @click="emit('purchase')"
        >
          采购管理<ArrowRight :size="15" />
        </button>
      </div>
    </div>
    <div class="tabs">
      <button
        v-for="[key, title] in sections"
        :key="key"
        :class="{ active: section === key }"
        @click="section = key"
      >
        {{ title }}
      </button>
    </div>
    <div class="supply-row filters">
      <label
        ><Search :size="16" /><input
          v-model="search"
          type="search"
          maxlength="100"
          :placeholder="
            incoming
              ? '批号、采购单、供应商、物料'
              : section === 'vendors'
                ? '供应商、联系人、电话、证号'
                : section === 'performance'
                  ? '供应商名称'
                  : '供应商、物料或编码'
          "
      /></label>
      <button
        class="primary"
        v-if="section === 'vendors' && may('vendorSave')"
        :disabled="offline"
        @click="open('vendorSave')"
      >
        <Plus :size="15" />新增供应商
      </button>
      <button
        class="primary"
        v-if="section === 'inquiries' && may('inquire')"
        :disabled="offline"
        @click="open('inquire')"
      >
        <Plus :size="15" />发起询价
      </button>
    </div>
    <p v-if="!incoming">{{ hints[section] }}</p>
    <p v-if="offline || error" class="warning">
      {{ offline ? '网络已断开，恢复连接后再操作。' : error }}
    </p>
    <article v-for="r in rows" :key="r.lot || r.code || r.supplier">
      <template v-if="incoming">
        <div class="supply-row">
          <b>{{ r.name }} · {{ r.lot }}</b
          ><strong :class="{ bad: r.verdict === '不合格' }"
            >{{ r.replacement ? '换货 · ' : '' }}{{ r.verdict }}</strong
          >
        </div>
        <p>
          {{ r.po }} · {{ r.supplier }} · {{ r.zone }} · 到货
          {{ fmt(r.received) }} {{ r.unit }}
        </p>
        <div class="supply-row">
          <span>生产 {{ r.made }}　到期 {{ r.expires }}</span>
          <button
            v-if="may('incomingCheck') && r.verdict === '待检'"
            class="primary"
            :disabled="offline"
            @click="open('incomingCheck', r)"
          >
            <ClipboardCheck :size="16" />检验判定
          </button>
        </div>
        <p v-if="r.inspector">
          {{ r.report }} · {{ r.inspector }} · {{ date(r.inspected) }} ·
          {{ r.note }}
        </p>
      </template>
      <template v-else-if="section === 'vendors'">
        <div class="supply-row">
          <b>{{ r.supplier }}</b
          ><strong :class="{ bad: !r.active }">{{
            !r.enabled ? '已停用' : r.active ? '已启用' : '资质过期'
          }}</strong>
        </div>
        <div class="supply-row">
          <span>{{ r.contact }}　{{ r.phone }}</span
          ><span>{{ r.certificate }}　有效至 {{ r.valid }}</span>
          <button
            v-if="may('vendorSave')"
            class="btn"
            :disabled="offline"
            @click="open('vendorSave', r)"
          >
            编辑档案
          </button>
        </div>
        <p>{{ r.note }} · {{ r.editor }} · {{ date(r.updated) }}</p>
      </template>
      <template v-else-if="section === 'inquiries'">
        <div class="supply-row">
          <b>{{ r.name }} · {{ fmt(r.qty) }} {{ r.unit }}</b
          ><strong>{{ r.po || '询价中' }}</strong>
          <button
            class="btn"
            v-if="!r.po && may('quote')"
            :disabled="offline"
            @click="open('quote', r)"
          >
            登记报价
          </button>
        </div>
        <p>
          {{ r.code }} · {{ r.zone }} · 期望 {{ r.due }} 到货 · {{ r.note }}
        </p>
        <div v-for="o in r.offers" :key="o.code" class="offer">
          <div class="supply-row">
            <b>{{ o.supplier }}</b
            ><span
              >{{ money(o.price, 4) }} / {{ r.unit }}　合计
              {{ money(o.total) }}</span
            >
            <strong v-if="o.code === r.offer">已选用</strong
            ><span v-else-if="!o.active">已失效</span>
            <button
              class="primary"
              v-else-if="!r.po && may('poCreate')"
              :disabled="offline"
              @click="open('poCreate', r, o)"
            >
              选用并提单
            </button>
          </div>
          <p>
            {{ o.delivery }} 到货 <em v-if="o.delivery > r.due">晚于期望</em> ·
            有效至 {{ o.valid }} · {{ o.note }} · {{ o.actor }}
          </p>
        </div>
      </template>
      <template v-else-if="section === 'prices'">
        <div class="supply-row">
          <b>{{ r.name }} · {{ r.supplier }}</b
          ><strong>{{ money(r.price, 4) }} / {{ r.unit }}</strong>
          <span>{{
            r.previous == null
              ? '首次采购'
              : '较上次 ' + (r.price - r.previous).toFixed(4) + ' 元'
          }}</span>
        </div>
        <p>
          {{ r.code }} · {{ r.material }} · {{ fmt(r.qty) }} {{ r.unit }} ·
          {{ r.status }} · {{ date(r.created) }}
        </p>
      </template>
      <template v-else-if="section === 'performance'">
        <div class="supply-row">
          <b>{{ r.supplier }}</b
          ><span
            >{{ r.orders }} 单 · 逾期未结 {{ r.overdue }} 单 · 发生退换
            {{ r.returns }} 单</span
          >
        </div>
        <div class="supply-row">
          <span
            >准时交齐 <strong>{{ rate(r.timely, r.complete) }}</strong
            >　{{ r.timely }} / {{ r.complete }} 单</span
          >
          <span
            >来料合格 <strong>{{ rate(r.passed, r.passed + r.failed) }}</strong
            >　{{ r.passed }} / {{ r.passed + r.failed }} 批</span
          >
        </div>
      </template>
      <template v-else>
        <div class="supply-row">
          <b>{{ r.supplier }} · {{ r.code }}</b
          ><strong :class="{ bad: ['有差异', '需重核'].includes(r.result) }">{{
            r.result
          }}</strong>
        </div>
        <p>
          {{ r.name }} · 原收 {{ fmt(r.received) }} · 退换出库
          {{ fmt(r.returned) }} · 换入 {{ fmt(r.replaced) }} · 净认可
          {{ fmt(r.accepted) }} {{ r.unit }}
        </p>
        <div class="supply-row">
          <span
            >单价 {{ money(r.price, 4) }}　应核
            <b>{{ money(r.payable) }}</b></span
          >
          <span v-if="r.previous"
            >上报 {{ money(r.claimed) }}　差额
            {{ money(r.claimed - r.payable) }}</span
          >
          <button
            v-if="r.ready && may('matchBill')"
            class="btn"
            :disabled="offline"
            @click="open('matchBill', r)"
          >
            登记对账
          </button>
        </div>
        <p v-if="!r.ready">
          {{ r.status }} · {{ r.price == null ? '缺少单价 · ' : '' }}待检
          {{ r.waiting }} 批 · 不合格待退 {{ r.rejected }} · 待换入
          {{ r.outstanding }}
        </p>
        <details v-if="r.history">
          <summary>对账历史</summary>
          <p v-for="h in r.history" :key="h.id">
            {{ date(h.checked) }} · {{ h.actor }} · {{ h.reference }} · 应核
            {{ money(h.payable) }} · 上报 {{ money(h.claimed) }} · {{ h.note }}
          </p>
        </details>
      </template>
    </article>
    <div v-if="!rows.length && !error" class="empty">
      {{ loading ? '正在读取…' : '暂无匹配记录' }}
    </div>
    <footer class="supply-row">
      <button class="btn" :disabled="!page || loading" @click="page--">
        上一页</button
      >第 {{ page + 1 }} 页<button
        class="btn"
        :disabled="!data.more || loading"
        @click="page++"
      >
        下一页
      </button>
    </footer>
    <dialog ref="modal" @cancel.prevent="close">
      <form v-if="command" @submit.prevent="save">
        <div class="supply-row">
          <h2>{{ actions[command] }}</h2>
          <button
            class="btn"
            type="button"
            @click="close"
            :disabled="busy"
            aria-label="关闭"
          >
            <X :size="16" />
          </button>
        </div>
        <fieldset :disabled="busy || !!retry">
          <template v-if="command === 'vendorSave'">
            <label
              >供应商全称<input
                v-model.trim="form.supplier"
                :readonly="!!form.revision"
                maxlength="80"
                required
            /></label>
            <label
              >联系人<input v-model="form.contact" maxlength="80" required
            /></label>
            <label
              >联系电话<input v-model="form.phone" maxlength="40" required
            /></label>
            <label
              >资质证号<input
                v-model="form.certificate"
                maxlength="80"
                required
            /></label>
            <label
              >资质有效至<input type="date" v-model="form.valid" required
            /></label>
            <label
              >合作状态<select v-model="form.enabled">
                <option :value="true">启用</option>
                <option :value="false">停用</option>
              </select></label
            >
          </template>
          <template v-else-if="command === 'inquire'">
            <label
              >外购物料<select
                v-model="form.material"
                required
                @change="form.zone = kind === '包材' ? '包材库' : '原料库'"
              >
                <option value="">请选择</option>
                <option
                  v-for="m in data.materials"
                  :key="m.code"
                  :value="m.code"
                >
                  {{ m.code }} · {{ m.name }} / {{ m.unit }}
                </option>
              </select></label
            >
            <label
              >询价数量<input
                type="number"
                min="0.001"
                step="0.001"
                v-model="form.qty"
                required
            /></label>
            <label
              >仓区<select v-model="form.zone">
                <option v-if="kind === '包材'">包材库</option>
                <template v-else
                  ><option>原料库</option>
                  <option>冷库</option></template
                >
              </select></label
            >
            <label
              >期望到货日<input
                type="date"
                :min="data.today"
                v-model="form.due"
                required
            /></label>
          </template>
          <template v-else-if="command === 'quote'">
            <p>
              {{ target.name }} · {{ target.qty }} {{ target.unit }} ·
              {{ target.zone }}
            </p>
            <label
              >报价供应商<select v-model="form.supplier" required>
                <option value="">请选择已启用供应商</option>
                <option v-for="v in data.vendors" :key="v">{{ v }}</option>
              </select></label
            >
            <label
              >含税到仓单价（元）<input
                type="number"
                min="0.0001"
                step="0.0001"
                v-model="form.price"
                required
            /></label>
            <label
              >承诺到货日<input
                type="date"
                :min="data.today"
                v-model="form.delivery"
                required
            /></label>
            <label
              >报价有效至<input
                type="date"
                :min="data.today"
                v-model="form.valid"
                required
            /></label>
          </template>
          <template v-else-if="command === 'poCreate'"
            ><p>
              {{ form.supplier }} · {{ target.name }} · {{ form.qty }}
              {{ target.unit }} · 单价 {{ money(form.price, 4) }} ·
              {{ form.due }} 到货
            </p>
            <p>提交后由其他有权人员审批。</p></template
          >
          <template v-else-if="command === 'incomingCheck'">
            <p>{{ target.supplier }} · {{ target.name }} · {{ target.lot }}</p>
            <label
              >检验报告编号<input required v-model="form.report" maxlength="80"
            /></label>
            <label
              >整批判定<select required v-model="form.verdict">
                <option value="">请选择</option>
                <option>合格</option>
                <option>不合格</option>
              </select></label
            >
            <p>提交后不能直接改判。合格将解除待检冻结，不合格须隔离并退换。</p>
          </template>
          <template v-else
            ><p>{{ target.code }} · 应核 {{ money(target.payable) }}</p>
            <label
              >对账单号<input required v-model="form.reference" maxlength="80"
            /></label>
            <label
              >供应商对账金额（元）<input
                type="number"
                min="0"
                step="0.01"
                required
                v-model="form.claimed"
            /></label>
            <p v-if="form.claimed !== undefined">
              差额 {{ money(form.claimed - target.payable) }}
            </p></template
          >
          <label
            >操作说明<input required v-model.trim="form.note" maxlength="300"
          /></label>
        </fieldset>
        <p class="warning" v-if="failure">{{ failure }}</p>
        <button class="primary wide" :disabled="busy || offline">
          {{ retry ? '重试原操作' : actions[command] }}
        </button>
      </form>
    </dialog>
  </section>
</template>
<style scoped>
.supply {
  max-width: 1180px;
  color: #23384d;
  font-size: 14px;
  overflow-wrap: anywhere;
}
.supply-row,
.filters label,
.tabs {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}
.supply-row {
  justify-content: space-between;
}
h1,
h2,
p {
  margin: 0;
}
h1 {
  font-size: 22px;
}
h2 {
  font-size: 18px;
}
p {
  color: #65758a;
  font-size: 13px;
  line-height: 1.65;
  margin-top: 6px;
}
.tabs {
  margin: 20px 0 16px;
  border-bottom: 1px solid #dbe3ec;
  gap: 0 12px;
}
.tabs button {
  color: #526579;
  font-weight: 600;
  background: none;
  border: 0;
  border-bottom: 3px solid transparent;
  padding: 11px 6px;
}
.tabs .active {
  border-color: #078570;
  color: #067667;
}
.filters label {
  flex-wrap: nowrap;
  background: white;
  border: 1px solid #dce4ec;
  padding-left: 12px;
  border-radius: 8px;
  color: #647489;
}
.filters input {
  border: 0;
  width: 258px;
}
article,
dialog,
.empty {
  border: 1px solid #dfe6ee;
  border-radius: 12px;
  background: white;
  padding: 18px;
  color: inherit;
  margin: 12px 0;
}
article > .supply-row + .supply-row {
  margin-top: 12px;
}
strong {
  color: #007a69;
}
em,
.bad {
  color: #b55523;
  font-style: normal;
}
.offer,
details {
  padding: 12px 14px;
  margin-top: 12px;
  border-radius: 8px;
  background: #f3f7fa;
}
summary {
  cursor: pointer;
}
footer {
  padding: 14px 0;
}
dialog {
  margin: auto;
  width: min(460px, 94vw);
  max-height: 90dvh;
  overflow: auto;
  padding: 22px;
}
dialog::backdrop {
  background: #10203975;
}
fieldset {
  display: grid;
  gap: 13px;
  border: none;
  margin: 14px 0 0;
  padding: 0;
  min-width: 0;
}
fieldset label {
  display: grid;
  gap: 6px;
  font-size: 13px;
  min-width: 0;
}
@media (max-width: 600px) {
  article {
    padding: 14px;
  }
  .filters label {
    width: 100%;
  }
  .filters input {
    flex: 1;
  }
  .tabs {
    gap: 0 6px;
  }
  .tabs button {
    font-size: 13px;
    padding: 8px 4px;
  }
  .supply-row {
    gap: 9px;
  }
}
</style>
