<script setup lang="ts">
import { computed } from 'vue';
import type { Row } from './api';
const props = defineProps<{ row: Row }>();
const points = computed<number[]>(() => props.row.points);
const lines = computed(() =>
  props.row.band
    ? [props.row.band.upper, props.row.band.center, props.row.band.lower]
    : [],
);
const lo = computed(() => Math.min(...points.value, ...lines.value));
const hi = computed(() => Math.max(...points.value, ...lines.value));
function x(i: number) {
  return 14 + (572 * i) / Math.max(1, points.value.length - 1);
}
function y(v: number) {
  return hi.value === lo.value
    ? 70
    : 125 - (110 * (v - lo.value)) / (hi.value - lo.value);
}
const num = (n: number) => Number(n.toFixed(4));
</script>
<template>
  <div class="spreadline">
    <h2>{{ row.test.name }} · {{ row.test.unit }}</h2>
    <strong :class="{ warn: row.band?.signal }">{{
      !row.band
        ? '积累基线中'
        : row.band.signal
          ? '最新点超出控制限'
          : '最新点在控制限内'
    }}</strong>
  </div>
  <p>
    {{ row.stage }} · {{ row.item }} · V{{ row.version }} · 规格
    {{ row.test.low }} ~ {{ row.test.high }} · 最近
    {{ points.length }} 次检验均值
  </p>
  <svg
    viewBox="0 0 600 140"
    role="img"
    :aria-label="row.test.name + ' 过程控制图'"
  >
    <line
      v-for="(v, i) in lines"
      :key="i"
      x1="8"
      x2="592"
      :y1="y(v)"
      :y2="y(v)"
      :stroke="i === 1 ? '#67979a' : '#cf8853'"
      stroke-dasharray="5 4"
    />
    <polyline
      stroke="#087f74"
      stroke-width="2"
      fill="none"
      :points="points.map((v, i) => x(i) + ',' + y(v)).join(' ')"
    />
    <circle
      v-for="(v, i) in points"
      :key="i"
      :cx="x(i)"
      :cy="y(v)"
      r="4"
      :fill="
        i === points.length - 1 && row.band?.signal ? '#cb541e' : '#087f74'
      "
    >
      <title>{{ row.targets[i] }} · {{ num(v) }}</title>
    </circle>
  </svg>
  <div class="inlineops">
    <b>最新 {{ num(points[points.length - 1]) }}</b
    ><template v-if="row.band"
      ><span>中心 {{ num(row.band.center) }}</span
      ><span>下控限 {{ num(row.band.lower) }}</span
      ><span>上控限 {{ num(row.band.upper) }}</span></template
    >
  </div>
  <details>
    <summary>各次抽样均值</summary>
    <p v-for="(v, i) in points" :key="i">
      {{ i + 1 }} · {{ row.targets[i] }} · {{ num(v) }} {{ row.test.unit }}
    </p>
  </details>
</template>
<style scoped>
svg {
  width: 100%;
  max-height: 230px;
  background: #f4f8fa;
  border-radius: 10px;
  margin: 12px 0;
}
details {
  margin-top: 12px;
}
summary {
  color: #067667;
  cursor: pointer;
}
h2 {
  font-size: 17px;
  margin: 0;
}
p {
  color: #607188;
  font-size: 13px;
}
strong {
  color: #087f74;
}
.warn {
  color: #b55523;
}
.spreadline,
.inlineops {
  display: flex;
  gap: 10px;
  flex-wrap: wrap;
  justify-content: space-between;
}
</style>
