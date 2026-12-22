<script setup lang="ts">
import SupplierDesk from './SupplierDesk.vue';
import Pager from './Pager.vue';
import LotLedger from './LotLedger.vue';
import { computed, ref } from 'vue';
import {
  Boxes,
  Layers3,
  CalendarClock,
  ClipboardList,
  ShieldAlert,
  Download,
} from 'lucide-vue-next';
import { date, fmt, type Row, request, terminal } from './api';
import { download } from './excel';
const props = defineProps<{
  policy?: Row;
  device: string;
  lots: Row[];
  batches: Row[];
  paged?: Row;
  revision?: Row[];
  counts: Row[];
  query: string;
  canReview: boolean;
  user: string;
  offline: boolean;
  running: Row[];
}>();
const emit = defineEmits([
  'action',
  'lookup',
  'preview',
  'reload',
  'toast',
  'transfer',
]);
const ledger = ref('');
const supplierDesk = ref<Row>();
const edit = ref<Row>(),
  saving = ref(false),
  error = ref('');
async function savePolicy() {
  if (saving.value || props.offline) return;
  saving.value = true;
  try {
    await request('actions/policy', {
      ...edit.value,
      id: crypto.randomUUID(),
      terminal,
      device: props.device,
    });
    edit.value = undefined;
    emit('reload');
    emit('toast', '库存策略已更新');
  } catch (e: any) {
    error.value = e.message;
  } finally {
    saving.value = false;
  }
}
const tab = ref('全部批次'),
  zone = ref('全部仓区');
const isWarehouse = computed(() => ['warehouse', 'admin'].includes(props.user));
const isQC = computed(() => ['qc', 'admin'].includes(props.user));
const matches = (r: Row) =>
  JSON.stringify(r).toLowerCase().includes(props.query.toLowerCase()) &&
  (zone.value === '全部仓区' || zone.value === r.zone);
const lots = computed(() => props.lots.filter(matches));
const counts = computed(() => props.counts.filter(matches));
const staging = computed(() =>
  props.batches.filter((b) => b.rules?.wipMaterial && b.state === '已结批'),
);
const output = (b: Row) =>
  b.qty +
  ' 箱 × ' +
  b.rules.unitsPerCase +
  ' = ' +
  fmt(b.qty * b.rules.unitsPerCase) +
  ' ' +
  b.rules.outputUnit;
