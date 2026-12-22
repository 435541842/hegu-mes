<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { request, terminal, fmt, date, type Row } from './api';
const props = defineProps<{
  lines: Row[];
  data: Row;
  target?: Row;
  device: string;
  paired?: Row;
  session: Row;
  writable: boolean;
}>();
const emit = defineEmits(['day', 'saved']);
const initial = props.target?.day === props.data.day ? props.target : undefined;
const line = ref<number>(initial?.line || props.paired?.line || 1),
  shift = ref(initial?.shift || props.data.shift),
  note = ref(''),
  busy = ref(false),
  error = ref('');
const current = computed(() => props.lines.find((l) => l.id === line.value));
const slot = computed(() =>
  props.data.slots.find(
    (x: Row) => x.line === line.value && x.shift === shift.value,
  ),
);
const records = computed<Row[]>(() =>
  props.data.handoffs.filter((x: Row) => x.day === props.data.day),
);
const pending = computed<Row[]>(() =>
  props.data.handoffs.filter((x: Row) => !x.accepted_by),
);
const record = computed(() =>
  records.value.find((x) => x.line === line.value && x.shift === shift.value),
);
const allowed = computed(
  () =>
    props.writable &&
    (!props.paired || props.paired.line === line.value) &&
    (props.session.can
      ? props.session.can(record.value ? 'shiftAccept' : 'shiftSubmit')
      : ['admin', 'leader', 'operator'].includes(props.session.roleKey)),
);
const recent = computed(() => {
  const shifts =
    ((Date.parse(props.data.current) - Date.parse(props.data.day)) / 86400000) *
      2 +
    Number(props.data.shift === '夜班') -
    Number(shift.value === '夜班');
  return shifts === 0 || shifts === 1;
});
const snapshot = computed(() => ({
  confirmed: slot.value.confirmed,
  pending: slot.value.pending,
  batch: current.value?.batch,
  grants: current.value?.grants,
}));
function select(r: Row) {
  if (busy.value) return;
  if (r.day !== props.data.day) {
    emit('day', r);
    return;
  }
  line.value = r.line;
  shift.value = r.shift;
}
watch(
  [line, shift, () => props.data.day, () => record.value?.submitted_at],
  () => {
    note.value = '';
    error.value = '';
  },
);
async function save() {
  if (!note.value.trim() || !allowed.value || busy.value) return;
  const receive = !!record.value;
  const payload = {
    id: crypto.randomUUID(),
    device: props.device,
    terminal,
    line: line.value,
    day: props.data.day,
    shift: shift.value,
    note: note.value.trim(),
    ...(receive ? {} : { snapshot: snapshot.value }),
  };
  busy.value = true;
  error.value = '';
  try {
    const result = await request(
      'actions/' + (receive ? 'shiftAccept' : 'shiftSubmit'),
      payload,
    );
    if (result.id !== payload.id || !result.ok) throw Error('回执不完整');
    note.value = '';
    emit('saved', receive ? '已确认接班' : '交班已登记，等待接班人核对');
  } catch (e: any) {
    error.value = e.message + ' · 请刷新核对交接记录';
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <section class="card padded" v-if="pending.length">
    <h2>待接班 · {{ pending.length }}</h2>
    <div class="row pending">
      <button
        class="btn"
        :disabled="busy"
        v-for="r in pending"
        @click="select(r)"
      >
        {{ r.day }} · {{ r.line }} 号线 {{ r.shift }}
      </button>
    </div>
  </section>
  <section class="card padded" v-if="current && slot">
    <div class="spread choices">
      <div class="row">
        <select v-model="line" :disabled="busy" aria-label="交接产线">
          <option v-for="l in lines" :value="l.id">{{ l.name }}</option>
        </select>
        <div class="switch">
          <button
            v-for="s in ['白班', '夜班']"
            :class="{ active: shift === s }"
            :disabled="busy"
            @click="shift = s"
          >
            {{ s }}
          </button>
        </div>
      </div>
      <span class="pill" :class="{ warn: !record?.accepted_by }">{{
        record ? (record.accepted_by ? '已接班' : '待接班') : '未交班'
      }}</span>
    </div>
    <div class="summary">
      <div>
        <small>班次已确认</small><b>{{ fmt(slot.confirmed) }} 箱</b>
      </div>
      <div>
        <small>待确认</small><b>{{ fmt(slot.pending) }} 箱</b>
      </div>
      <div>
        <small>当前在产批次</small><b>{{ current.batch || '无' }}</b>
      </div>
      <div>
        <small>当前未交账授权</small><b>{{ current.grants }} 笔</b>
      </div>
    </div>
    <div class="warning" v-if="current.alerts.length">
      现场提醒 · {{ current.alerts.join(' / ') }}
    </div>
    <div v-if="record" class="receipt">
      <b
        >交班 · {{ record.submitted_name }}（{{ record.submitted_by }}） ·
        {{ date(record.submitted_at) }}</b
      >
      <p>
        交班时已确认 {{ fmt(record.snapshot.confirmed) }} 箱，待确认
        {{ fmt(record.snapshot.pending) }} 箱，在产批次
        {{ record.snapshot.batch || '无' }}，未交账授权
        {{ record.snapshot.grants }} 笔。
      </p>
      <div>{{ record.summary }}</div>
      <div
        class="warning"
        v-if="
          slot.confirmed !== record.snapshot.confirmed ||
          slot.pending !== record.snapshot.pending
        "
      >
        交班后报工有变化，请核对流水及离线补传记录。
      </div>
      <template v-if="record.accepted_by"
        ><hr />
        <b
          >接班 · {{ record.accepted_name }}（{{ record.accepted_by }}） ·
          {{ date(record.accepted_at) }}</b
        >
        <div>{{ record.receipt }}</div></template
      >
    </div>
    <template v-if="!record?.accepted_by">
      <p v-if="!allowed">
        请由管理员、生产主管或线长在厂内使用对应产线的联网终端交接。
      </p>
      <p v-else-if="record?.submitted_by === session.user">
        请由另一账号核对接班。
      </p>
      <p v-else-if="!record && !recent">可登记当班和上一班的交班记录。</p>
      <form v-else @submit.prevent="save">
        <label
          >{{ record ? '接班核对意见' : '交班事项'
          }}<textarea
            v-model="note"
            required
            maxlength="200"
            :disabled="busy"
            placeholder="记录物料结余、设备状态、异常及待办事项"
          ></textarea>
        </label>
        <div class="spread choices">
          <p>交接班保留当时数据，未交账授权和质量异常需单独处理。</p>
          <button class="primary" :disabled="busy || !note.trim()">
            {{ record ? '确认接班' : '登记交班' }}
          </button>
        </div>
      </form></template
    >
    <p v-if="error" class="dangertext">{{ error }}</p>
  </section>
  <section class="card">
    <div class="cardhead"><h2>当日交接记录</h2></div>
    <div class="scroll">
      <table>
        <thead>
          <tr>
            <th>产线</th>
            <th>班次</th>
            <th>交班人</th>
            <th>交班时间</th>
            <th>接班人</th>
            <th>接班时间</th>
            <th></th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="r in records">
            <td>{{ r.line }} 号线</td>
            <td>{{ r.shift }}</td>
            <td>{{ r.submitted_name }}</td>
            <td>{{ date(r.submitted_at) }}</td>
            <td>{{ r.accepted_name || '待接班' }}</td>
            <td>{{ date(r.accepted_at) }}</td>
            <td><button class="link" @click="select(r)">查看记录</button></td>
          </tr>
        </tbody>
      </table>
    </div>
    <p v-if="!records.length" class="empty">该生产日还没有交接记录</p>
  </section>
</template>
<style scoped>
.summary {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: 10px;
  margin: 18px 0;
}
.summary div,
.receipt {
  padding: 15px;
  background: #f3f7fa;
  border-radius: 9px;
  overflow-wrap: anywhere;
}
.summary b {
  display: block;
  font-size: 18px;
}
.pending,
form,
.receipt div {
  margin-top: 12px;
}
.choices {
  flex-wrap: wrap;
}
textarea {
  display: block;
  font: inherit;
  color: inherit;
  border: 1px solid var(--line);
  border-radius: 8px;
  padding: 12px;
  width: 100%;
  min-height: 86px;
  margin: 8px 0;
  resize: vertical;
}
hr {
  border: 0;
  border-top: 1px solid var(--line);
  margin: 16px 0;
}
@media (max-width: 760px) {
  .summary {
    grid-template-columns: 1fr 1fr;
  }
}
</style>
