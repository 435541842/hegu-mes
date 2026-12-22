<script setup lang="ts">
import { computed, ref } from 'vue'
import { Activity, Download } from 'lucide-vue-next'
import { date, type Row } from './api'

const props = defineProps<{ status: Row }>()
const data = computed(() => props.status.telemetry)
const sample = computed(() => data.value.latest)
const age = computed(
  () => Date.parse(props.status.at) - Date.parse(sample.value?.at),
)
const fresh = computed(() => age.value >= -1000 && age.value <= 45000)
const host = computed(() => (fresh.value ? sample.value.host : {}))
const percent = (n?: number) => (n == null ? '—' : n.toFixed(1) + '%')
function size(n?: number) {
  if (n == null) return '—'
  const unit = n >= 1073741824 ? 3 : n >= 1048576 ? 2 : 1
  return (n / 1024 ** unit).toFixed(1) + ' ' + ['', 'KiB', 'MiB', 'GiB'][unit]
}
const choices = [
  { key: 'p95', label: '接口 P95', unit: 'ms' },
  { key: 'wait', label: '最长锁等待', unit: 'ms' },
  { key: 'slow', label: '慢操作', unit: '次' },
]
const selected = ref(0)
const mode = computed(() => choices[selected.value])
const buckets = computed(() => {
  const end = Math.floor(Date.parse(props.status.at) / 60000)
  const slots = Array.from({ length: 60 }, (_, i) => ({
    at: new Date((end - 59 + i) * 60000).toISOString(),
    value: null as number | null,
  }))
  for (const x of data.value.history) {
    const slot = slots[59 - end + Math.floor(Date.parse(x.at) / 60000)]
    if (slot) slot.value = x[mode.value.key] ?? null
  }
  return slots
})
const peak = computed(() =>
  Math.max(0, ...buckets.value.map((x) => x.value ?? 0)),
)
const fmt = (at: string) =>
  new Date(at).toLocaleTimeString('zh-CN', {
    hour: '2-digit',
    minute: '2-digit',
    hour12: false,
  })
const advice = computed(() => {
  if (!fresh.value) return '采样缺失或已过期，请检查数据库连接和采集服务日志。'
  if (!sample.value.worker) return '后台心跳异常，请检查 Worker 进程及版本。'
  if (sample.value.locks)
    return '数据库存在锁等待，请结合慢操作名及追踪号核查持锁事务。'
  if (sample.value.slow) return '本轮发现慢操作，可展开明细查看耗时和追踪号。'
  return ''
})
function download() {
  const { at, scanCapacity, connections, telemetry, performance } = props.status
  const payload = {
    version: 1,
    at,
    advice: advice.value,
    scanCapacity,
    connections,
    telemetry,
    requests: performance?.total,
  }
  const url = URL.createObjectURL(
    new Blob([JSON.stringify(payload, null, 2)], { type: 'application/json' }),
  )
  const a = document.createElement('a')
  a.href = url
  a.download = 'MES-运行诊断-' + at.slice(0, 10) + '.json'
  a.click()
  setTimeout(() => URL.revokeObjectURL(url), 1000)
}
</script>

