<script setup lang="ts">
import { date, type Row } from './api';
defineProps<{ checks: Row[] }>();
</script>
<template>
  <details v-if="checks.length" class="history">
    <summary>质检记录 · {{ checks.length }} 笔</summary>
    <article v-for="c in checks" :key="c.id">
      <div class="spread">
        <strong :class="{ dangertext: !c.passed }"
          >{{ c.previous_id ? '复验 · ' : '' }}{{ c.note }}</strong
        >
        <a
          v-if="c.photo"
          :href="'/api/v1/photos/' + encodeURIComponent(c.id)"
          target="_blank"
          >查看照片</a
        >
      </div>
      <details v-if="c.photo && c.details.photoEvidence">
        <summary>照片已校验 · {{ c.details.photoEvidence.width }} × {{ c.details.photoEvidence.height }}</summary>
        <small>{{ c.details.photoEvidence.bytes }} 字节 · SHA-256 {{ c.details.photoEvidence.sha256 }}</small>
      </details>
      <small v-else-if="c.photo">历史照片 · 无上传时校验摘要</small>
      <p v-if="c.details.grams">
        金检{{ c.details.metal ? '合格' : '异常' }} · 封口{{
          c.details.seal ? '合格' : '异常'
        }}
        · {{ c.details.grams }} g（{{ c.details.weightOk ? '合格' : '异常' }}）
      </p>
      <small
        >{{ date(c.at) }} · {{ c.actor }} / {{ c.device }} ·
        {{ c.status }}</small
      >
      <p v-if="c.measure">
        整改 · {{ c.measure }}
        <small>{{ c.corrected_by }} · {{ date(c.corrected_at) }}</small>
      </p>
    </article>
  </details>
</template>
<style scoped>
.history {
  margin-top: 10px;
  overflow-wrap: anywhere;
}
summary {
  color: #007769;
  cursor: pointer;
  font-size: 13px;
}
article {
  padding: 12px 0;
  border-top: 1px solid #e3eaef;
  margin-top: 10px;
}
article p {
  margin: 5px 0;
}
</style>
