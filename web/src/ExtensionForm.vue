<script setup lang="ts">
import { computed } from "vue";
import type { Row } from "./api";
const p = defineProps<{
  spec: Row;
  values: Row;
  preview?: boolean;
  linked?: boolean;
}>();
const required = computed(() => {
  const keys = new Set<string>();
  for (const r of p.spec.rules) {
    const val = String(p.values[r.field] ?? "").trim();
    if (!val || r.effect !== "必填") continue;
    const numeric =
      p.spec.fields.find((f: Row) => f.key === r.field)?.kind === "数字";
    const equal = numeric ? Number(val) === Number(r.value) : val === r.value;
    if (
      r.op === "等于"
        ? equal
        : r.op === "不等于"
          ? !equal
          : r.op === "大于"
            ? Number(val) > Number(r.value)
            : Number(val) < Number(r.value)
    )
      keys.add(r.target);
  }
  return keys;
});
</script>
<template>
  <div class="entry-grid" :style="{ '--columns': spec.columns }">
    <label v-for="f in spec.fields" :key="f.key" :class="{ wide: f.wide }">
      <span
        >{{ f.label }} <b v-if="f.required || required.has(f.key)">*</b></span
      >
      <input
        v-if="
          linked && spec.page?.source?.copies.some((m: Row) => m.to === f.key)
        "
        readonly
        :value="values[f.key] || ''"
        placeholder="选择来源单据后自动填入"
      />
      <select v-else-if="f.kind === '单选'" v-model="values[f.key]">
        <option value="">请选择</option>
        <option v-for="o in f.options" :key="o">{{ o }}</option>
      </select>
      <textarea
        v-else-if="f.kind === '多行'"
        maxlength="1000"
        v-model="values[f.key]"
        rows="3"
        placeholder="请输入内容"
      ></textarea>
      <input
        v-else-if="f.kind === '日期'"
        type="date"
        v-model="values[f.key]"
      />
      <input
        v-else
        :inputmode="f.kind === '数字' ? 'decimal' : 'text'"
        maxlength="200"
        v-model="values[f.key]"
        :placeholder="f.kind === '数字' ? '请输入数字' : '请输入内容'"
      />
      <small v-if="f.kind === '数字' && (f.min != null || f.max != null)"
        >允许范围 {{ f.min ?? "不限" }} 至 {{ f.max ?? "不限" }}</small
      >
    </label>
  </div>
</template>
<style scoped>
.entry-grid {
  display: grid;
  gap: 16px;
  grid-template-columns: repeat(var(--columns), minmax(0, 1fr));
}
.wide {
  grid-column: 1/-1;
}
b {
  color: #cc4f30;
}
@media (max-width: 720px) {
  .entry-grid {
    grid-template-columns: 1fr;
  }
}
</style>