<template>
  <section class="monitor" aria-label="运行诊断">
    <header>
      <strong><Activity :size="18" />运行诊断</strong>
      <span :class="{ fault: !fresh }"
        >{{ fresh ? '采样正常' : '采样不可用' }} ·
        {{ sample ? date(sample.at) : '等待首次采样' }}</span
      >
      <button type="button" @click="download">
        <Download :size="14" />下载诊断报告
      </button>
    </header>
    <div class="resources">
      <div>
        CPU 占用<b>{{ percent(host.processCpu) }}</b
        ><small>API 进程 · 主机 {{ percent(host.hostCpu) }}</small>
      </div>
      <div>
        进程驻留内存<b>{{ size(host.workingSet) }}</b
        ><small>主机已用 {{ percent(host.memoryUsed) }}</small>
      </div>
      <div>
        任务盘可用<b>{{ size(host.diskFree) }}</b
        ><small>总容量 {{ size(host.diskTotal) }}</small>
      </div>
      <div>
        主机网络接收<b>{{ size(host.rxPerSecond) }}/s</b
        ><small>发送 {{ size(host.txPerSecond) }}/s</small>
      </div>
    </div>
    <p v-if="advice" role="status">{{ advice }}</p>
    <div class="modes">
      <strong>近 60 分钟</strong>
      <button
        v-for="(choice, i) in choices"
        :key="choice.key"
        type="button"
        :aria-pressed="i === selected"
        @click="selected = i"
      >
        {{ choice.label }}
      </button>
      <span
        >峰值 {{ buckets.some((x) => x.value != null) ? peak : '—' }}
        {{ mode.unit }}</span
      >
    </div>
    <div class="plot" role="img" :aria-label="mode.label + ' 分钟趋势'">
      <div
        v-for="x in buckets"
        :key="x.at"
        :title="
          fmt(x.at) +
          ' · ' +
          (x.value == null ? '未采样' : x.value + ' ' + mode.unit)
        "
      >
        <i
          v-if="x.value != null"
          :style="{ height: Math.max(3, (x.value * 100) / (peak || 1)) + '%' }"
        ></i>
      </div>
    </div>
    <div class="legend">
      <span>{{ fmt(buckets[0].at) }}</span
      ><span>{{ fmt(buckets[30].at) }}</span
      ><span>{{ fmt(buckets[59].at) }}</span>
    </div>
    <small
      >全厂各 API 实例按分钟汇总 · 慢操作取总数，耗时取采样峰值 · 空白表示未采样
      · 保留 {{ data.days }} 天</small
    >
    <details>
      <summary>
        慢操作明细 · ≥ {{ data.slowMs }} ms · 链路导出{{
          data.tracing ? '已启用' : '未启用'
        }}
      </summary>
      <small
        >当前实例最近 30 条 · 采样失败 {{ data.failures }} 次 ·
        只显示方法和追踪号</small
      >
      <div v-if="data.recent.length" class="records">
        <table>
          <thead>
            <tr>
              <th>时间</th>
              <th>数据库操作</th>
              <th>耗时</th>
              <th>追踪号</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="(r, i) in data.recent" :key="i">
              <td>{{ date(r.at) }}</td>
              <td>{{ r.operation }}</td>
              <td>{{ r.ms }} ms</td>
              <td>
                <code>{{ r.trace || '—' }}</code>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
      <p v-else>当前实例尚未记录到慢操作。</p>
    </details>
  </section>
</template>

<style scoped>
.monitor {
  padding: 16px;
  border: 1px solid #d9e3e6;
  background: #fff;
  border-radius: 12px;
  margin: 16px 0;
  min-width: 0;
  color: #234152;
  font-size: 14px;
}
header,
.modes,
.legend,
strong,
button {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px;
}
header strong {
  font-size: 16px;
}
header span,
small,
.legend,
.modes span {
  font-size: 12px;
  color: #506776;
  line-height: 1.6;
}
header button,
.modes span {
  margin-left: auto;
}
button {
  background: #fff;
  border: 1px solid #cadae0;
  border-radius: 7px;
  padding: 6px 10px;
  font-size: 13px;
  color: #28505e;
  min-height: 32px;
}
button[aria-pressed='true'],
button:hover {
  background: #e6f5f1;
  color: #115b55;
  border-color: #5eada0;
}
.fault,
p[role] {
  color: #8a460c;
}
.resources {
  display: grid;
  gap: 10px;
  grid-template-columns: repeat(auto-fit, minmax(min(180px, 100%), 1fr));
  margin: 14px 0;
}
.resources div {
  padding: 12px;
  background: #f2f7f8;
  border-radius: 8px;
  font-size: 13px;
}
b {
  display: block;
  font-size: 21px;
  color: #125d57;
  line-height: 1.7;
  font-variant-numeric: tabular-nums;
}
.plot {
  display: flex;
  align-items: stretch;
  height: 86px;
  gap: 2px;
  margin: 12px 0 4px;
  background: repeating-linear-gradient(
    to top,
    #e7eef0 0 1px,
    transparent 1px 25%
  );
}
.plot div {
  display: flex;
  align-items: end;
  flex: 1;
}
.plot i {
  width: 100%;
  background: #19897a;
  border-radius: 2px 2px 0 0;
}
.legend {
  justify-content: space-between;
}
details {
  border-top: 1px solid #e1e9ec;
  margin-top: 12px;
  padding-top: 12px;
}
summary {
  font-weight: 600;
  cursor: pointer;
}
.records {
  overflow: auto;
}
.records table {
  min-width: 650px;
}
@media (max-width: 620px) {
  header button,
  .modes span {
    margin-left: 0;
  }
  .resources {
    grid-template-columns: 1fr 1fr;
  }
  .resources div {
    padding: 8px;
  }
  b {
    font-size: 16px;
  }
  .modes strong {
    flex-basis: 100%;
  }
  .modes button {
    font-size: 12px;
    padding: 4px 6px;
  }
}
</style>
