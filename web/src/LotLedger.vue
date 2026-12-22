<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue';
import {
  CheckCircle2,
  AlertTriangle,
  X,
  RefreshCw,
  Download,
  BookOpen,
} from 'lucide-vue-next';
import { actions, date, fmt, request, type Row } from './api';
import { download } from './excel';

const props = defineProps<{ lot: string; offline: boolean }>();
const emit = defineEmits(['close', 'lookup']);
const dialog = ref<HTMLDialogElement>();
const data = ref<Row>();
const balance = computed(() => data.value?.balance);
const busy = ref(false);
const error = ref('');
const cursors = ref<string[]>([]);
const signed = (n: number) => (n > 0 ? '+' : '') + fmt(n);
const nameOf = (key: string) =>
  key === 'businessRow' ? '期初库存' : actions[key] || key;
const checks = computed(() => {
  const b = balance.value;
  return b
    ? [
        ['入库原数', b.received, '入库流水', b.recorded],
        ['盘点调整', signed(b.adjusted), '整包退库', b.returned],
        [
          '退给供应商',
          b.supplierReturned,
          '原收货减退货',
          Number((b.received - b.supplierReturned).toFixed(3)),
        ],
        ['领料出库', b.issued, '开包退回', b.remainder],
        ['线边预留', b.reserved, '未结授权', b.granted],
        ['仓内账差', signed(b.warehouseGap), '线边批次差额合计', b.lineGap],
        ['预留差额合计', b.grantGap, '线边可用', b.available],
      ]
    : [];
});
let generation = 0;
async function load(stack: string[] = []) {
  if (props.offline) return;
  const current = ++generation;
  busy.value = true;
  error.value = '';
  try {
    const query = new URLSearchParams({ lot: props.lot, size: '20' });
    if (stack.length) query.set('before', stack[stack.length - 1]);
    const result = await request('lot-ledger?' + query);
    if (current !== generation) return;
    if (result.balance?.lot !== props.lot)
      throw Error('未能核实对账单，请刷新');
    data.value = result;
    cursors.value = stack;
    dialog.value?.querySelector('.movements')?.scrollTo(0, 0);
  } catch (e: any) {
    if (current === generation) error.value = e.message || '读取失败，请刷新';
  } finally {
    if (current === generation) busy.value = false;
  }
}
onMounted(() => {
  dialog.value?.showModal();
  load();
});
watch(
  () => props.offline,
  (offline) => {
    if (offline) {
      generation++;
      busy.value = false;
      data.value = undefined;
    } else load();
  },
);
function exportSheet() {
  const d = data.value;
  const b = balance.value;
  if (!d || !b || busy.value || props.offline || error.value) return;
  download('物料对账单', [
    [
      '批号',
      props.lot,
      '物料',
      d.material,
      d.name,
      '仓区',
      d.zone,
      '单位',
      d.unit,
    ],
    [
      '查询时间',
      d.asOf,
      '核对结果',
      b.issues.join('、') || '收支平衡',
      '冻结',
      b.frozen ? '是' : '否',
    ],
    [
      '收货加调整减退货',
      Number((b.received + b.adjusted - b.supplierReturned).toFixed(3)),
      '仓内',
      b.warehouse,
      '线边',
      b.line,
      '净耗',
      b.consumed,
      '收支差额',
      b.difference,
    ],
    ...checks.value,
    [
      '本页流水',
      '第 ' + (cursors.value.length + 1) + ' 页',
      d.next ? '仍有更早记录' : '已到最早记录',
    ],
    [
      '操作时间',
      '操作号',
      '业务',
      '成品批次',
      '设备',
      '操作人',
      '业务量',
      '仓内变化',
      '线边变化',
      '净耗变化',
      '备注',
    ],
    ...d.entries.map((r: Row) => [
      r.at,
      r.id,
      nameOf(r.action),
      r.batch,
      r.device,
      r.actor,
      r.qty,
      r.warehouse,
      r.line,
      r.consumed,
      r.note,
    ]),
  ]);
}
</script>
<template>
  <dialog
    ref="dialog"
    class="ledger"
    aria-labelledby="ledger-title"
    @close="emit('close')"
  >
    <header>
      <div class="title">
        <BookOpen :size="19" />
        <h2 id="ledger-title">物料对账单</h2>
      </div>
      <button aria-label="关闭对账单" @click="dialog?.close()">
        <X :size="21" />
      </button>
    </header>
    <div class="body">
      <div class="spread meta">
        <div>
          <h2>
            {{ lot }}
            <span v-if="balance?.frozen" class="pill danger">已冻结</span>
          </h2>
          <p v-if="data">
            {{ data.name }} · {{ data.zone }} · 单位 {{ data.unit }} ·
            {{ date(data.asOf) }} 查询
          </p>
        </div>
        <div class="tools">
          <button class="btn" :disabled="busy || offline" @click="load()">
            <RefreshCw :size="14" />刷新
          </button>
          <button
            class="btn"
            :disabled="busy || offline || !data || !!error"
            @click="exportSheet"
          >
            <Download :size="14" />导出本页
          </button>
        </div>
      </div>
      <p v-if="offline || error" class="dangertext" role="alert">
        {{ offline ? '已断网，恢复连接后重新对账' : error }}
      </p>
      <p v-else-if="busy" role="status">正在核对库存和流水…</p>
      <template v-if="data && balance && !offline && !error">
        <section class="summary" :class="{ conflict: balance.issues.length }">
          <div class="verdict">
            <AlertTriangle
              v-if="balance.issues.length"
              :size="17"
            /><CheckCircle2 v-else :size="17" />
            <b>{{ balance.issues.length ? '待核对' : '收支平衡' }}</b>
            <span
              >收支差额 {{ signed(balance.difference) }} {{ data.unit }}</span
            >
          </div>
          <div class="equation">
            <div>
              <small>收货 ＋ 调整 − 退货</small
              ><strong>{{
                fmt(
                  balance.received +
                    balance.adjusted -
                    balance.supplierReturned,
                )
              }}</strong>
            </div>
            <div>
              <small>仓内余额</small
              ><strong>{{ fmt(balance.warehouse) }}</strong>
            </div>
            <div>
              <small>线边余额</small><strong>{{ fmt(balance.line) }}</strong>
            </div>
            <div>
              <small>累计净耗</small
              ><strong>{{ fmt(balance.consumed) }}</strong>
            </div>
          </div>
          <p v-if="balance.issues.length">
            {{ balance.issues.join('、') }}。涉及该物料的成品暂不能放行或出货。
          </p>
          <p v-if="balance.pending">请到「盘点待确认」复核该批号。</p>
        </section>
        <div class="facts">
          <template v-for="row in checks" :key="row[0]">
            <div>
              {{ row[0]
              }}<b>{{ typeof row[1] === 'number' ? fmt(row[1]) : row[1] }}</b>
            </div>
            <div>
              {{ row[2] }}<b>{{ fmt(row[3]) }}</b>
            </div>
          </template>
        </div>
        <p>
          预留已包含在线边余额中。线边差额按批次、预留差额按设备取绝对值后相加。
        </p>
        <div class="spread pages">
          <h2>批号流水</h2>
          <div class="tools">
            <button
              class="link"
              :disabled="busy || !cursors.length"
              @click="load(cursors.slice(0, -1))"
            >
              上一页
            </button>
            <small>第 {{ cursors.length + 1 }} 页</small>
            <button
              class="link"
              :disabled="busy || !data.next"
              @click="load([...cursors, data.next])"
            >
              下一页
            </button>
          </div>
        </div>
        <div class="movements">
          <table>
            <thead>
              <tr>
                <th>业务 / 时间</th>
                <th>成品批次 / 设备</th>
                <th>仓内</th>
                <th>线边</th>
                <th>净耗</th>
                <th>操作人 / 说明</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="entry in data.entries" :key="entry.id">
                <td>
                  <b>{{ nameOf(entry.action) }}</b
                  ><small>{{ date(entry.at) }}</small>
                </td>
                <td>
                  <button
                    class="link"
                    v-if="entry.batch"
                    @click="emit('lookup', entry.batch)"
                  >
                    {{ entry.batch }}</button
                  ><span v-else>—</span><small>{{ entry.device }}</small>
                </td>
                <td
                  v-for="k in ['warehouse', 'line', 'consumed']"
                  :key="k"
                  :class="{ gain: entry[k] > 0 }"
                >
                  {{ entry[k] ? signed(entry[k]) : '—' }}
                </td>
                <td>
                  <details>
                    <summary>
                      {{ entry.actor }} · {{ fmt(entry.qty) }} {{ data.unit }}
                    </summary>
                    <small>{{ entry.note }}<br />操作号 {{ entry.id }}</small>
                  </details>
                </td>
              </tr>
            </tbody>
          </table>
          <p v-if="!data.entries.length">暂无该批号流水</p>
        </div>
      </template>
    </div>
  </dialog>
