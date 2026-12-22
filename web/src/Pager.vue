<script setup lang="ts">
import { ref, watch, onBeforeUnmount } from 'vue';
import { request, type Row } from './api';
const props = defineProps<{
  kind: string;
  query: string;
  tab?: string;
  zone?: string;
  offline: boolean;
  revision?: Row[];
}>();
const emit = defineEmits<{ data: [rows: Row[]] }>();
const page = ref(0),
  more = ref(false),
  pending = ref(false),
  message = ref('');
let serial = 0,
  timer = 0;
async function read(n: number, background = false) {
  const v = ++serial;
  clearTimeout(timer);
  if (props.offline) {
    message.value = '离线时无法查询全部记录';
    emit('data', []);
    return;
  }
  pending.value = true;
  if (!background) emit('data', []);
  try {
    const result = await request(
      'catalog?' +
        new URLSearchParams({
          kind: props.kind,
          q: props.query,
          zone: props.zone || '',
          tab: props.tab || '',
          page: String(n),
        }),
    );
    if (v !== serial) return;
    if (!Array.isArray(result.items)) throw Error('记录读取失败');
    emit('data', result.items);
    page.value = n;
    more.value = result.more;
    message.value = '';
  } catch (e: any) {
    if (v === serial) {
      message.value = e.message;
      emit('data', []);
    }
  } finally {
    if (v === serial) pending.value = false;
  }
}
watch(
  [
    () => props.kind,
    () => props.query,
    () => props.tab,
    () => props.zone,
    () => props.offline,
  ],
  () => {
    serial++;
    clearTimeout(timer);
    emit('data', []);
    page.value = 0;
    pending.value = true;
    timer = window.setTimeout(() => read(0), props.query ? 250 : 0);
  },
  { immediate: true },
);
watch(
  () => props.revision,
  () => {
    if (!pending.value) read(page.value, true);
  },
);
onBeforeUnmount(() => {
  serial++;
  clearTimeout(timer);
});
</script>
<template>
  <div class="paging">
    <span>{{
      message ||
      (pending ? '正在读取…' : '第 ' + (page + 1) + ' 页 · 每页 100 条')
    }}</span>
    <button class="link" @click="read(page)" :disabled="pending || offline">
      刷新本页
    </button>
    <button
      class="btn"
      @click="read(page - 1)"
      :disabled="pending || !page || offline"
    >
      上一页
    </button>
    <button
      class="btn"
      @click="read(page + 1)"
      :disabled="pending || !more || offline"
    >
      下一页
    </button>
  </div>
</template>
<style scoped>
.paging {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
  margin-block: 12px;
  color: #526779;
  font-size: 13px;
}
.paging span {
  margin-right: auto;
}
</style>
