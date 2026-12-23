<script setup lang="ts">
import { date, type Row } from './api';
const props = defineProps<{ risk: Row; active: boolean }>();
const entries = (level: number) =>
  props.risk.notices.filter((n: Row) => n.stage === level);
</script>
<template>
  <section class="riskTrace" aria-label="灰度通知记录">
    <strong>第 {{ risk.wave }} 批 · {{ risk.line }} 号线</strong>
    <p>
      本次触发 {{ date(risk.raised) }} · 放线 {{ risk.operator_login }} · 审批
      {{ risk.approver }}
    </p>
    <ol>
      <li
        v-for="(label, level) in ['首报', '一级升级', '二级升级']"
        :key="label"
        :class="{ sent: entries(level).length }"
      >
        <b>{{ label }}</b>
        <div v-if="entries(level).length">
          {{ date(entries(level)[0].created) }} · 已投站内信
          <span v-if="entries(level)[0].fallback"
            >（责任账号失效，转本厂管理员）</span
          >
          <div>
            {{
              entries(level)
                .map((n: Row) => n.recipient)
                .join('、')
            }}
          </div>
        </div>
        <div v-else-if="!active">已恢复，停止升级</div>
        <div v-else-if="level === risk.stage + 1 && risk.next_due">
          预计 {{ date(risk.next_due) }}
        </div>
        <div v-else>
          {{ ['等待接收账号', '持续 10 分钟', '持续 30 分钟'][level] }}
        </div>
      </li>
    </ol>
    <small>站内投递不代表已读。值班策略的发送结果见「通知与升级」。</small>
  </section>
</template>
<style scoped>
.riskTrace {
  background: #f3f7fa;
  border-radius: 12px;
  padding: 14px;
  margin: 14px 0;
  overflow-wrap: anywhere;
  color: #27465c;
}
.riskTrace ol {
  padding: 0;
  list-style: none;
  margin: 10px 0;
}
.riskTrace li {
  display: grid;
  grid-template-columns: 74px minmax(0, 1fr);
  gap: 8px;
  padding: 8px 0;
  border-top: 1px solid #dfe7ed;
  color: #586d7d;
  font-size: 13px;
  line-height: 1.55;
}
.riskTrace .sent b {
  color: #006d62;
}
</style>
