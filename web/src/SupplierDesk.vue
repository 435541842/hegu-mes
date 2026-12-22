<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { ArrowLeftRight, Download, X, CheckCircle2 } from 'lucide-vue-next';
import { date, fmt, request, terminal, type Row } from './api';
import { download } from './excel';
import Pager from './Pager.vue';

const props = defineProps<{
  initial: Row;
  warehouse: boolean;
  showLedger?: boolean;
  offline: boolean;
  device: string;
  revision?: Row[];
}>();
const emit = defineEmits<{ close: []; reload: []; ledger: [lot: string] }>();
const dialog = ref<HTMLDialogElement>();
const source = ref<Row>(props.initial);
const view = ref<'orders' | 'arrivals' | 'send' | 'receive'>(
  props.initial.code ? 'send' : 'orders',
);
const rows = ref<Row[]>([]);
const query = ref(''),
  tab = ref('全部单据');
const mode = ref('退货'),
  qty = ref<number | string>(''),
  slip = ref(''),
  note = ref(''),
  made = ref('');
const saving = ref(false),
  error = ref(''),
  notice = ref('');
const retry = ref<Row>();
const receiving = computed(() => view.value === 'receive');
const limit = computed(() =>
  receiving.value ? source.value.remaining : source.value.qty,
);
const orders = computed(() => view.value === 'orders');
onMounted(() => dialog.value?.showModal());
function back() {
  rows.value = [];
  view.value = 'orders';
  error.value = '';
  retry.value = undefined;
}
function select(row: Row, target: 'receive' | 'arrivals') {
  source.value = row;
  view.value = target;
  notice.value = '';
  rows.value = [];
  slip.value = '';
  qty.value = '';
  made.value = '';
}
async function submit() {
  if (saving.value || props.offline || !props.warehouse) return;
  const row = source.value;
  const receive = receiving.value;
  const body = retry.value ?? {
    id: crypto.randomUUID(),
    terminal,
    device: props.device,
    qty: qty.value,
    slip: slip.value.trim(),
    ...(receive
      ? { returnId: row.id, made: made.value }
      : {
          lot: row.code,
          revision: row.revision,
          mode: mode.value,
          note: note.value.trim(),
        }),
  };
  saving.value = true;
  error.value = '';
  try {
    const result = await request(
      'actions/' + (receive ? 'replacement' : 'supplierReturn'),
      body,
    );
    notice.value = receive
      ? '已收货 · 新批号 ' +
        result.lot +
        ' 已冻结待检，待到货 ' +
        fmt(result.remaining) +
        ' ' +
        row.unit
      : '已登记' +
        mode.value +
        ' · ' +
        row.code +
        ' 仓内余量 ' +
        fmt(result.onHand) +
        ' ' +
        row.unit;
    query.value = receive ? row.slip : body.slip;
    tab.value = '全部单据';
    back();
    emit('reload');
  } catch (e: any) {
    if (!e.status || e.status >= 500) {
      retry.value = body;
      error.value =
        '未确认结果。请用原操作号重试，或按单号查账后再操作。操作号 ' + body.id;
    } else {
      retry.value = undefined;
      error.value = e.message;
    }
  } finally {
    saving.value = false;
  }
}
function exportPage() {
  const sheet = orders.value
    ? [
        [
          '退货日期',
          '退货单号',
          '类型',
          '供应商',
          '原物料批号',
          '物料',
          '仓区',
          '单位',
          '退回',
          '已到货',
          '待到货',
          '经办人',
          '说明',
          '操作号',
        ],
        ...rows.value.map((r) => [
          date(r.at),
          r.slip,
          r.mode,
          r.supplier,
          r.lot,
          r.name,
          r.zone,
          r.unit,
          r.qty,
          r.arrived,
          r.remaining,
          r.actor,
          r.note,
          r.id,
        ]),
      ]
    : [
        [
          '原单',
          source.value.slip,
          '原批号',
          source.value.lot,
          '供应商',
          source.value.supplier,
          '单位',
          source.value.unit,
        ],
        [
          '到货日期',
          '送货单号',
          '新物料批号',
          '数量',
          '生产日期',
          '到期日期',
          '当前冻结状态',
          '经办人',
          '操作号',
        ],
        ...rows.value.map((r) => [
          date(r.at),
          r.slip,
          r.lot,
          r.qty,
          r.made,
          r.expires,
          r.frozen ? '已冻结' : '未冻结',
          r.actor,
          r.id,
        ]),
      ];
  download(orders.value ? '退换货记录' : '换货到货明细', sheet);
}
</script>
<template>
  <dialog
    ref="dialog"
    class="supplier"
    aria-labelledby="supplier-title"
    @close="emit('close')"
    @cancel="
      (e) => {
        if (saving) e.preventDefault();
      }
    "
  >
    <header class="spread">
      <h2 id="supplier-title"><ArrowLeftRight :size="18" />供应商退换货</h2>
      <button
        aria-label="关闭退换货"
        :disabled="saving"
        @click="dialog?.close()"
      >
        <X :size="21" />
      </button>
    </header>
    <div class="inside">
      <p v-if="offline" class="dangertext" role="alert">
        已断网，恢复连接后再查询或办理退换货。
      </p>
      <template v-if="view === 'send' || receiving">
        <section class="context">
          <b>{{ source.name }} · {{ source.code || source.lot }}</b>
          <span>{{ source.supplier }} · {{ source.zone }}</span>
          <span v-if="receiving">原退货单 {{ source.slip }}</span>
          <strong
            >{{ receiving ? '待到货' : '仓内可退' }} {{ fmt(limit) }}
            {{ source.unit }}</strong
          >
        </section>
        <form @submit.prevent="submit">
          <fieldset :disabled="saving || offline || !!retry || !warehouse">
            <label v-if="!receiving"
              >处理方式<select v-model="mode">
                <option>退货</option>
                <option>换货</option>
              </select></label
            >
            <label v-else
              >新货生产日期<input type="date" v-model="made" required
            /></label>
            <label
              >{{ receiving ? '到货数量' : '退货数量' }}（{{
                source.unit
              }}）<input
                type="number"
                step="0.001"
                min="0.001"
                :max="limit"
                v-model="qty"
                required
            /></label>
            <label class="full"
              >{{ receiving ? '送货单号' : '退货单号'
              }}<input
                v-model="slip"
                maxlength="200"
                required
                placeholder="与纸质单据一致"
            /></label>
            <label class="full" v-if="!receiving"
              >退货原因<input
                v-model="note"
                maxlength="200"
                required
                placeholder="填写退货原因和现场核验情况"
            /></label>
          </fieldset>
          <p>
            {{
              receiving
                ? '本次到货生成独立新批号，按原物料和供应商入库。质检解冻前禁止领用。'
                : '确认后立即扣减仓内库存，请核对实物和交接单。' +
                  (mode === '换货'
                    ? '后续可分批登记到货。'
                    : '仅退货不生成换货额度。')
            }}
          </p>
          <p v-if="error" role="alert" class="dangertext">{{ error }}</p>
          <div class="tools end">
            <button class="btn" type="button" :disabled="saving" @click="back">
              查看单据
            </button>
            <button class="primary" :disabled="saving || offline || !warehouse">
              {{
                saving
                  ? '提交中…'
                  : retry
                    ? '原单重试'
                    : receiving
                      ? '确认到货并冻结'
                      : '确认退货出库'
              }}
            </button>
          </div>
        </form>
      </template>
      <template v-else-if="!offline">
        <p class="notice" role="status" v-if="notice">
          <CheckCircle2 :size="17" />{{ notice }}
        </p>
        <div class="tools filters">
          <template v-if="orders">
            <input
              v-model="query"
              aria-label="搜索退换货"
              placeholder="单号、批号、物料或供应商"
              maxlength="200"
            />
            <select v-model="tab" aria-label="到货筛选">
              <option>全部单据</option>
              <option>待到货</option>
            </select>
          </template>
          <template v-else
            ><button class="link" @click="back">返回单据</button
            ><b>{{ source.slip }} · 到货明细</b></template
          >
          <button class="btn" :disabled="!rows.length" @click="exportPage">
            <Download :size="14" />导出本页
          </button>
        </div>
        <Pager
          :kind="orders ? 'supplierReturns' : 'replacements'"
          :query="orders ? query : source.id"
          :tab="tab"
          :revision="revision"
          :offline="offline"
          @data="rows = $event"
        />
        <p v-if="!rows.length" class="empty">
          {{
            orders
              ? '暂无匹配单据。仓管可从库存行的「退换货」办理出库。'
              : '本单暂无到货记录。'
          }}
        </p>
        <article v-for="r in rows" :key="r.id">
          <div class="spread">
            <b>{{ r.slip }}</b
            ><span
              :class="[
                'pill',
                orders ? (r.remaining ? 'warn' : '') : r.frozen ? 'danger' : '',
              ]"
              >{{
                orders
                  ? r.mode === '退货'
                    ? '已退货'
                    : r.remaining
                      ? '待到货'
                      : '已到齐'
                  : r.frozen
                    ? '已冻结'
                    : '未冻结'
              }}</span
            >
          </div>
          <div class="identity">
            {{
              orders
                ? r.name + ' · ' + r.supplier
                : source.name + ' · ' + source.supplier
            }}
            ·
            <button
              v-if="showLedger"
              class="link"
              @click="emit('ledger', r.lot)"
            >
              {{ r.lot }}
            </button>
          </div>
          <div class="amounts">
            <div>
              <small>{{ orders ? '已退回' : '本次到货' }}</small
              ><strong
                >{{ fmt(r.qty) }} {{ orders ? r.unit : source.unit }}</strong
              >
            </div>
            <template v-if="orders && r.mode === '换货'">
              <div>
                <small>已到货</small><strong>{{ fmt(r.arrived) }}</strong>
              </div>
              <div>
                <small>待到货</small
                ><strong class="accent">{{ fmt(r.remaining) }}</strong>
              </div>
            </template>
            <template v-if="!orders">
              <div>
                <small>生产日期</small><strong>{{ r.made }}</strong>
              </div>
              <div>
                <small>到期日</small><strong>{{ r.expires }}</strong>
              </div>
            </template>
          </div>
          <p v-if="orders">{{ r.note }}</p>
          <footer class="spread">
            <small>{{ date(r.at) }} · {{ r.actor }}</small>
            <div class="tools" v-if="orders && r.mode === '换货'">
              <button class="link" @click="select(r, 'arrivals')">
                到货明细
              </button>
              <button
                v-if="warehouse && r.remaining > 0"
                class="primary"
                @click="select(r, 'receive')"
              >
                登记到货
              </button>
            </div>
          </footer>
        </article>
      </template>
    </div>
  </dialog>
