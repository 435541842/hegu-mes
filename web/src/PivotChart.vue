<script setup lang="ts">
import { computed } from 'vue';
import { fmt } from './api';
const p = defineProps<{
  rows: string[];
  cols: string[];
  matrix: (number | null)[][];
  unit: string;
  chart: string;
}>();
const palette = [
  '#0a9483',
  '#3776c6',
  '#eba04b',
  '#8669cb',
  '#e26468',
  '#48afcc',
  '#789449',
  '#99537e',
];
const peak = computed(() => Math.max(1, ...p.matrix.flat().map((v) => v ?? 0)));
const stride = computed(() =>
  Math.max(
    72,
    p.cols.length * 14 + 18,
    (p.rows.length < 5 ? 320 : 560) / p.rows.length,
  ),
);
const width = computed(() => stride.value * p.rows.length + 86);
const x = (i: number) => 70 + (i + 0.5) * stride.value;
const y = (v: number) => 162 - (144 * v) / peak.value;
const bar = computed(() => Math.min(38, (stride.value - 20) / p.cols.length));
const points = computed(() =>
  p.cols.map((c, j) =>
    p.rows.flatMap((r, i) => {
      const v = p.matrix[i][j];
      return v == null
        ? []
        : [
            {
              i,
              v,
              title: [r, c, fmt(v) + p.unit].filter(Boolean).join(' · '),
            },
          ];
    }),
  ),
);
</script>
<template>
  <div v-if="cols.length > 8 || rows.length > 80" class="hint">
    图表最多显示 80 行、8 个系列，请使用下方完整交叉表或缩小范围。
  </div>
  <template v-else>
    <div class="legend">
      <span v-for="(c, j) in cols"
        ><i :style="{ background: palette[j] }" />{{ c || unit }}</span
      >
    </div>
    <div class="plot">
      <svg
        :viewBox="'0 0 ' + width + ' 202'"
        :style="{
          minWidth:
            Math.min(
              width,
              rows.length * Math.max(62, cols.length * 14 + 18) + 86,
            ) + 'px',
        }"
        role="img"
        :aria-label="chart === 'bar' ? '分组柱状图' : '趋势折线图'"
      >
        <g v-for="t in [0, 1, 2, 3, 4]">
          <line
            x1="70"
            :x2="width - 12"
            :y1="162 - t * 36"
            :y2="162 - t * 36"
            stroke="#dce6ef"
            stroke-dasharray="4 3"
          />
          <text x="61" :y="166 - t * 36" text-anchor="end">
            {{ fmt((peak * t) / 4) }}
          </text>
        </g>
        <g v-for="(series, j) in points" :fill="palette[j]">
          <polyline
            v-if="chart === 'line'"
            :points="series.map((v) => x(v.i) + ',' + y(v.v)).join(' ')"
            :stroke="palette[j]"
            stroke-width="2.5"
            fill="none"
          />
          <g v-for="v in series">
            <rect
              v-if="chart === 'bar'"
              :x="x(v.i) + bar * (j - cols.length / 2) + 1"
              :y="y(v.v)"
              :width="bar - 2"
              :height="162 - y(v.v)"
              rx="3"
            >
              <title>{{ v.title }}</title>
            </rect>
            <circle v-else :cx="x(v.i)" :cy="y(v.v)" r="4" stroke="white">
              <title>{{ v.title }}</title>
            </circle>
          </g>
        </g>
        <text v-for="(r, i) in rows" :x="x(i)" y="186" text-anchor="middle">
          {{ r.length > 9 ? r.slice(0, 8) + '…' : r }}
          <title>{{ r }}</title>
        </text>
      </svg>
    </div></template
  >
</template>
<style scoped>
.plot {
  overflow: auto;
}
svg {
  display: block;
  width: 100%;
  font-size: 11px;
  fill: #516b83;
}
.legend {
  display: flex;
  gap: 14px;
  flex-wrap: wrap;
  justify-content: center;
  font-size: 12px;
  color: #425c72;
}
i {
  display: inline-block;
  width: 9px;
  height: 9px;
  border-radius: 3px;
  margin-right: 6px;
}
.hint {
  font-size: 13px;
  color: #79592c;
}
</style>
