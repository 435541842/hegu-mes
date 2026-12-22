<script setup lang="ts">
import { ref, computed, watch } from 'vue';
import { request, terminal, date, type Row } from './api';
const props = defineProps<{
  session: Row;
  device: string;
  clock?: string;
  offline: boolean;
}>();
const emit = defineEmits(['go']);
const all = ref<Row[]>([]),
  category = ref('全部类型'),
  filter = ref('全部'),
  error = ref(''),
  busy = ref(false),
  stale = ref(true);
const editing = ref<Row>(),
  note = ref('');
const list = computed(() =>
  all.value.filter(
    (i) =>
      (category.value === '全部类型' || i.category === category.value) &&
      (filter.value === '全部' ||
        (filter.value === '待认领' && !i.owner) ||
        (filter.value === '我负责' && i.owner === props.session.user) ||
        (filter.value === '紧急' && i.severity === 1)),
  ),
);
let sequence = 0;
async function load() {
  const n = ++sequence;
  if (props.offline) {
    stale.value = true;
    return;
  }
  try {
    const items = await request('incidents');
    if (n === sequence) {
      all.value = items;
      stale.value = false;
    }
  } catch {
    if (n === sequence) stale.value = true;
  }
}
watch(() => [props.clock, props.offline], load, { immediate: true });
const senior = computed(
  () =>
    ['admin', 'leader'].includes(props.session.roleKey) ||
    props.session.grants?.some(
      (r: Row) =>
        r.template === 'leader' && r.actions.includes('incidentClaim'),
    ),
);
function permitted(i: Row) {
  const scope: Record<string, string[]> = {
    qc: ['质检', '物料', '召回'],
    operator: ['打印', '离线', '设备'],
    warehouse: ['物料', '盘点'],
  };
  if (props.session.can) {
    const action =
      i.owner === props.session.user ? 'incidentNote' : 'incidentClaim';
    return (
      props.session.can(action) &&
      props.session.grants.some(
        (r: Row) =>
          r.actions.includes(action) &&
          (r.template === 'leader' || scope[r.template]?.includes(i.category)),
      )
    );
  }
  return (
    props.session.onsite &&
    (senior.value || scope[props.session.roleKey]?.includes(i.category))
  );
}
async function update(i: Row) {
  if (busy.value || props.offline || stale.value) return;
  busy.value = true;
  error.value = '';
  try {
    await request(
      'actions/' +
        (i.owner === props.session.user ? 'incidentNote' : 'incidentClaim'),
      {
        id: crypto.randomUUID(),
        device: props.device,
        terminal,
        key: i.key,
        revision: i.revision,
        note: note.value,
      },
    );
    editing.value = undefined;
  } catch (e: any) {
    error.value = e.message;
  } finally {
    await load();
    busy.value = false;
  }
}
</script>
<template>
  <section class="incidents">
    <div class="spread">
      <h2>异常处置中心</h2>
      <button class="btn" @click="emit('go', 'home')">返回总览</button>
    </div>
    <p>完成对应业务后自动移出。认领和跟进不改变库存、授权或放行状态。</p>
    <div class="tools">
      <select v-model="category" aria-label="异常类型">
        <option
          v-for="v in [
            '全部类型',
            '设备',
            '离线',
            '质检',
            '召回',
            '物料',
            '盘点',
            '打印',
          ]"
        >
          {{ v }}
        </option>
      </select>
      <button
        v-for="v in ['全部', '紧急', '待认领', '我负责']"
        :class="filter === v ? 'primary' : 'btn'"
        @click="filter = v"
      >
        {{ v }}
      </button>
      <b>{{ list.length }} 项</b>
    </div>
    <p v-if="stale" class="warning">
      异常清单尚未更新，请联网核对。<button class="link" @click="load">
        刷新
      </button>
    </p>
    <p v-if="error" role="alert" class="warning">{{ error }}</p>
    <article v-for="i in list" :key="i.key" class="card">
      <div>
        <span :class="['pill', i.severity === 1 ? 'danger' : 'warn']"
          >{{ i.severity === 1 ? '紧急' : '关注' }} · {{ i.category }}</span
        >
        <strong>{{ i.title }}</strong>
        <p>{{ i.code }} · {{ i.detail }}</p>
        <small
          >{{ i.owner ? i.owner + ' · ' + date(i.updated) : '待认领' }}
          {{ i.note }}</small
        >
      </div>
      <div class="tools">
        <template v-if="permitted(i)">
          <button
            v-if="!i.owner"
            class="btn"
            :disabled="busy || stale"
            @click="update(i)"
          >
            认领
          </button>
          <button
            v-else-if="i.owner === session.user || senior"
            class="btn"
            :disabled="busy || stale"
            @click="
              editing = i;
              note = '';
              error = '';
            "
          >
            {{ i.owner === session.user ? '跟进' : '接管' }}
          </button>
        </template>
        <button
          class="link"
          @click="emit('go', i.page, i.page === 'config' ? '' : i.code)"
        >
          前往处理 →
        </button>
      </div>
      <form v-if="editing?.key === i.key" @submit.prevent="update(editing!)">
        <input
          required
          maxlength="200"
          v-model.trim="note"
          :placeholder="
            editing?.owner === session.user ? '填写最新进度' : '填写接管原因'
          "
        />
        <button class="primary" :disabled="busy || stale">记录</button
        ><button type="button" class="btn" @click="editing = undefined">
          取消
        </button>
      </form>
    </article>
    <p class="empty" v-if="!stale && !list.length">当前筛选下暂无异常</p>
  </section>
</template>
<style scoped>
.incidents {
  font-size: 14px;
}
article {
  display: flex;
  justify-content: space-between;
  flex-wrap: wrap;
  align-items: center;
  gap: 14px;
  padding: 18px;
  margin-top: 12px;
  overflow-wrap: anywhere;
}
article > div {
  min-width: 0;
}
p {
  color: #536884;
  line-height: 1.6;
  margin: 10px 0;
}
.tools,
form {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  align-items: center;
}
form {
  width: 100%;
}
input {
  flex: 1;
  min-width: 135px;
}
select {
  width: auto;
}
</style>
