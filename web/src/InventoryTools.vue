<script setup lang="ts">
import { ref } from 'vue';
import { request, terminal, type Row } from './api';
import Pager from './Pager.vue';
import SupplierDesk from './SupplierDesk.vue';
import LotLedger from './LotLedger.vue';
const p = defineProps<{
  page: string;
  s: Row;
  device: string;
  offline: boolean;
  allowed: (k: string) => boolean;
  menu: (k: string) => boolean;
}>();
const emit = defineEmits(['lookup', 'reload']);
const query = ref(''),
  lots = ref<Row[]>([]),
  lot = ref(''),
  supplier = ref<Row>(),
  edit = ref<Row>(),
  err = ref(''),
  busy = ref(false);
async function save() {
  if (!edit.value || busy.value || !p.allowed('policy')) return;
  busy.value = true;
  err.value = '';
  try {
    await request('actions/policy', {
      ...edit.value,
      device: p.device,
      terminal,
      id: crypto.randomUUID(),
    });
    edit.value = undefined;
    emit('reload');
  } catch (e: any) {
    err.value = e.message;
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <section class="card padded" v-if="page === 'config'">
    <div class="spread">
      <h2>仓储预警与发料</h2>
      <button
        v-if="!edit"
        class="btn"
        :disabled="offline"
        @click="edit = { ...s.policy }"
      >
        设置策略
      </button>
    </div>
    <form v-if="edit" @submit.prevent="save" class="tools">
      <label
        >发料顺序<select v-model="edit.method">
          <option>FEFO</option>
          <option>FIFO</option>
        </select></label
      >
      <label
        >预警天数<input
          v-model.number="edit.warning"
          type="number"
          required /></label
      ><label
        >紧急天数<input
          type="number"
          v-model.number="edit.critical"
          required /></label
      ><label
        ><input
          type="checkbox"
          v-model="edit.mandatory"
        />偏离必须填写原因</label
      >
      <button class="primary" :disabled="busy || offline">保存</button
      ><button class="btn" type="button" @click="edit = undefined">取消</button>
    </form>
    <p v-if="err" class="dangertext">{{ err }}</p>
  </section>
  <section v-else class="card padded">
    <div class="spread">
      <h2>{{ page === 'ledger' ? '库存对账' : '供应商退换货' }}</h2>
      <button class="btn" v-if="page === 'supplier'" @click="supplier = {}">
        退换单与到货
      </button>
    </div>
    <input
      type="search"
      v-model.trim="query"
      placeholder="批号、物料或供应商"
    />
    <Pager
      kind="lots"
      :offline="offline"
      :query="query"
      :revision="s.lots"
      @data="lots = $event"
    />
    <div class="spread tracerow" v-for="row in lots" :key="row.code">
      <span
        >{{ row.code }} · {{ row.name }} · {{ row.zone }} · {{ row.qty
        }}{{ row.unit }} · {{ row.supplier }}</span
      >
      <button class="link" v-if="page === 'ledger'" @click="lot = row.code">
        查看流水
      </button>
      <button
        v-else-if="allowed('supplierReturn') && !row.wip_batch"
        :disabled="offline || row.qty <= 0"
        class="link"
        @click="supplier = row"
      >
        退换货
      </button>
    </div>
    <SupplierDesk
      v-if="supplier"
      :initial="supplier"
      :warehouse="
        supplier.code ? allowed('supplierReturn') : allowed('replacement')
      "
      :offline="offline"
      :device="device"
      :revision="s.lots"
      @reload="emit('reload')"
      @close="supplier = undefined"
      @ledger="
        (code) => {
          if (menu('ledger')) {
            supplier = undefined;
            lot = code;
          }
        }
      "
      :show-ledger="menu('ledger')"
    />
    <LotLedger
      v-if="lot && menu('ledger')"
      :lot="lot"
      :offline="offline"
      @close="lot = ''"
      @lookup="(code) => menu('trace') && emit('lookup', code)"
    />
  </section>
</template>
<style scoped>
.tools,
.spread {
  flex-wrap: wrap;
  gap: 10px;
}
input {
  max-width: 100%;
}
.tracerow {
  overflow-wrap: anywhere;
}
</style>
