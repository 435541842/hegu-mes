<script setup lang="ts">
import { ref, watch, computed, onUnmounted } from 'vue';
import { Scale } from 'lucide-vue-next';
import { request, date, type Row } from './api';
const props = defineProps<{ offline: boolean }>();
const q = ref(''),
  data = ref<Row>(),
  active = ref<Row>(),
  tolerance = ref('0'),
  piece = ref(''),
  count = ref(0),
  note = ref(''),
  busy = ref(false),
  error = ref(''),
  status = ref('');
const locked = computed(() => busy.value || props.offline);
let ctrl: AbortController | undefined,
  op = '',
  body = '';
onUnmounted(() => ctrl?.abort());
function select(row: Row) {
  active.value = row;
  tolerance.value = String(row.tolerance ?? 0);
  piece.value = row.piece ?? '';
  count.value = row.units ?? 0;
  note.value = '';
  error.value = '';
}
async function load() {
  ctrl?.abort();
  active.value = data.value = undefined;
  if (props.offline) return;
  const token = (ctrl = new AbortController());
  busy.value = true;
  error.value = '';
  try {
    const r = await request(
      'metrology?q=' + encodeURIComponent(q.value.trim()),
      undefined,
      undefined,
      token.signal,
    );
    if (!token.signal.aborted) {
      data.value = r;
      if (r.rows.length) select(r.rows[0]);
    }
  } catch (e: any) {
    if (!token.signal.aborted) error.value = e.message;
  } finally {
    if (!token.signal.aborted) busy.value = false;
  }
}
async function save() {
  if (!active.value || locked.value) return;
  const input = {
    factory: data.value!.factory,
    material: active.value.code,
    revision: active.value.revision ?? 0,
    tolerance: tolerance.value.trim(),
    piece: piece.value,
    count: piece.value ? count.value : 0,
    note: note.value.trim(),
  };
  if (JSON.stringify(input) !== body) {
    op = crypto.randomUUID();
    body = JSON.stringify(input);
  }
  busy.value = true;
  error.value = status.value = '';
  try {
    const r = await request('metrology', { ...input, id: op });
    status.value = input.material + ' 计量规则已保存 · V' + r.revision;
    q.value = input.material;
    await load();
  } catch (e: any) {
    error.value = e.message;
  } finally {
    busy.value = false;
  }
}
watch(() => props.offline, load, { immediate: true });
</script>
<template>
  <section class="card padded metrology" aria-label="物料计量规则">
    <h2><Scale :size="20" /> 物料计量规则 · {{ data?.factory }}</h2>
    <p>
      称量按在产批次的每箱配方核对，默认零公差。保存后立即用于下次称量，普通整包扫码不受影响。
    </p>
    <p v-if="offline" class="warning">请联网后管理计量规则。</p>
    <p v-if="error" role="alert" class="warning fail">{{ error }}</p>
    <p role="status" v-if="status">{{ status }}</p>
    <form
      class="tools"
      @submit.prevent="
        status = '';
        load();
      "
    >
      <input
        v-model="q"
        maxlength="100"
        aria-label="筛选物料"
        placeholder="物料编码或名称"
      /><button class="btn" :disabled="locked">查询物料</button>
    </form>
    <small>最多显示 100 种物料，输入完整编码可精确定位。</small>
    <div class="layout" v-if="data">
      <div class="list">
        <p v-if="!data.rows.length">未找到物料</p>
        <button
          v-for="m in data.rows"
          :key="m.code"
          :aria-pressed="m.code === active?.code"
          :disabled="locked"
          @click="
            select(m);
            status = '';
          "
        >
          <b>{{ m.code }} · {{ m.name }}</b
          ><span>±{{ m.tolerance ?? 0 }}% · {{ m.unit }}</span>
        </button>
      </div>
      <form v-if="active" @submit.prevent="save">
        <h3>{{ active.name }} · V{{ active.revision ?? 0 }}</h3>
        <p>
          库存单位 {{ active.unit }}
          {{ active.kg ? ' · 每单位 ' + active.kg + ' kg' : '' }}
        </p>
        <label
          >配方允许偏差（±%）<input
            v-model="tolerance"
            inputmode="decimal"
            required
        /></label>
        <label
          >内装计数单位<select v-model="piece">
            <option value="">沿用档案净重或原单位</option>
            <option
              v-for="u in data.pieces"
              :key="u"
              :disabled="u === active.unit"
            >
              {{ u }}
            </option>
          </select></label
        >
        <label v-if="piece"
          >每{{ active.unit }}含多少{{ piece
          }}<input
            v-model.number="count"
            type="number"
            min="2"
            max="1000000"
            required
        /></label>
        <small
          >kg、g、mg 及 L、mL
          可同类换算。包装选择内装计数后按件换算，替代净重换算。质量与体积不能互换。</small
        >
        <p v-if="active.actor">
          上次由 {{ active.actor }} 于 {{ date(active.created) }} 设置 ·
          {{ active.note }}
        </p>
        <label
          >变更说明<input v-model="note" minlength="4" maxlength="200" required
        /></label>
        <button class="primary" :disabled="locked || note.trim().length < 4">
          保存计量规则
        </button>
      </form>
    </div>
  </section>
</template>
<style scoped>
.metrology {
  padding: 20px;
  overflow-wrap: anywhere;
}
.layout {
  display: grid;
  grid-template-columns: minmax(210px, 2fr) minmax(0, 3fr);
  gap: 24px;
  margin-top: 16px;
}
.list {
  max-height: 480px;
  overflow: auto;
}
.list button {
  width: 100%;
  display: flex;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 6px;
  padding: 14px;
  background: transparent;
  border: 0;
  border-bottom: 1px solid #dae4e8;
  color: inherit;
  text-align: left;
}
.list button[aria-pressed='true'] {
  background: #e4f2f1;
  color: #145c56;
  border-radius: 8px;
}
.layout form,
.layout label {
  display: grid;
  align-content: start;
  gap: 10px;
  margin-bottom: 10px;
}
.layout input,
.layout select {
  width: 100%;
  min-width: 0;
}
.layout form {
  min-width: 0;
}
@media (max-width: 720px) {
  .layout {
    grid-template-columns: 1fr;
    gap: 12px;
  }
  .list {
    max-height: 170px;
  }
  .metrology {
    padding: 12px;
  }
}
</style>
