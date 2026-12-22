<script setup lang="ts">
import { computed } from 'vue';
import { fmt, type Row } from './api';
const props = defineProps<{ total: Row; usage: Row[] }>();
const lines = computed(() =>
  props.usage.filter((u) => u.batch === props.total.batch),
);
const show = (v: number | null, unit = '') => (v == null ? '—' : fmt(v) + unit);
const weights = computed(() => [
  ['原料实耗', show(props.total.input_kg, ' kg')],
  ['合格品净重', show(props.total.output_kg, ' kg')],
  ['出成率', show(props.total.yield_pct, '%')],
  ['报废', show(props.total.scrap_kg, ' kg')],
  ['散料', show(props.total.loose_kg, ' kg')],
]);
</script>
<template>
  <section class="card cost">
    <div class="spread top">
      <h2>用料与出成率 · {{ total.batch }}</h2>
      <span :class="['pill', total.state === '生产中' ? 'info' : '']">{{
        total.state === '生产中' ? '生产中 · 暂计' : '已结批'
      }}</span>
    </div>
    <div class="weights">
      <div v-for="[k, v] in weights" :key="k">
        <small>{{ k }}</small
        ><strong>{{ v }}</strong>
      </div>
    </div>
    <div
      v-if="total.missing || total.output_kg == null || total.yield_pct > 100"
      class="hint"
    >
      <span v-if="total.missing"
        >缺少投料或单位净重 · {{ total.missing }}。</span
      >
      <span v-if="total.output_kg == null">配方未填写每箱净重。</span>
      <span v-if="total.yield_pct > 100"
        >出成率超过 100%，请核对单位净重、投料与报工。</span
      >
    </div>
    <div class="scroll">
      <table>
        <thead>
          <tr>
            <th>物料</th>
            <th>投料</th>
            <th>开包退回</th>
            <th>净耗</th>
            <th>标准</th>
            <th>差异</th>
            <th>包材损耗率</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="u in lines" :key="u.material">
            <td>{{ u.name }}（{{ u.unit }}）</td>
            <td>{{ fmt(u.gross) }}</td>
            <td>{{ fmt(u.returned) }}</td>
            <td>
              <b>{{ fmt(u.net) }}</b>
            </td>
            <td>{{ show(u.standard) }}</td>
            <td :class="{ dangertext: u.variance > 0 }">
              {{ u.variance > 0 ? '+' : '' }}{{ show(u.variance) }}
            </td>
            <td>{{ show(u.packaging_loss_pct, '%') }}</td>
          </tr>
        </tbody>
      </table>
    </div>
    <details>
      <summary>计算口径与缺项说明</summary>
      <p>
        出成率 = 已确认箱数 × 每箱净重 ÷ 食品原料净耗重量。净耗 = 已投数量 −
        开包退回。包材超出标准的部分除以包材净耗，未超用记
        0%。未报工或缺少标准时不计算损耗率。
      </p>
      <p>
        报废和散料按已确认的报工汇总，不重复扣料。任一已确认报工未填写该项时，汇总显示“—”。
      </p>
    </details>
  </section>
</template>
<style scoped>
.cost {
  margin: 16px 0;
  overflow: hidden;
}
.top {
  padding: 18px;
  flex-wrap: wrap;
  gap: 10px;
}
.weights {
  display: grid;
  grid-template-columns: repeat(5, 1fr);
  gap: 8px;
  padding: 0 18px 16px;
}
.weights div {
  background: #f4f7fa;
  padding: 12px;
  border-radius: 8px;
}
.weights strong {
  display: block;
  font-size: 18px;
  margin-top: 6px;
}
.weights div:nth-child(3) {
  background: #e8f8f3;
  color: #047766;
}
.hint,
details {
  font-size: 13px;
  line-height: 1.7;
  padding: 10px 18px;
  color: #63768a;
}
.hint {
  background: #fffaec;
  color: #915109;
}
summary {
  cursor: pointer;
}
@media (max-width: 760px) {
  .weights {
    grid-template-columns: repeat(2, 1fr);
  }
  .weights div:nth-child(3) {
    grid-column: 1/-1;
    grid-row: 1;
  }
  .weights strong {
    font-size: 15px;
  }
}
</style>
