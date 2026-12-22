<script setup lang="ts">
import { ref, computed } from 'vue';
import { request, terminal, type Row } from './api';
const props = defineProps<{ s: Row; device: string; offline: boolean }>();
const emit = defineEmits(['reload']);
const rows = computed<Row[]>(() => props.s.schedules || []);
const first = computed(() =>
  props.s.today
    ? new Date(Date.parse(props.s.today) + 172800000).toISOString().slice(0, 10)
    : '',
);
const selected = ref(''),
  am = ref('08:00'),
  pm = ref('20:00'),
  note = ref(''),
  revision = ref<number>(),
  message = ref(''),
  error = ref(''),
  busy = ref(false);
function choose(d: string) {
  selected.value = d;
  error.value = '';
  message.value = '';
  const row = rows.value.find((r) => r.effective <= d);
  am.value = row?.morning || '08:00';
  pm.value = row?.evening || '20:00';
  revision.value = row?.effective === d ? row.revision : undefined;
}
async function save() {
  if (props.offline || busy.value || !note.value.trim()) return;
  busy.value = true;
  error.value = '';
  message.value = '';
  try {
    const id = crypto.randomUUID();
    const res = await request('actions/schedule', {
      id,
      terminal,
      device: props.device,
      effective: selected.value,
      morning: am.value,
      evening: pm.value,
      note: note.value,
      revision: revision.value,
    });
    if (res.id !== id) throw Error('回执不完整');
    message.value = selected.value + ' 起执行新班次';
    selected.value = '';
    note.value = '';
    revision.value = undefined;
    emit('reload');
  } catch (e: any) {
    error.value = e.message + '，请刷新核对排班';
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <section class="card padded shifts">
    <h2>全厂班次设置</h2>
    <p>
      使用上海时间，白班开始时进入新生产日。最早可从
      {{ first }} 生效。调整白班时间时，前一夜班会延长或缩短到新白班开始。
    </p>
    <form @submit.prevent="save">
      <div class="row">
        <label
          >生效生产日<input
            type="date"
            required
            :min="first"
            :value="selected"
            @change="choose(($event.target as HTMLInputElement).value)"
        /></label>
        <label
          >白班开始<input
            type="time"
            v-model="am"
            required
            max="11:59"
            :disabled="!selected"
        /></label>
        <label
          >夜班开始<input
            type="time"
            v-model="pm"
            required
            min="12:00"
            :disabled="!selected"
        /></label>
        <label class="reason"
          >调整原因<input
            required
            maxlength="200"
            v-model="note"
            placeholder="填写排班调整原因"
        /></label>
        <button
          class="primary"
          :disabled="!selected || busy || offline || !note.trim()"
        >
          {{ revision ? '更新排班' : '新增排班' }}
        </button>
      </div>
      <p v-if="error" class="dangertext">{{ error }}</p>
      <p v-if="message" role="status">{{ message }}</p>
    </form>
    <div class="scroll">
      <table>
        <thead>
          <tr>
            <th>生效生产日</th>
            <th>白班</th>
            <th>夜班开始</th>
            <th>设置人</th>
            <th>状态</th>
            <th></th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="r in rows" :key="r.effective">
            <td>
              {{ r.effective === '1900-01-01' ? '初始排班' : r.effective }}
            </td>
            <td>{{ r.morning }} – {{ r.evening }}</td>
            <td>{{ r.evening }}</td>
            <td>{{ r.edited_by === 'system' ? '系统' : r.edited_by }}</td>
            <td>
              <span class="pill">{{
                r.effective > s.productionDay
                  ? '待生效'
                  : r === rows.find((x) => x.effective <= s.productionDay)
                    ? '当前执行'
                    : '历史排班'
              }}</span>
            </td>
            <td>
              <button
                v-if="r.effective >= first"
                class="link"
                :disabled="busy || offline"
                @click="choose(r.effective)"
              >
                修改排班
              </button>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </section>
</template>
<style scoped>
.shifts form {
  margin: 18px 0;
  background: #f5f9fb;
  padding: 16px;
  border-radius: 10px;
}
.shifts .row {
  align-items: end;
  gap: 12px;
}
.shifts label {
  color: #54687a;
  font-size: 13px;
}
.shifts input {
  display: block;
  margin-top: 6px;
  width: 100%;
}
.reason {
  flex: 1;
  min-width: 150px;
}
.shifts [role='status'] {
  color: var(--green);
}
</style>
