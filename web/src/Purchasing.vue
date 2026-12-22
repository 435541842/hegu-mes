<script setup lang="ts">
import { computed, ref, watch, onBeforeUnmount, nextTick } from 'vue';
import {
  ShoppingCart,
  RefreshCw,
  Plus,
  Search,
  X,
  ClipboardList,
  Truck,
  Clock3,
  PackageCheck,
  ChevronDown,
  Printer,
} from 'lucide-vue-next';
import { actions, date, fmt, request, terminal, type Row } from './api';
const p = defineProps<{
  shortcut?: Row;
  workflows?:boolean;
  session: Row;
  offline: boolean;
  device: string;
  today?: string;
  clock?: string;
  proposal?: Row;
}>();
const emit = defineEmits(['reload', 'used', 'label', 'planning', 'toast', 'workflow']);
const data = ref<Row>({}),
  q = ref<string>(p.shortcut?.scan || ''),
  status = ref<string>(p.shortcut?.tab || ''),
  page = ref(0),
  error = ref(''),
  busy = ref(false),
  loading = ref(false);
const current = ref<Row>(),
  form = ref<Row>({}),
  modal = ref<HTMLDialogElement>(),
  command = ref(''),
  failure = ref(''),
  expanded = ref(''),
  retry = ref<Row>(),
  result = ref<Row>();
const filters = [
  '',
  '待审批',
  '待收货',
  '已逾期',
  '已批准',
  '部分到货',
  '已收齐',
  '已驳回',
  '已撤销',
  '已关闭',
];
const cards = [
  ['待审批', 'pending', ClipboardList],
  ['待收货', 'arriving', Truck],
  ['已逾期', 'late', Clock3],
  ['已收齐', 'complete', PackageCheck],
] as const;
const materials = computed<Row[]>(() => data.value.materials || []);
const orders = computed<Row[]>(() => data.value.orders || []);
const material = computed(() =>
  materials.value.find((m) => m.code === form.value.material),
);
const zones = computed<string[]>(() =>
  (data.value.zones || []).filter((zone: string) =>
    material.value?.kind === '包材' ? zone === '包材库' : zone !== '包材库',
  ),
);
const today = computed(() => data.value.today || p.today);
const may = (k: string) => {
  if (p.session.can) return p.session.can(k);
  const role = p.session.roleKey;
  if (k === 'poReceive')
    return p.session.onsite && ['admin', 'warehouse'].includes(role);
  return (
    ['admin', 'leader'].includes(role) ||
    (role === 'warehouse' && ['poCreate', 'poCancel'].includes(k))
  );
};
function options(r: Row) {
  const keys =
    r.status === '待审批'
      ? r.requester === p.session.user
        ? ['poCancel']
        : r.workflow ? [] : ['poApprove', 'poReject']
      : r.open
        ? ['poReceive', 'poClose']
        : [];
  return keys.filter(may);
}
function money(n: number) {
  return n.toLocaleString('zh-CN', { style: 'currency', currency: 'CNY' });
}
let ticket = 0,
  timer = 0;
