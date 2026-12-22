<script setup lang="ts">
import { ref, watch } from "vue";
import { firstPage, type HistoryPage } from "./workspaceRefresh";
const props = defineProps<{
  page: HistoryPage;
  info: { next?: string; count: number };
  disabled: boolean;
}>();
const emit = defineEmits<{ change: [page: HistoryPage] }>();
const search = ref(props.page.search),
  status = ref(props.page.status);
watch(
  () => props.page,
  (p) => {
    search.value = p.search;
    status.value = p.status;
  },
);
function move(next: boolean) {
  const { anchors } = props.page;
  if (next && !props.info.next) return;
  emit("change", {
    ...props.page,
    anchors: next ? [...anchors, props.info.next!] : anchors.slice(0, -1),
  });
}
</script>
<template>
  <form
    class="batch-history"
    aria-label="历史批次分页"
    @submit.prevent="
      emit('change', { search: search.trim(), status, anchors: [] })
    "
  >
    <div>
      <strong>历史批次</strong><small>在产、异常与未交账批次常驻</small>
    </div>
    <input
      aria-label="历史批号或工单"
      v-model="search"
      maxlength="100"
      placeholder="按批号或工单查找"
    />
    <select aria-label="历史批次状态" v-model="status">
      <option value="">全部状态</option>
      <option>已结批</option>
      <option>待放行</option>
      <option>已放行</option>
    </select>
    <button class="btn" :disabled="disabled">查历史</button>
    <button
      v-if="page.search || page.status || page.anchors.length"
      class="link"
      type="button"
      :disabled="disabled"
      @click="emit('change', firstPage())"
    >
      重置
    </button>
    <div class="pages">
      <button
        type="button"
        class="btn"
        :disabled="disabled || !page.anchors.length"
        @click="move(false)"
      >
        上一页
      </button>
      <span aria-live="polite"
        >第 {{ page.anchors.length + 1 }} 页 · {{ info.count }} 批</span
      >
      <button
        type="button"
        class="btn"
        :disabled="disabled || !info.next"
        @click="move(true)"
      >
        下一页
      </button>
    </div>
  </form>
</template>
<style scoped>
.batch-history,
.pages {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}
.batch-history {
  padding: 12px 16px;
  margin: 0 0 14px;
  border: 1px solid #dce5ea;
  border-radius: 12px;
  background: white;
  font-size: 14px;
}
.batch-history small {
  display: block;
  color: #536777;
  margin-top: 3px;
}
.batch-history input {
  width: 190px;
  max-width: 100%;
  flex: 1 1 160px;
  min-width: 0;
}
.batch-history select {
  width: auto;
}
.pages {
  margin-left: auto;
  font-size: 13px;
  color: #476174;
}
@media (max-width: 600px) {
  .pages {
    width: 100%;
    justify-content: space-between;
    gap: 4px;
  }
  .batch-history {
    padding: 10px;
    gap: 8px;
  }
  .batch-history > div:first-child {
    width: 100%;
  }
  .batch-history small {
    display: inline;
    margin-left: 10px;
  }
  .batch-history button {
    padding-inline: 8px;
  }
}
</style>
