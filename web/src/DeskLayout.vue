<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { ArrowUp, ArrowDown, Check } from 'lucide-vue-next';
import type { Row } from './api';
const p = defineProps<{ desk: Row; menus: Row[]; all: Row[]; busy: boolean }>();
const emit = defineEmits(['save']);
const target = ref('self'),
  widgets = ref<string[]>([]),
  links = ref<string[]>([]);
const labels: Record<string, string> = {
  links: '快捷操作',
  views: '我的查询',
  metrics: '生产指标',
  charts: '产线对比与工单状态',
  progress: '生产进度与待办',
  lines: '授权产线进度',
};
const personal = computed(() => target.value === 'self');
const selected = computed(() =>
  personal.value
    ? p.desk
    : p.desk.posts.find((x: Row) => x.id === target.value),
);
const available = computed(() =>
  (personal.value ? p.desk.post : target.value).startsWith('post:')
    ? ['links', 'views', 'lines']
    : ['links', 'views', 'metrics', 'charts', 'progress'],
);
const choices = computed(() =>
  (personal.value
    ? p.menus
    : p.all.filter((m) => selected.value?.menus.includes(m.k))
  ).filter((m) => m.k !== 'home'),
);
const names = computed(() => new Map(choices.value.map((m) => [m.k, m.name])));
function reset() {
  const l = selected.value?.layout;
  widgets.value = [...(l?.widgets || available.value)];
  links.value = (
    l?.links || ['orders', 'feed', 'reports', 'stock', 'qc', 'purchase']
  ).filter((k: string) => names.value.has(k));
}
watch([target, () => p.desk], reset, { immediate: true });
function toggle(arr: string[], k: string) {
  const i = arr.indexOf(k);
  if (i < 0) arr.push(k);
  else arr.splice(i, 1);
}
function move(arr: string[], i: number, n: number) {
  arr.splice(i + n, 0, ...arr.splice(i, 1));
}
function save(clear = false) {
  if (
    clear &&
    !personal.value &&
    !confirm('确认清除该岗位默认布局？已有个人布局将保留。')
  )
    return;
  emit('save', {
    target: target.value,
    revision: selected.value.revision,
    layout: clear ? null : { widgets: widgets.value, links: links.value },
    views: personal.value ? p.desk.views : [],
  });
}
</script>
<template>
  <section class="layout-edit">
    <div class="scope-line">
      <label
        >配置对象<select v-model="target" :disabled="busy">
          <option value="self">我的工作台</option>
          <option v-for="s in desk.posts" :key="s.id" :value="s.id">
            {{ s.id.startsWith('post:') ? '自定义岗位' : '内置岗位' }} ·
            {{ s.name }}
          </option>
        </select></label
      >
      <p>
        {{
          personal
            ? desk.personal
              ? '正在使用个人布局'
              : desk.inherited
                ? '正在使用岗位默认布局'
                : '正在使用系统默认布局'
            : '默认布局仅影响未自定义首页的账号，快捷入口按实际权限显示。'
        }}
      </p>
    </div>
    <div class="layout-grid">
      <section>
        <h3>首页组件</h3>
        <small>上下移动调整显示顺序，至少保留一项。</small>
        <div
          v-for="(k, i) in [
            ...widgets,
            ...available.filter((x) => !widgets.includes(x)),
          ]"
          :key="k"
          class="widget-row"
        >
          <label
            ><input
              type="checkbox"
              :checked="widgets.includes(k)"
              @change="toggle(widgets, k)"
            />{{ labels[k] }}</label
          >
          <template v-if="widgets.includes(k)">
            <button
              class="plain"
              :aria-label="'上移' + labels[k]"
              :disabled="!i"
              @click="move(widgets, i, -1)"
            >
              <ArrowUp :size="16" />
            </button>
            <button
              class="plain"
              :aria-label="'下移' + labels[k]"
              :disabled="i === widgets.length - 1"
              @click="move(widgets, i, 1)"
            >
              <ArrowDown :size="16" />
            </button>
          </template>
        </div>
        <p>查询方案只属于本人。没有保存方案时，首页自动隐藏该区域。</p>
      </section>
      <section>
        <h3>快捷操作 · {{ links.length }} / 8</h3>
        <small>按选择顺序排列。再次点击移除，重新选择可排到末尾。</small>
        <div class="actions-grid">
          <button
            v-for="m in choices"
            :key="m.k"
            :disabled="links.length >= 8 && !links.includes(m.k)"
            :aria-pressed="links.includes(m.k)"
            @click="toggle(links, m.k)"
          >
            <span v-if="links.includes(m.k)">{{ links.indexOf(m.k) + 1 }}</span
            ><component v-else :is="m.icon" :size="14" />{{ m.name }}
          </button>
        </div>
      </section>
    </div>
    <div class="save-row">
      <button class="btn" :disabled="busy" @click="save(true)">
        {{ personal ? '恢复跟随岗位' : '清除岗位默认' }}
      </button>
      <button
        class="primary"
        :disabled="busy || !widgets.length"
        @click="save(false)"
      >
        <Check :size="16" />{{ personal ? '保存个人布局' : '保存岗位默认' }}
      </button>
    </div>
  </section>
</template>
<style scoped>
.layout-edit {
  padding: 20px;
  overflow: auto;
}
.scope-line,
.save-row,
.widget-row,
.widget-row label,
.actions-grid button {
  display: flex;
  align-items: center;
  gap: 8px;
}
.scope-line {
  flex-wrap: wrap;
  gap: 12px;
  background: #f1f6fa;
  padding: 12px;
  border-radius: 10px;
}
.scope-line select {
  margin-left: 8px;
  max-width: 65vw;
}
.layout-edit h3 {
  font-size: 16px;
  margin: 0 0 6px;
}
.layout-edit p,
.layout-edit small {
  font-size: 13px;
  color: #5c7388;
  line-height: 1.6;
}
.layout-grid {
  display: grid;
  grid-template-columns: 2fr 3fr;
  gap: 24px;
  margin: 24px 0;
}
.widget-row {
  border-bottom: 1px solid #e7edf3;
  min-height: 52px;
}
.widget-row label {
  flex: 1;
  cursor: pointer;
}
.widget-row input {
  accent-color: #007e70;
}
.widget-row button {
  height: 34px;
  width: 32px;
}
.actions-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(125px, 1fr));
  gap: 7px;
  margin-top: 12px;
  max-height: 320px;
  overflow: auto;
}
.actions-grid button {
  border: 1px solid #dce5ef;
  border-radius: 8px;
  padding: 10px;
  background: white;
  font-size: 13px;
  color: #294861;
}
.actions-grid button[aria-pressed='true'] {
  background: #e2f7f1;
  border-color: #87cebf;
  color: #00695d;
}
.actions-grid span {
  font-weight: 700;
  min-width: 14px;
}
.save-row {
  justify-content: flex-end;
  border-top: 1px solid #e2eaf2;
  padding-top: 16px;
  flex-wrap: wrap;
}
@media (max-width: 700px) {
  .layout-grid {
    grid-template-columns: 1fr;
  }
  .layout-edit {
    padding: 12px;
  }
  .actions-grid {
    max-height: none;
  }
}
</style>
