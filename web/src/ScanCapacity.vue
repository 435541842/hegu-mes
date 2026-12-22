<script setup lang="ts">
import { computed } from 'vue'
import { date, type Row } from './api'

const props = defineProps<{ scan: Row; db: Row }>()
const stages = [
  ['queue', '等待名额'],
  ['open', '获取连接'],
  ['work', '业务处理'],
  ['commit', '事务提交'],
  ['total', '事务合计'],
] as const
const metrics = computed(() => props.scan.metrics)
const available = computed(() =>
  Math.max(0, props.db.limit - props.db.reserved - props.db.sessions),
)
const notice = computed(() => {
  if (!available.value)
    return '普通连接额度可能已耗尽，请先检查其他服务的连接占用。'
  if (props.db.blocked) return '存在数据库锁等待，请检查持锁事务和热点库存。'
  if (props.scan.waiting) return '扫码正在排队，请检查取连接和业务处理耗时。'
  return ''
})
</script>

<template>
  <section class="capacity" aria-label="扫码与连接容量">
    <header>
      <strong>扫码与连接容量</strong>
      <span>当前 API · 自 {{ date(metrics.since) }} 起</span>
    </header>
    <div class="measures">
      <div>
        扫码占用 / 名额<b>{{ scan.active }} / {{ scan.concurrent }}</b>
        <small
          >排队 {{ scan.waiting }} / {{ scan.queue }} · 上限
          {{ scan.waitMs }} ms</small
        >
      </div>
      <div>
        {{ db.dedicated ? '本实例连接' : '同名应用连接'
        }}<b>{{ db.connected }}</b>
        <small
          >活跃 {{ db.active }} · 单池上限 {{ scan.poolMax || '未启用' }}</small
        >
      </div>
      <div>
        数据库锁等待<b>{{ db.blocked }}</b>
        <small>事务内空闲 {{ db.idleInTransaction }}</small>
      </div>
      <div>
        全库普通连接余量估算<b>{{ available }}</b>
        <small
          >会话 {{ db.sessions }} · 总额 {{ db.limit }} · 保留
          {{ db.reserved }}</small
        >
      </div>
    </div>
    <p v-if="notice" role="status">{{ notice }}</p>
    <details>
      <summary>
        扫码耗时与异常 · 排队拒绝 {{ metrics.rejected }} · 锁超时
        {{ metrics.lockTimeouts }}
      </summary>
      <div class="counter">
        准入 {{ metrics.admitted }} · 等待取消 {{ metrics.cancelled }} ·
        事务重试 {{ metrics.retries }} · 事务样本累计 {{ metrics.attempts }}
      </div>
      <div class="capacity-scroll">
        <table>
          <thead>
            <tr>
              <th>阶段</th>
              <th>样本</th>
              <th>P95</th>
              <th>P99</th>
              <th>最大值</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="[key, label] in stages" :key="key">
              <td>{{ label }}</td>
              <td>{{ metrics[key].samples }}</td>
              <td v-for="field in ['p95', 'p99', 'max']" :key="field">
                {{ metrics[key].samples ? metrics[key][field] + ' ms' : '—' }}
              </td>
            </tr>
          </tbody>
        </table>
      </div>
      <small
        >每组保留最近
        {{
          metrics.capacity
        }}
        个样本。等待名额含拒绝与取消，事务合计含失败、回滚与重试，不含排队和登录校验。连接数包含当前监测查询，活跃数不等于连接池借出数。</small
      >
    </details>
  </section>
</template>

<style scoped>
.capacity {
  margin: 16px 0;
  padding: 16px;
  background: white;
  border: 1px solid #d9e3e6;
  border-radius: 12px;
  min-width: 0;
  color: #234152;
}
header {
  display: flex;
  gap: 6px;
  justify-content: space-between;
  flex-wrap: wrap;
  align-items: center;
}
header span,
small,
.counter {
  color: #506776;
  font-size: 12px;
  line-height: 1.65;
}
.measures {
  margin: 14px 0;
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(178px, 100%), 1fr));
  gap: 10px;
}
.measures div {
  padding: 12px;
  border-radius: 8px;
  background: #f2f7f8;
  font-size: 13px;
}
.measures b {
  display: block;
  font-size: 23px;
  line-height: 1.6;
  color: #125d57;
  font-variant-numeric: tabular-nums;
}
p {
  padding: 10px;
  color: #8a460c;
  background: #fff5de;
}
summary {
  cursor: pointer;
  font-weight: 600;
  font-size: 14px;
}
.counter,
.capacity-scroll {
  margin: 10px 0;
}
.capacity-scroll {
  overflow-x: auto;
}
table {
  min-width: 460px;
  width: 100%;
  font-variant-numeric: tabular-nums;
}
th:not(:first-child),
td:not(:first-child) {
  text-align: right;
}
</style>