</template>
<style scoped>
.supplier {
  width: min(700px, 96vw);
  max-height: 92dvh;
  margin: auto;
  padding: 0;
  border: 0;
  border-radius: 16px;
  color: var(--ink);
  font-size: 14px;
  overflow-wrap: anywhere;
  font-variant-numeric: tabular-nums;
}
.supplier::backdrop {
  background: #0a223760;
}
header {
  position: sticky;
  top: 0;
  z-index: 1;
  background: white;
  padding: 16px 22px;
  border-bottom: 1px solid var(--line);
}
h2,
.notice {
  display: flex;
  align-items: center;
  gap: 10px;
}
h2 svg,
.accent {
  color: #047765;
}
.inside {
  padding: 20px 22px;
}
.context,
.notice {
  color: #066553;
  background: #edf9f5;
  border: 1px solid #c8e8dc;
  padding: 14px 16px;
  border-radius: 10px;
  margin: 0 0 16px;
}
.context {
  display: grid;
  gap: 5px;
}
.context strong {
  font-size: 18px;
}
fieldset {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 14px;
  border: none;
  padding: 0;
  margin: 0;
  min-width: 0;
}
label,
.context span,
small,
p {
  color: #586d80;
}
label {
  display: grid;
  gap: 5px;
  font-size: 13px;
  min-width: 0;
}
input,
select {
  width: 100%;
  height: 42px;
}
.full {
  grid-column: 1/-1;
}
.spread,
.tools {
  flex-wrap: wrap;
  gap: 10px;
}
.filters input {
  flex: 1;
  min-width: 190px;
}
.filters select {
  width: auto;
}
.end {
  justify-content: flex-end;
  margin-top: 20px;
}
article {
  border-radius: 12px;
  border: 1px solid var(--line);
  padding: 16px;
  margin-top: 12px;
}
.identity {
  margin: 7px 0 12px;
}
.identity button {
  display: inline;
  text-align: left;
  overflow-wrap: anywhere;
}
.amounts {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  padding: 10px 13px;
  background: #f4f8fb;
  border-radius: 8px;
  gap: 8px;
}
.amounts strong {
  display: block;
  margin-top: 3px;
  font-size: 16px;
}
footer {
  border-top: 1px solid var(--line);
  padding-top: 12px;
  margin-top: 12px;
}
@media (max-width: 600px) {
  :deep(.paging span) {
    width: 100%;
  }
  :deep(.paging) {
    justify-content: space-between;
  }
  :deep(.paging .btn) {
    min-height: 40px;
  }
  .inside,
  header,
  article {
    padding: 14px;
  }
  .filters input {
    flex-basis: 100%;
  }
  .amounts strong {
    font-size: 13px;
  }
  .amounts {
    padding: 9px;
    gap: 4px;
  }
  fieldset {
    grid-template-columns: minmax(0, 1fr);
  }
  .primary,
  .btn {
    min-height: 42px;
  }
}
</style>