const tabs = computed(() => [
  { name: '全部批次', icon: Boxes, items: lots.value },
  {
    name: '自制半成品',
    icon: Layers3,
    items: lots.value.filter((l) => l.wip_batch),
  },
  {
    name: '临期预警',
    icon: CalendarClock,
    items: lots.value.filter(
      (l) => !l.danger && l.warning && l.qty + l.on_line > 0,
    ),
  },
  {
    name: '冻结或过期',
    icon: ShieldAlert,
    items: lots.value.filter((l) => l.danger),
  },
  {
    name: '盘点待确认',
    icon: ClipboardList,
    items: counts.value.filter((c) => c.status === '待确认'),
  },
]);
const isCount = computed(() => tab.value.startsWith('盘点'));
const listPage = ref<Row[]>([]);
const listKind = computed(() => (isCount.value ? 'counts' : 'lots'));
const usePages = computed(() => props.paged?.[listKind.value]);
const records = computed(() =>
  usePages.value
    ? listPage.value
    : tabs.value.find((t) => t.name === tab.value)?.items || counts.value,
);
function stockExport() {
  if (usePages.value && !isCount.value) {
    emit('transfer');
    return;
  }
  const data = records.value;
  if (isCount.value)
    download('盘点记录', [
      [
        '时间',
        '仓区',
        '批号',
        '账面',
        '实盘',
        '差异',
        '盘点人',
        '说明',
        '状态',
        '复核人',
        '复核时间',
        '处理意见',
      ],
      ...data.map((c) => [
        c.at,
        c.zone,
        c.lot,
        c.book,
        c.counted,
        Number((c.counted - c.book).toFixed(3)),
        c.actor,
        c.note,
        c.stale ? '待重盘' : c.status,
        c.reviewer,
        c.reviewed_at,
        c.decision,
      ]),
    ]);
  else
    download('库存明细', [
      [
        '仓区',
        '批号',
        '物料编码',
        '名称',
        '供应商',
        '单位',
        '收货',
        '在库',
        '线边',
        '其中离线预留',
        '到期日',
        '状态',
      ],
      ...data.map((l) => [
        l.zone,
        l.code,
        l.material,
        l.name,
        l.supplier,
        l.unit,
        l.received,
        l.qty,
        l.on_line,
        l.reserved,
        l.expires,
        l.status,
      ]),
    ]);
}
</script>
<template>
  <div class="stock-board">
    <SupplierDesk
      :show-ledger="true"
      v-if="supplierDesk"
      :initial="supplierDesk"
      :warehouse="isWarehouse"
      :offline="offline"
      :device="device"
      :revision="revision"
      @close="supplierDesk = undefined"
      @reload="emit('reload')"
      @ledger="
        (code) => {
          supplierDesk = undefined;
          ledger = code;
        }
      "
    />
    <LotLedger
      v-if="ledger"
      :key="ledger"
      :lot="ledger"
      :offline="offline"
      @close="ledger = ''"
      @lookup="
        (code) => {
          ledger = '';
          emit('lookup', code);
        }
      "
    />
    <section v-if="policy" class="card strategy">
      <div class="spread">
        <div>
          <b>{{ policy.method === 'FEFO' ? '先到期先出' : '先进先出' }}</b> ·
          偏离原因{{ policy.mandatory ? '必填' : '选填'
          }}<small
            >预警 {{ policy.warning }} 天内 · 紧急 {{ policy.critical }} 天内 ·
            含线边余量</small
          >
        </div>
        <button
          v-if="user === 'admin'"
          :disabled="offline"
          class="btn"
          @click="
            edit = edit ? undefined : { ...policy };
            error = '';
          "
        >
          {{ edit ? '取消' : '发料与预警设置' }}
        </button>
      </div>
      <form v-if="edit" @submit.prevent="savePolicy">
        <label
          >发料顺序<select v-model="edit.method">
            <option value="FEFO">先到期先出</option>
            <option value="FIFO">先进先出</option>
          </select></label
        >
        <label
          >预警天数<input
            required
            type="number"
            min="1"
            max="365"
            v-model.number="edit.warning"
        /></label>
        <label
          >紧急天数<input
            required
            type="number"
            min="1"
            :max="edit.warning"
            v-model.number="edit.critical"
        /></label>
        <label
          ><input type="checkbox" v-model="edit.mandatory" />偏离须填原因</label
        >
        <button class="primary" :disabled="saving || offline">保存策略</button
        ><span class="dangertext">{{ error }}</span>
      </form>
    </section>
    <section class="card staging" v-if="staging.length">
      <h2>半成品待入库 · {{ staging.length }} 批</h2>
      <div
        v-for="b in staging"
        :key="b.code"
        :data-staging="b.code"
        class="spread"
      >
        <div>
          <button class="link" @click="emit('lookup', b.code)">
            {{ b.code }}
          </button>
          <small>{{ b.wo }} · {{ b.rules.wipMaterial }}</small>
        </div>
        <b>{{ output(b) }}</b>
        <button
          v-if="isWarehouse"
          class="primary"
          :disabled="offline"
          @click="
            emit('action', 'stageWip', {
              batch: b.code,
              description: b.rules.wipMaterial + ' · ' + output(b),
            })
          "
        >
          半成品入库
        </button>
      </div>
    </section>
    <div class="filters">
      <button
        class="card"
        v-for="f in tabs"
        :key="f.name"
        :class="{ chosen: f.name === tab }"
        @click="tab = f.name"
      >
        <component :is="f.icon" :size="18" />{{ f.name
        }}<b>{{
          paged?.[f.name.startsWith('盘点') ? 'counts' : 'lots']
            ? '分页'
            : f.items.length
        }}</b>
      </button>
    </div>
    <section class="card tablecard">
      <div class="cardhead spread">
        <h2>{{ tab }} <small v-if="!isCount">按有效期升序</small></h2>
        <div class="tools">
          <button class="btn" :disabled="offline" @click="supplierDesk = {}">
            供应商退换货
          </button>
          <select v-model="zone" aria-label="仓区">
            <option v-for="z in ['全部仓区', '原料库', '冷库', '包材库']">
              {{ z }}
            </option>
          </select>
          <button
            class="btn"
            @click="tab = tab === '盘点记录' ? '全部批次' : '盘点记录'"
          >
            {{ tab === '盘点记录' ? '返回库存' : '盘点记录' }}
          </button>
          <button class="btn" :disabled="!records.length" @click="stockExport">
            <Download :size="15" />{{
              usePages ? (isCount ? '导出本页' : '后台导出全部') : '导出 Excel'
            }}
          </button>
        </div>
      </div>
      <Pager
        v-if="usePages"
        :kind="listKind"
        :tab="tab"
        :zone="zone"
        :offline="offline"
        :query="query"
        :revision="isCount ? counts : revision"
        @data="listPage = $event"
      />
      <div class="scroll balances" v-if="!isCount">
        <table>
          <thead>
            <tr>
              <th>批号 / 仓区</th>
              <th>物料 / 供应商</th>
              <th>在库 / 收货</th>
              <th>线边 / 预留</th>
              <th>到期日</th>
              <th>状态</th>
              <th>操作</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="l in records" :key="l.code" :data-lot="l.code">
              <td>
                <button class="link" @click="emit('lookup', l.code)">
                  {{ l.code }}</button
                ><small>{{ l.zone }}</small
                ><small
                  >收货
                  {{ l.received_at ? date(l.received_at) : '时间未知' }}</small
                >
              </td>
              <td>
                {{ l.name }}<small>{{ l.supplier }}</small>
              </td>
              <td>{{ fmt(l.qty) }} / {{ fmt(l.received) }} {{ l.unit }}</td>
              <td>{{ fmt(l.on_line) }} / {{ fmt(l.reserved) }} {{ l.unit }}</td>
              <td>
                {{ l.expires
                }}<small v-if="l.preferred" class="first">建议优先发料</small>
              </td>
              <td>
                <span
                  class="pill"
                  :class="
                    l.danger || l.critical ? 'danger' : l.warning ? 'warn' : ''
                  "
                  >{{ l.critical && !l.danger ? '紧急 · ' : ''
                  }}{{ l.status }}</span
                >
              </td>
              <td>
                <div class="tools">
                  <button
                    class="link"
                    v-if="isWarehouse"
                    :disabled="
                      offline || l.danger || l.qty <= 0 || !running.length
                    "
                    @click="
                      emit('action', 'issue', {
                        lot: l.code,
                        recommended: l.preferred_expires
                          ? {
                              code: l.preferred_code,
                              expires: l.preferred_expires,
                            }
                          : null,
                      })
                    "
                  >
                    发料
                  </button>
                  <button
                    class="link"
                    :disabled="offline"
                    @click="ledger = l.code"
                  >
                    对账
                  </button>
                  <button
                    v-if="isWarehouse && !l.wip_batch"
                    class="link"
                    :disabled="offline || l.danger || l.qty <= 0"
                    @click="supplierDesk = { ...l }"
                  >
                    退换货
                  </button>
                  <button
                    class="link"
                    @click="emit('preview', l.code, l.name, l)"
                  >
                    标签
                  </button>
                  <button
                    class="link"
                    v-if="isWarehouse && !l.wip_pending"
                    :disabled="offline"
                    @click="
                      emit('action', 'count', {
                        lot: l.code,
                        revision: l.revision,
                        book: l.qty,
                        unit: l.unit,
                        qty: '',
                      })
                    "
                  >
                    盘点
                  </button>
                  <button
                    class="link"
                    v-if="isWarehouse && l.zone !== '包材库'"
                    :disabled="offline || l.qty <= 0"
                    @click="
                      emit('action', 'move', {
                        lot: l.code,
                        revision: l.revision,
                        zone: l.zone === '冷库' ? '原料库' : '冷库',
                        previous: l.zone,
                        book: l.qty,
                        unit: l.unit,
                      })
                    "
                  >
                    移库
                  </button>
                  <button
                    class="link"
                    v-if="isQC && !l.wip_pending"
                    :disabled="offline"
                    @click="
                      emit('action', 'freeze', {
                        lot: l.code,
                        value: !l.frozen,
                      })
                    "
                  >
                    {{ l.frozen ? '解冻' : '冻结' }}
                  </button>
          <button class="link" v-if="isQC && l.frozen && !l.wip_pending" :disabled="offline"
            @click="emit('action', 'freeze', { lot: l.code, value: true, emergency: true })">紧急冻结</button>
                </div>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
      <div class="scroll" v-else>
        <table>
          <thead>
            <tr>
              <th>仓区 / 批号</th>
              <th>盘点人 / 时间</th>
              <th>账面</th>
              <th>实盘</th>
              <th>差异</th>
              <th>状态</th>
              <th>操作</th>
            </tr>
          </thead>
          <tbody>
            <template v-for="c in records" :key="c.id">
              <tr>
                <td>
                  {{ c.zone }} · {{ c.lot }}
                  <button
                    class="link"
                    :disabled="offline"
                    @click="ledger = c.lot"
                  >
                    对账
                  </button>
                </td>
                <td>{{ c.actor }} · {{ date(c.at) }}</td>
                <td>{{ fmt(c.book) }}</td>
                <td>{{ fmt(c.counted) }}</td>
                <td :class="{ dangertext: c.counted !== c.book }">
                  {{ fmt(c.counted - c.book) }}
                </td>
                <td>
                  <span
                    :class="[
                      'pill',
                      c.stale ? 'danger' : c.status === '待确认' ? 'warn' : '',
                    ]"
                    >{{ c.stale ? '已变化，须驳回' : c.status }}</span
                  >
                </td>
                <td>
                  <button
                    class="link"
                    v-if="canReview && c.status === '待确认'"
                    :disabled="offline"
                    @click="
                      emit('action', 'review', {
                        count: c.id,
                        lot: c.lot,
                        book: c.book,
                        counted: c.counted,
                        stale: c.stale,
                        decision: c.stale ? '驳回' : '',
                      })
                    "
                  >
                    复核</button
                  ><span v-else>{{ c.reviewer || '—' }}</span>
                </td>
              </tr>
              <tr>
                <td colspan="7" class="notes">
                  {{ c.note }}
                  <span v-if="c.decision"> · {{ c.decision }}</span>
                </td>
              </tr>
            </template>
          </tbody>
        </table>
      </div>
      <div class="empty" v-if="!records.length">暂无符合条件的记录</div>
    </section>
  </div>