async function read() {
  if (p.offline) return;
  const n = ++ticket;
  loading.value = true;
  try {
    const snapshot = await request(
      'purchases?' +
        new URLSearchParams({
          q: q.value,
          status: status.value,
          page: String(page.value),
        }),
    );
    if (n !== ticket) return;
    data.value = snapshot;
    error.value = '';
    if (p.proposal) {
      const r = p.proposal;
      emit('used');
      if (may('poCreate')) open('poCreate', undefined, r);
    }
  } catch (e: any) {
    if (n === ticket) error.value = e.message;
  } finally {
    if (n === ticket) loading.value = false;
  }
}
function refresh() {
  clearTimeout(timer);
  ticket++;
  timer = window.setTimeout(read, 220);
}
watch([q, status], () => {
  page.value = 0;
  refresh();
});
watch(page, refresh);
watch(
  () => [p.clock, p.offline],
  () => {
    if (!busy.value && !command.value) read();
  },
  { immediate: true },
);
onBeforeUnmount(() => {
  ticket++;
  clearTimeout(timer);
});
function open(k: string, r?: Row, plan?: Row) {
  if (p.offline || !may(k) || busy.value) return;
  current.value = r;
  command.value = k;
  failure.value = '';
  retry.value = undefined;
  form.value = {
    id: crypto.randomUUID(),
    terminal,
    device: p.device,
    note: '',
    ...(r ? { po: r.code, revision: r.revision } : {}),
  };
  if (k === 'poCreate') {
    Object.assign(form.value, {
      material: plan?.item.code || '',
      qty: plan?.purchase || '',
      supplier: '',
      due: plan && plan.day > today.value ? plan.day : today.value,
      ...(plan
        ? {
            needDay: plan.day,
            openQty: plan.onOrder,
            note: '物料需求 · ' + plan.day,
          }
        : {}),
    });
    form.value.zone = zones.value[0];
  } else if (k === 'poReceive')
    Object.assign(form.value, {
      qty: r!.remaining,
      made: today.value,
      lot: '',
    });
  nextTick(() => modal.value?.showModal());
}
function close() {
  if (busy.value) return;
  modal.value?.close();
  command.value = '';
  current.value = undefined;
  retry.value = undefined;
}
async function submit() {
  const k = command.value;
  if (busy.value || p.offline || !may(k)) return;
  const payload = retry.value || { ...form.value };
  if (payload.price === '') delete payload.price;
  busy.value = true;
  failure.value = '';
  try {
    const response = await request('actions/' + k, payload);
    if (!response.ok || response.id !== payload.id)
      throw Error('未收到完整回执');
    result.value = { ...response, name: current.value?.name };
    expanded.value = response.po;
    emit('toast', actions[k] + '成功 · ' + response.po);
    busy.value = false;
    close();
    q.value = '';
    status.value = '';
    page.value = 0;
    await read();
    emit('reload');
  } catch (e: any) {
    if (!e.status || e.status >= 500) {
      retry.value = payload;
      failure.value = '回执未确认。请用原操作号重试，或关闭后先核对采购历史。';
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
  <div class="purchases">
    <div class="spread heading">
      <div>
        <h1>采购管理</h1>
        <p>按单收货后冻结待检，来料检验合格后可发料</p>
      </div>
      <div class="tools">
        <button class="btn" @click="read" :disabled="offline || loading">
          <RefreshCw :size="15" />刷新
        </button>
        <button
          v-if="session.menu ? session.menu('planning') : true"
          class="btn"
          @click="emit('planning')"
        >
          物料需求
        </button>
        <button
          class="primary"
          v-if="may('poCreate')"
          :disabled="offline || !data.zones?.length"
          @click="open('poCreate')"
        >
          <Plus :size="16" />新建采购单
        </button>
      </div>
    </div>
    <div class="metrics">
      <button
        class="card"
        v-for="[title, k, icon] in cards"
        :key="k"
        :class="{ chosen: status === title, late: k === 'late' && data.late }"
        @click="status = status === title ? '' : title"
      >
        <component :is="icon" :size="21" /><span>{{ title }}</span
        ><strong>{{ data[k] ?? '—' }}</strong>
      </button>
    </div>
    <div class="warning" v-if="offline || error">
      {{ offline ? '采购申请、审批及收货都需要联网。' : error }}
    </div>
    <div class="card padded spread" v-if="result">
      <span
        >{{ result.po }} · {{ result.status }}
        {{ result.lot ? ' · 冻结待检 · 入库批号 ' + result.lot : '' }}</span
      >
      <button
        class="btn"
        v-if="result.lot && may('poReceive')"
        :disabled="offline"
        @click="emit('label', result.lot, result.name)"
      >
        <Printer :size="15" />打印物料标签</button
      ><button class="plain" aria-label="隐藏回执" @click="result = undefined">
        <X :size="16" />
      </button>
    </div>
    <section class="card">
      <div class="spread purchaseFilters">
        <div class="tools">
          <label class="searchBox"
            ><Search :size="16" /><input
              v-model.trim="q"
              type="search"
              placeholder="单号、供应商、物料或入库批号"
          /></label>
          <select aria-label="采购状态" v-model="status">
            <option v-for="s in filters" :key="s" :value="s">
              {{ s || '全部状态' }}
            </option>
          </select>
        </div>
        <small>每页 50 单 · 第 {{ page + 1 }} 页</small>
      </div>
      <div class="scroll">
        <table>
          <thead>
            <tr>
              <th>采购单 / 提单人</th>
              <th>供应商 / 物料</th>
              <th>交期 / 仓区</th>
              <th>已收 / 订购</th>
              <th>订单金额</th>
              <th>状态</th>
              <th>操作</th>
            </tr>
          </thead>
          <tbody>
            <template v-for="r in orders" :key="r.code">
              <tr>
                <td>
                  <button
                    class="link"
                    @click="expanded = expanded === r.code ? '' : r.code"
                  >
                    <ChevronDown :size="14" />{{ r.code }}</button
                  ><small>{{ r.requester }} · {{ date(r.created) }}</small>
                </td>
                <td>
                  <small v-if="r.inquiry">{{ r.inquiry }} · {{ r.offer }}</small
                  ><b>{{ r.supplier }}</b
                  ><small>{{ r.name }} · {{ r.material }}</small>
                </td>
                <td :class="{ late: r.open && r.due < today }">
                  {{ r.due
                  }}<small
                    >{{ r.zone }} {{ r.need_day ? '· 计划提单' : '' }}</small
                  >
                </td>
                <td>
                  {{ fmt(r.received) }} / {{ fmt(r.qty) }} {{ r.unit
                  }}<progress :max="r.qty" :value="r.received" />
                </td>
                <td>
                  {{ r.price == null ? '—' : money(r.price * r.qty)
                  }}<small v-if="r.price != null">单价 ¥{{ r.price }}</small>
                </td>
                <td>
                  <span
                    class="pill"
                    :class="{
                      warn: r.status === '待审批' || (r.open && r.due < today),
                    }"
                    >{{ r.status }}</span
                  ><small v-if="r.open"
                    >待收 {{ fmt(r.remaining) }} {{ r.unit }}</small
                  >
                </td>
                <td>
                  <div class="tools">
                    <button
                      class="link"
                      v-if="r.workflow && r.status==='待审批' && workflows && r.requester!==session.user && may('poApprove')"
                      @click="emit('workflow',r.code)">转到流程审批</button>
                    <button
                      class="link"
                      v-for="k in options(r)"
                      :key="k"
                      :disabled="offline"
                      @click="open(k, r)"
                    >
                      {{ actions[k] }}</button
                    ><button
                      v-if="!options(r).length"
                      class="link"
                      @click="expanded = expanded === r.code ? '' : r.code"
                    >
                      详情
                    </button>
                  </div>
                </td>
              </tr>
              <tr v-if="expanded === r.code">
                <td colspan="7" class="history">
                  <b>审批与到货记录</b> ·
                  {{ r.need_day ? '首次缺料 ' + r.need_day + ' · ' : '' }}第
                  {{ r.revision }} 版
                  {{ r.revision > 100 ? '（最近 100 条）' : '' }}
                  <div
                    class="tracerow spread"
                    v-for="h in r.history"
                    :key="h.revision"
                  >
                    <span
                      >{{ date(h.at) }} · {{ h.actor }} ·
                      {{ actions[h.action] }}
                      {{
                        h.lot
                          ? fmt(h.qty) +
                            r.unit +
                            ' · ' +
                            h.lot +
                            ' · ' +
                            (h.verdict || '')
                          : ''
                      }}</span
                    ><span>{{ h.note }}</span>
                    <button
                      v-if="h.lot && may('poReceive')"
                      :disabled="offline"
                      class="link"
                      @click="emit('label', h.lot, r.name)"
                    >
                      打印标签
                    </button>
                  </div>
                </td>
              </tr>
            </template>
          </tbody>
        </table>
      </div>
      <div class="empty" v-if="!orders.length">
        {{
          loading
            ? '正在读取采购单…'
            : q || status
              ? '没有符合条件的采购单'
              : '暂无采购单，可从物料需求转入或手工提单。'
        }}
      </div>
      <div class="tools purchaseFilters" v-if="page || data.more">
        <button class="btn" :disabled="!page || loading" @click="page--">
          上一页</button
        ><button class="btn" :disabled="!data.more || loading" @click="page++">
          下一页
        </button>
      </div>
    </section>
    <dialog ref="modal" @cancel.prevent="close">
      <form @submit.prevent="submit" v-if="command">
        <div class="spread">
          <h2><ShoppingCart :size="19" /> {{ actions[command] }}</h2>
          <button type="button" aria-label="关闭" class="plain" @click="close">
            <X :size="18" />
          </button>
        </div>
        <fieldset :disabled="busy || !!retry">
          <template v-if="command === 'poCreate'">
            <p class="hint" v-if="form.needDay">
              首次缺料日 {{ form.needDay }}，未收在途 {{ fmt(form.openQty) }}
              {{ material?.unit }}。请核对包装规格、交期及起订量。
            </p>
            <label
              >供应商<input
                list="vendors"
                required
                maxlength="80"
                v-model.trim="form.supplier"
                placeholder="选择或输入供应商名称" /><datalist id="vendors">
                <option v-for="v in data.suppliers" :value="v" /></datalist
            ></label>
            <label
              >物料<select
                v-model="form.material"
                :disabled="!!form.needDay"
                @change="form.zone = zones[0]"
                required
              >
                <option disabled value="">请选择外购物料</option>
                <option v-for="m in materials" :value="m.code">
                  {{ m.code }} · {{ m.name }}（{{ m.unit }}）
                </option>
              </select></label
            >
            <div class="pair">
              <label
                >交货仓区<select required v-model="form.zone">
                  <option v-for="z in zones">{{ z }}</option>
                </select></label
              >
              <label
                >预计到货日<input
                  required
                  type="date"
                  v-model="form.due"
                  :min="today"
              /></label>
              <label
                >订购数量 {{ material?.unit
                }}<input
                  required
                  type="number"
                  min="0.001"
                  max="10000000"
                  step="0.001"
                  v-model.number="form.qty"
              /></label>
              <label
                >单价（元，可选）<input
                  type="number"
                  min="0"
                  max="10000000"
                  step="0.0001"
                  v-model.number="form.price"
              /></label>
            </div>
            <p v-if="material && !zones.length" class="dangertext">
              该物料没有可用的授权仓区
            </p>
          </template>
          <template v-else-if="current"
            ><p class="hint">
              {{ current.code }} · {{ current.supplier }}<br />{{
                current.name
              }}
              · {{ current.zone }} · 订购 {{ fmt(current.qty) }}
              {{ current.unit }} · 已收 {{ fmt(current.received) }}
              {{ current.unit }}<br />到货日 {{ current.due }} · 提单人
              {{ current.requester }}
            </p>
            <template v-if="command === 'poReceive'"
              ><div class="pair">
                <label
                  >实收数量 {{ current.unit
                  }}<input
                    required
                    type="number"
                    min="0.001"
                    :max="current.remaining"
                    step="0.001"
                    v-model.number="form.qty" /></label
                ><label
                  >生产日期<input
                    required
                    type="date"
                    :max="today"
                    v-model="form.made"
                /></label>
              </div>
              <label
                >入库批号<input
                  maxlength="80"
                  v-model.trim="form.lot"
                  placeholder="留空自动生成" /></label
            ></template>
            <p class="warning" v-if="command === 'poClose'">
              剩余 {{ current.remaining }}
              {{ current.unit }} 将停止收货，已入库物料不变。
            </p>
          </template>
          <label
            >{{ command === 'poCreate' ? '采购说明' : '操作说明'
            }}<input required v-model.trim="form.note" maxlength="200"
          /></label>
        </fieldset>
        <p class="dangertext" role="alert" v-if="failure">{{ failure }}</p>
        <div class="tools end">
          <button type="button" class="btn" :disabled="busy" @click="close">
            取消</button
          ><button
            class="primary"
            :disabled="
              busy ||
              offline ||
              !may(command) ||
              (command === 'poCreate' && !form.zone)
            "
          >
            {{ busy ? '保存中…' : retry ? '重试原操作' : actions[command] }}
          </button>
        </div>
      </form>
    </dialog>
  </div>
</template>
<style scoped>
.purchases {
  display: grid;
  gap: 16px;
  min-width: 0;
  color: #17354a;
}
.purchases > * {
  min-width: 0;
}
.purchases .spread,
.purchases .tools {
  gap: 10px;
  flex-wrap: wrap;
}
.heading h1,
.heading p,
h2 {
  margin: 0;
}
.heading p {
  margin-top: 6px;
  color: #617588;
}
.metrics {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: 14px;
}
.metrics button {
  display: grid;
  grid-template-columns: 1fr auto;
  text-align: left;
  padding: 16px 20px;
  color: #53687c;
  font-size: 13px;
  border: 1px solid #dce5ed;
}
.metrics button svg {
  grid-column: 2;
  grid-row: 1/3;
  align-self: center;
  color: #008a76;
}
.metrics strong {
  font-size: 25px;
  color: #122b40;
  margin-top: 6px;
}
.metrics .chosen {
  border-color: #008a76;
  background: #e8f7f3;
}
.late,
.late strong,
.late svg {
  color: #bb4c28 !important;
}
.purchaseFilters {
  padding: 15px 18px;
}
.searchBox {
  display: flex;
  align-items: center;
  gap: 6px;
  color: #617588;
}
.searchBox input {
  width: 265px;
  max-width: 100%;
}
.scroll {
  overflow: auto;
}
table {
  min-width: 900px;
  width: 100%;
}
small,
progress {
  display: block;
  margin-top: 5px;
  color: #657c90;
}
progress {
  width: 94px;
  height: 6px;
  accent-color: #008a76;
}
.history {
  background: #f4f8fb;
  white-space: normal;
  overflow-wrap: anywhere;
}
.history .spread {
  justify-content: flex-start;
}
.end {
  justify-content: flex-end;
}
dialog {
  border: 0;
  border-radius: 15px;
  width: min(540px, 94vw);
  max-height: 90dvh;
  overflow: auto;
  background: white;
  padding: 22px;
  color: #17354a;
  margin: auto;
}
dialog::backdrop {
  background: #112b4480;
}
fieldset {
  border: 0;
  padding: 0;
  margin: 14px 0;
  display: grid;
  gap: 13px;
  min-width: 0;
}
label {
  display: grid;
  gap: 6px;
  font-size: 14px;
  min-width: 0;
}
input,
select {
  width: 100%;
  min-width: 0;
}
.pair {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
}
.hint {
  background: #edf6f8;
  border-radius: 8px;
  padding: 12px;
  line-height: 1.8;
  margin: 0;
}
@media (max-width: 680px) {
  .metrics {
    grid-template-columns: 1fr 1fr;
    gap: 9px;
  }
  .metrics button {
    padding: 10px 14px;
  }
  .searchBox input {
    width: 225px;
  }
  .purchaseFilters {
    padding: 12px;
  }
  .pair {
    grid-template-columns: 1fr;
  }
}
</style>