</template>
<style scoped>
.ledger {
  margin: auto;
  width: min(890px, 96vw);
  max-height: 92dvh;
  border: 0;
  border-radius: 16px;
  box-shadow: 0 16px 64px #10273733;
  padding: 0;
  color: var(--ink);
  font-variant-numeric: tabular-nums;
}
.ledger::backdrop {
  background: #0a223760;
}
header,
.title,
.verdict,
.facts div {
  display: flex;
  align-items: center;
  gap: 10px;
}
header {
  justify-content: space-between;
  padding: 16px 24px;
  border-bottom: 1px solid var(--line);
  background: white;
  position: sticky;
  top: 0;
  z-index: 2;
}
.title svg,
.gain,
.verdict {
  color: #037a67;
}
.body {
  padding: 20px 24px;
}
.meta {
  flex-wrap: wrap;
  gap: 10px;
  overflow-wrap: anywhere;
}
.summary {
  margin: 18px 0 8px;
  padding: 16px 20px;
  border: 1px solid #cce8e2;
  border-radius: 12px;
  background: #effaf7;
}
.summary.conflict {
  background: #fff7ed;
  border-color: #f8dcbd;
}
.conflict .verdict,
.conflict p {
  color: #a94e12;
}
.verdict {
  flex-wrap: wrap;
}
.verdict span {
  margin-left: auto;
  font-size: 13px;
}
.equation,
.facts {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: 12px;
  margin-top: 12px;
}
.equation strong {
  display: block;
  font-size: 23px;
  overflow-wrap: anywhere;
}
.equation small {
  color: #496274;
}
.facts {
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 0 32px;
  font-size: 13px;
  color: #506479;
}
.facts div {
  justify-content: space-between;
  padding: 6px 0;
  border-bottom: 1px solid var(--line);
}
.facts b {
  color: var(--ink);
}
.pages {
  margin: 20px 0 10px;
}
.movements {
  max-height: 35dvh;
  overflow: auto;
}
table {
  min-width: 690px;
  width: 100%;
}
th {
  position: sticky;
  top: 0;
  z-index: 1;
  background: #f2f6f9;
}
td,
th {
  padding: 10px;
  font-size: 13px;
}
td small {
  display: block;
}
details {
  white-space: normal;
  overflow-wrap: anywhere;
  max-width: 220px;
}
summary {
  cursor: pointer;
}
@media (max-width: 640px) {
  .body,
  header {
    padding: 14px;
  }
  .equation {
    grid-template-columns: 1fr 1fr;
  }
  .facts {
    grid-template-columns: 1fr;
  }
  .summary {
    padding: 12px;
  }
  .tools {
    gap: 8px;
  }
  .pages h2 {
    font-size: 15px;
  }
  .pages button {
    padding: 8px 2px;
  }
  .verdict span {
    font-size: 12px;
  }
  .movements {
    max-height: 50dvh;
  }
}
</style>