</template>
<style scoped>
.staging {
  padding: 16px 18px;
  margin-bottom: 14px;
}
.staging h2 {
  font-size: 15px;
  margin: 0 0 8px;
}
.staging .spread {
  border-top: 1px solid var(--line);
  flex-wrap: wrap;
  padding-top: 10px;
  margin-top: 10px;
  gap: 10px;
  font-size: 14px;
}
.staging small {
  display: block;
  color: #63768b;
  margin-top: 4px;
}
.strategy {
  padding: 14px 18px;
  margin-bottom: 14px;
  font-size: 14px;
}
.strategy small {
  display: block;
  margin-top: 5px;
}
.strategy form,
.strategy .spread {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  align-items: center;
}
.strategy form {
  margin-top: 12px;
}
.strategy input,
.strategy select {
  width: auto;
  margin: 4px;
}

.filters {
  display: grid;
  grid-template-columns: repeat(5, minmax(0, 1fr));
  gap: 12px;
  margin-bottom: 16px;
}
.filters button {
  gap: 8px;
  color: #536884;
  padding: 15px;
}
.filters b {
  margin-left: auto;
  font-size: 21px;
}
.filters .chosen {
  color: #047765;
  border-color: #42af9f;
  background: #ecfaf7;
}
.cardhead {
  flex-wrap: wrap;
  height: auto;
  gap: 10px;
}
.cardhead h2 small {
  font-size: 12px;
  font-weight: 400;
  margin-left: 8px;
}
td small {
  display: block;
  margin-top: 4px;
}
.first {
  color: #047765;
}
.notes {
  color: #667c91;
  background: #fbfcfd;
  white-space: normal;
}
@media (max-width: 1160px) {
  .filters {
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 8px;
  }
  .filters button {
    padding: 10px;
    gap: 5px;
    font-size: 12px;
  }
  .filters b {
    font-size: 17px;
  }
  .cardhead .tools {
    flex-wrap: wrap;
  }
}
@media (max-width: 700px) {
  .balances table,
  .balances tbody {
    display: block;
    white-space: normal;
  }
  .balances thead {
    display: none;
  }
  .balances tr {
    display: grid;
    grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
    gap: 10px 12px;
    padding: 16px;
    border-top: 1px solid #e4ebf0;
    align-items: center;
  }
  .balances td {
    padding: 0;
    border: 0;
    overflow-wrap: anywhere;
  }
  .balances td:nth-child(even) {
    text-align: right;
  }
  .balances td:nth-child(3)::before,
  .balances td:nth-child(4)::before,
  .balances td:nth-child(5)::before {
    display: block;
    color: #758799;
    font-size: 11px;
    margin-bottom: 4px;
  }
  .balances td:nth-child(3)::before {
    content: '在库 / 收货';
  }
  .balances td:nth-child(4)::before {
    content: '线边 / 预留';
  }
  .balances td:nth-child(5)::before {
    content: '到期日';
  }
  .balances td:last-child {
    grid-column: 1/-1;
  }
  .balances .tools {
    flex-wrap: wrap;
    justify-content: space-between;
    border-top: 1px dashed #e2e8ee;
    padding-top: 6px;
  }
  .balances .tools button {
    padding: 7px 4px;
  }
  .balances .link {
    display: inline-block;
    text-align: left;
  }
}
</style>
