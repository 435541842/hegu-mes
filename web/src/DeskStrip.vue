<script setup lang="ts">
import { computed } from 'vue';
import { ChartColumn, Bookmark, SlidersHorizontal } from 'lucide-vue-next';
import type { Row } from './api';
const p = defineProps<{
  desk?: Row;
  menus: Row[];
  quick: Record<string, string>;
}>();
const emit = defineEmits(['studio', 'go', 'create']);
const links = computed(() =>
  (p.desk?.layout?.links || [])
    .map((key: string) => p.menus.find((x) => x.k === key))
    .filter(Boolean),
);
const place = (key: string) => p.desk?.layout?.widgets.indexOf(key) ?? -1;
</script>
<template>
  <div
    class="desk-strip card"
    v-if="
      desk?.layout &&
      desk.layout.widgets.every((k: string) =>
        k === 'links' ? !links.length : k === 'views' && !desk?.views.length,
      )
    "
  >
    <b>尚无可显示的快捷操作或查询方案</b>
    <button @click="emit('studio', 'layout')">调整首页布局</button>
  </div>
  <div
    class="desk-strip card"
    v-if="place('links') >= 0 && links.length"
    :style="{ order: place('links') }"
  >
    <b>快捷操作</b>
    <button v-if="desk?.kinds?.length" @click="emit('studio','analytics')"><ChartColumn :size="15"/>自定义报表</button>
    <span v-for="m in links" :key="m.k" class="quick-group">
      <button :aria-label="'快捷进入' + m.name" @click="emit('go', m.k)">
        <component :is="m.icon" :size="15" />{{ m.name }}
      </button>
      <button
        v-if="quick[m.k]"
        class="plus"
        :aria-label="'快捷' + quick[m.k]"
        :title="quick[m.k]"
        @click="emit('create', m.k)"
      >
        ＋
      </button>
    </span>
    <button
      class="adjust"
      aria-label="调整首页布局"
      @click="emit('studio', 'layout')"
    >
      <SlidersHorizontal :size="15" />调整布局
    </button>
  </div>
  <div
    class="desk-strip card"
    v-if="place('views') >= 0 && desk?.views.length"
    :style="{ order: place('views') }"
  >
    <b>我的查询</b>
    <button
      v-for="v in desk.views"
      :key="v.name"
      :aria-label="'打开方案' + v.name"
      @click="emit('studio', 'query', v.name)"
    >
      <Bookmark :size="14" />{{ v.name }}
    </button>
  </div>
</template>
<style scoped>
.quick-group {
  display: inline-flex;
  align-items: stretch;
}
.quick-group:has(.plus) button:first-child {
  border-radius: 8px 0 0 8px;
}
.desk-strip .quick-group .plus {
  border-left: 1px solid #d6e4ea;
  border-radius: 0 8px 8px 0;
  color: #007468;
  font-weight: 600;
  padding: 6px 9px;
}
@media (max-width: 650px) {
  .quick-group {
    flex: auto;
  }
}

.desk-strip {
  padding: 10px 16px;
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 6px 9px;
}
.desk-strip b {
  font-size: 13px;
  margin-right: 8px;
  color: #3b536a;
}
.desk-strip button {
  border: 0;
  border-radius: 8px;
  background: #f1f6fa;
  color: #224666;
  padding: 8px 11px;
  font-size: 13px;
  display: flex;
  align-items: center;
  gap: 6px;
  overflow-wrap: anywhere;
  max-width: 100%;
}
.desk-strip button:hover {
  background: #def4ef;
  color: #007d6e;
}
.desk-strip .adjust {
  margin-left: auto;
  background: transparent;
  color: #00776a;
}
@media (max-width: 650px) {
  .desk-strip {
    padding: 10px;
    gap: 6px;
  }
  .desk-strip button {
    min-height: 40px;
    flex: auto;
    justify-content: center;
  }
  .desk-strip b {
    width: 100%;
  }
}
</style>
