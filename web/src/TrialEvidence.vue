<script setup lang="ts">
import { date, type Row } from './api';
defineProps<{ trial: Row; demo: boolean }>();
</script>

<template>
  <section class="trial" aria-label="单线试运行记录">
    <div class="heading">
      <strong>单线试运行记录</strong>
      <span :class="{ ok: trial.eligible }">{{
        trial.eligible
          ? '批次核对通过'
          : demo
            ? '演练 · 未完成实产核对'
            : '等待完成批次'
      }}</span>
    </div>
    <p>试点签核 #{{ trial.pilot }} · {{ date(trial.since) }} 起</p>
    <template v-if="trial.batch">
      <p>
        {{ trial.batch.wo }} / {{ trial.batch.code }} ·
        {{ trial.batch.product }} · {{ trial.batch.state }}
      </p>
      <dl>
        <div>
          <dt>投料笔数</dt>
          <dd>{{ trial.feeds }}</dd>
        </div>
        <div>
          <dt>物料批号数</dt>
          <dd>{{ trial.lots }}</dd>
        </div>
        <div>
          <dt>确认报工 / 产量</dt>
          <dd>{{ trial.confirmed }} / {{ trial.batch.qty }}</dd>
        </div>
        <div>
          <dt>终检</dt>
          <dd>{{ trial.inspected ? '通过' : '待核对' }}</dd>
        </div>
      </dl>
      <p v-if="trial.batch.released">
        放行时间 {{ date(trial.batch.released) }} · 已贴标
        {{ trial.batch.labeled }}
      </p>
    </template>
    <p v-if="trial.gaps.length" class="warn">{{ trial.gaps.join(' · ') }}</p>
  </section>
</template>

<style scoped>
.trial {
  margin: 12px 0;
  padding: 14px;
  background: #f5f8fa;
  border: 1px solid #dce5e9;
  border-radius: 10px;
  overflow-wrap: anywhere;
}
.heading {
  display: flex;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 8px;
}
.heading span,
.warn {
  color: #955008;
}
.heading .ok {
  color: #006b5b;
}
dl {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(118px, 1fr));
  gap: 10px;
}
dt,
p {
  font-size: 13px;
  color: #506779;
  margin: 6px 0;
}
dd {
  font-size: 18px;
  font-weight: 600;
  margin: 0;
  color: #15384c;
}
</style>
