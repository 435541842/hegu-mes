<script setup lang="ts">
import { computed, ref, watch, onUnmounted } from 'vue';
import { Scale, RefreshCw } from 'lucide-vue-next';
import { request, date, type Row } from '../api';

const props = defineProps<{
  batch: string;
  device: string;
  lot: string;
  locked: boolean;
}>();
const emit = defineEmits<{
  submit: [
    value: {
      batch: string;
      lot: string;
      device: string;
      reading: Row;
      quantity: number;
      stockUnit: string;
    },
  ];
}>();
const data = ref<Row>(),
  unit = ref(''),
  gross = ref(''),
  tare = ref('0'),
  cases = ref(1),
  sample = ref(''),
  busy = ref(false),
  error = ref('');
const basis = computed(() => data.value?.basis),
  result = ref<Row>();
const locked = computed(() => busy.value || props.locked);
const scope = { batch: props.batch, device: props.device, lot: props.lot };
const scale = computed(() =>
  data.value?.scales.find((s: Row) => s.machine === sample.value),
);
const reading = computed(() => ({
  stamp: basis.value?.stamp,
  unit: unit.value,
  gross: gross.value,
  tare: tare.value,
  cases: cases.value,
  ...(scale.value
    ? { machine: scale.value.machine, sample: scale.value.id }
    : {}),
}));
watch(
  reading,
  () => {
    result.value = undefined;
    error.value = '';
  },
  { flush: 'sync' },
);
const abort = new AbortController();
onUnmounted(() => abort.abort());
function selectSource() {
  unit.value = scale.value ? 'g' : basis.value!.units[0].name;
  gross.value = scale.value ? String(scale.value.grams) : '';
  tare.value = '0';
}
async function load(check: boolean) {
  if (locked.value || !props.lot) return;
  busy.value = true;
  error.value = '';
  result.value = undefined;
  try {
    if (!check) data.value = undefined;
    const current = reading.value;
    const response = await request(
      'weighing/preview',
      { ...scope, ...(check ? { reading: current } : {}) },
      undefined,
      abort.signal,
    );
    if (check) {
      if (current === reading.value) result.value = response.result;
    } else {
      data.value = response;
      sample.value = '';
      unit.value =
        basis.value!.units.find((u: Row) => u.name === 'g')?.name ||
        basis.value!.stockUnit;
      gross.value = '';
      tare.value = '0';
      cases.value = 1;
    }
  } catch (e: any) {
    error.value = e.message;
  } finally {
    busy.value = false;
  }
}
function commit() {
  if (locked.value || !result.value?.passed) return;
  emit('submit', {
    ...scope,
    reading: reading.value,
    quantity: result.value.quantity,
    stockUnit: result.value.stockUnit,
  });
  result.value = undefined;
}
</script>
<template>
  <section class="measure" aria-label="精密称量投料">
    <div class="spread">
      <b><Scale :size="18" /> 精密称量</b>
      <button
        type="button"
        class="btn"
        :disabled="locked || !lot"
        @click="load(false)"
      >
        <RefreshCw :size="15" /> {{ basis ? '刷新秤读数' : '读取配方与秤' }}
      </button>
    </div>
    <p v-if="error" class="warning fail" role="alert">{{ error }}</p>
    <small v-if="!basis"
      >先扫描或输入已领用的物料批号，再读取本批标准。此模式下回车不会直接扣料。</small
    >
    <template v-else>
      <div class="spec">
        <div>
          <small>物料 / 批号</small><b>{{ basis.material }} · {{ lot }}</b>
        </div>
        <div>
          <small>每箱标准</small
          ><b>{{ basis.perCase }} {{ basis.stockUnit }}</b>
        </div>
        <div>
          <small>允许偏差</small><b>±{{ basis.tolerance }}%</b>
        </div>
      </div>
      <form @submit.prevent="load(true)">
        <fieldset :disabled="locked">
          <label
            >数据来源<select v-model="sample" @change="selectSource">
              <option value="">手工录入</option>
              <option v-for="s in data!.scales" :key="s.id" :value="s.machine">
                {{ s.machine }} · {{ s.grams }} g
              </option>
            </select></label
          >
          <label
            >对应箱数<input
              v-model.number="cases"
              type="number"
              min="1"
              :max="basis.plan"
              step="1"
              required
          /></label>
          <label
            >毛重 / 数量<input
              v-model="gross"
              :readonly="!!sample"
              placeholder="0"
              inputmode="decimal"
              required
          /></label>
          <label
            >皮重<input v-model="tare" inputmode="decimal" required
          /></label>
          <label
            >称量单位<select
              v-model="unit"
              :disabled="!!sample"
              @change="
                gross = '';
                tare = '0';
              "
            >
              <option v-for="u in basis.units" :key="u.name">
                {{ u.name }}
              </option>
            </select></label
          >
          <button class="btn" type="submit">核对净量</button>
        </fieldset>
      </form>
      <small v-if="scale"
        >{{ date(scale.observed) }} ·
        电子秤毛重已锁定，请确认设备归零及实物。</small
      >
      <small v-else
        >仅列出本线近期连续两次一致的有效克重。计数单位请填整数，皮重填
        0。</small
      >
      <div
        v-if="result"
        class="verdict"
        :class="{ outside: !result.passed }"
        role="status"
      >
        <b
          >{{ result.passed ? '公差内' : '超差，禁止本次入账' }} · 净量
          {{ result.net }} {{ result.unit }}</b
        >
        <span
          >目标 {{ result.target }} ± {{ result.margin }}
          {{ result.stockUnit }} · 偏差 {{ result.difference }}
          {{ result.stockUnit }}</span
        >
        <button
          type="button"
          class="primary"
          :disabled="locked || !result.passed"
          @click="commit"
        >
          确认称量投料 {{ result.quantity }} {{ result.stockUnit }}
        </button>
      </div>
      <details v-if="data!.history.length">
        <summary>本设备该批号最近称量（{{ data!.history.length }}）</summary>
        <p v-for="h in data!.history" :key="h.id">
          {{ date(h.at) }} · {{ h.actor }} · {{ h.machine || '手工' }} ·
          {{ h.evidence.net }} {{ h.evidence.unit }} → {{ h.qty }}
          {{ h.evidence.stockUnit }} · {{ h.reversed ? '已撤销' : '已入账' }}
        </p>
      </details>
    </template>
  </section>
</template>
<style scoped>
.measure {
  margin: 12px 0;
  border: 1px solid #d4e1e5;
  border-radius: 14px;
  padding: 16px;
  display: grid;
  gap: 14px;
  overflow-wrap: anywhere;
  background: var(--panel, #fff);
}
.measure b {
  display: flex;
  align-items: center;
  gap: 8px;
}
.spec,
fieldset {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(145px, 100%), 1fr));
  gap: 12px;
  min-width: 0;
  border: 0;
  margin: 0;
  padding: 0;
  align-items: end;
}
.spec {
  background: #eff6f7;
  border-radius: 10px;
  padding: 12px;
  color: #174b52;
}
.measure label,
.verdict {
  display: grid;
  gap: 6px;
  min-width: 0;
}
.measure input,
.measure select {
  min-width: 0;
  width: 100%;
  min-height: 42px;
}
.verdict {
  padding: 14px;
  border-radius: 10px;
  background: #e6f6ef;
  color: #135a44;
}
.outside {
  background: #fff0ea;
  color: #993416;
}
.measure summary {
  cursor: pointer;
}
</style>
