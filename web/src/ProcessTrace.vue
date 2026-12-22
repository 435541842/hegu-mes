<script setup lang="ts">
import { computed } from 'vue';
import { GitBranch } from 'lucide-vue-next';
import { fmt, type Row } from './api';
import { mass } from './process';
const props = defineProps<{ steps: Row[]; totals: Row[] }>();
const emit = defineEmits<{ lookup: [code: string] }>();
const stepsWithMass = computed(() =>
  props.steps.map((s) => {
    const total = props.totals.find((r) => r.batch === s.batch);
    return { ...s, total, ...mass(total) } as Row;
  }),
);
const kg = (v: number | null) => (v == null ? '—' : fmt(v));
</script>
<template>
  <section class="process-trace">
    <h3><GitBranch :size="18" />工序追溯与损耗</h3>
    <p>按开工时间排列，点击批号查看流向。重量按整批列示，不跨工序累加。</p>
    <div class="steps">
      <article
        v-for="s in stepsWithMass"
        :key="s.batch"
        :data-process="s.batch"
      >
        <div class="spread">
          <b>{{ s.name }}</b
          ><span class="pill" :class="{ danger: s.frozen }">{{
            s.frozen ? '冻结' : s.state
          }}</span>
        </div>
        <button class="link code" @click="emit('lookup', s.batch)">
          {{ s.batch }}
        </button>
        <div class="flow">
          <small>投入</small>
          <div>
            <button
              class="link"
              v-for="input in s.inputs"
              :key="input"
              @click="emit('lookup', input)"
            >
              {{ input }}
            </button>
          </div>
        </div>
        <div class="flow">
          <small>产出</small>
          <div v-if="s.lot">
            <button class="link" @click="emit('lookup', s.lot)">
              {{ s.lot }}
            </button>
            {{ fmt(s.received) }} {{ s.unit
            }}<small>{{ s.zone }} · {{ s.expires }} 到期</small>
          </div>
          <div v-else>{{ s.qty }} 箱</div>
        </div>
        <div class="numbers">
          <div><small>投入 kg</small>{{ kg(s.total?.input_kg) }}</div>
          <div><small>产出 kg</small>{{ kg(s.total?.output_kg) }}</div>
          <div><small>投入减产出 kg</small>{{ kg(s.loss) }}</div>
          <div><small>报废 kg</small>{{ kg(s.total?.scrap_kg) }}</div>
          <div><small>散料 kg</small>{{ kg(s.total?.loose_kg) }}</div>
          <div :class="{ dangertext: s.gap != null && s.gap !== 0 }">
            <small>未解释差额 kg</small>{{ kg(s.gap) }}
          </div>
        </div>
      </article>
    </div>
    <p>
      未解释差额＝投入 − 产出 − 报废 −
      散料。缺少重量记录时显示「—」。请结合水分变化和实物复核。
    </p>
  </section>
</template>
<style scoped>
.process-trace {
  margin: 18px 0 22px;
  padding: 4px 0;
  scroll-margin-top: 76px;
  overflow-wrap: anywhere;
}
h3,
.flow {
  display: flex;
  align-items: center;
  gap: 8px;
}
h3 {
  font-size: 16px;
  margin: 0;
}
h3 svg {
  color: #098b78;
}
p,
small {
  color: #647689;
  font-size: 12px;
}
.steps {
  margin: 12px 0;
  display: grid;
  gap: 12px;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 290px), 1fr));
}
article {
  display: flex;
  flex-direction: column;
  align-items: stretch;
  padding: 15px;
  border: 1px solid #dae6eb;
  border-radius: 12px;
  font-size: 14px;
}
.spread {
  flex-wrap: wrap;
}
button.link {
  display: inline;
  overflow-wrap: anywhere;
  text-align: left;
  white-space: normal;
}
.code {
  align-self: flex-start;
  margin: 6px 0 9px;
}
.flow {
  border-top: 1px dashed var(--line);
  padding: 8px 0;
  align-items: baseline;
}
.flow > small {
  flex-shrink: 0;
}
.flow button {
  margin-right: 8px;
}
small {
  display: block;
  font-weight: 400;
}
.numbers {
  margin-top: auto;
  display: grid;
  grid-template-columns: 1fr 1fr 1.35fr;
  background: #f1f7f8;
  border-radius: 8px;
  padding: 10px;
  gap: 10px 6px;
  font-weight: 600;
  font-variant-numeric: tabular-nums;
}
.numbers small {
  font-size: 11px;
  margin-bottom: 3px;
}
</style>
