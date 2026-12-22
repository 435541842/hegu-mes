<script setup lang="ts">
import { computed, ref } from "vue";
import { date, type Row } from "./api";
const props = defineProps<{ status: Row; alerts: string[] }>();
const report = computed(() => props.status.performance);
const total = computed(() => report.value.total);
const peak = computed(() =>
  Math.max(1, ...report.value.trend.map((x: Row) => x.count)),
);
const tab = ref("接口排行");
const query = ref("");
const rows = computed(() =>
  (tab.value === "接口排行"
    ? report.value.routes
    : report.value.incidents
  ).filter((r: Row) =>
    [r.route, r.trace, r.status].some((v) =>
      String(v ?? "")
        .toLowerCase()
        .includes(query.value.trim().toLowerCase()),
    ),
  ),
);
</script>
<template>
  <div class="request-health">
    <div class="health-head">
      <strong>接口健康度</strong
      ><span :class="{ warn: !status.worker }"
        >● Worker {{ status.worker ? "在线" : "异常" }} ·
        {{ status.pulse ? date(status.pulse) : "暂无心跳" }}</span
      >
    </div>
    <div class="summary">
      <div>
        请求数<b>{{ total.count }}</b>
      </div>
      <div>
        耗时 P95<b>{{ total.count ? total.p95 + " ms" : "—" }}</b>
      </div>
      <div>
        慢请求 ≥ {{ report.threshold }} ms<b>{{ total.slow }}</b>
      </div>
      <div>
        服务错误 / 拒绝访问<b :class="{ warn: total.errors }"
          >{{ total.errors }} / {{ total.denied }}</b
        >
      </div>
      <div class="hist">
        <div class="bars" aria-label="近十分钟每分钟请求数">
          <i
            v-for="s in report.trend"
            :key="s.at"
            :title="
              date(s.at) + ' 起 · ' + s.count + ' 次 · ' + s.errors + ' 次错误'
            "
            :class="{ failed: s.errors }"
            :style="{ height: Math.max(3, (100 * s.count) / peak) + '%' }"
          ></i>
        </div>
        {{ report.truncated ? "样本" : "近 10 分钟" }} · 峰值
        {{ peak === 1 && !total.count ? 0 : peak }} 次/分
      </div>
    </div>
    <div v-for="a in alerts" :key="String(a)" class="alert" role="status">
      {{ a }}
    </div>
    <div class="scope">
      本厂当前 API 进程 · 自 {{ date(report.since) }} 起 · 重启清空
      <strong v-if="report.truncated"
        >仅统计最近 {{ report.limit }} 次请求，趋势仅覆盖保留样本</strong
      >
    </div>
    <details>
      <summary>接口排行与异常追踪</summary>
      <div class="tools">
        <button
          type="button"
          class="btn"
          :aria-pressed="tab === name"
          v-for="name in ['接口排行', '异常记录']"
          :key="name"
          @click="
            tab = name;
            query = '';
          "
        >
          {{ name }}
        </button>
        <input
          v-model="query"
          type="search"
          aria-label="筛选接口"
          :placeholder="
            tab === '接口排行' ? '搜索接口' : '接口、状态码或追踪号'
          "
        />
      </div>
      <div class="scope">
        {{
          tab === "接口排行"
            ? "按服务错误数、P95 降序排列"
            : "最近 30 条慢请求、403 和服务错误，追踪号可用于定位服务日志"
        }}
      </div>
      <div class="scroll">
        <table v-if="tab === '接口排行'">
          <thead>
            <tr>
              <th>接口</th>
              <th>请求数</th>
              <th>P95</th>
              <th>慢请求</th>
              <th>5xx</th>
              <th>403</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="r in rows" :key="r.route">
              <td>{{ r.route }}</td>
              <td>{{ r.stats.count }}</td>
              <td>{{ r.stats.p95 }} ms</td>
              <td>{{ r.stats.slow }}</td>
              <td>{{ r.stats.errors }}</td>
              <td>{{ r.stats.denied }}</td>
            </tr>
          </tbody>
        </table>
        <table v-else>
          <thead>
            <tr>
              <th>时间</th>
              <th>接口</th>
              <th>状态</th>
              <th>耗时</th>
              <th>追踪号</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="r in rows" :key="r.trace">
              <td>{{ date(r.at) }}</td>
              <td>{{ r.route }}</td>
              <td>{{ r.status }}</td>
              <td>{{ r.ms }} ms</td>
              <td>
                <code>{{ r.trace }}</code>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
      <p v-if="!rows.length">暂无匹配记录</p>
    </details>
  </div>
</template>
<style scoped>
.request-health {
  background: #f6fafb;
  border: 1px solid #d5e4eb;
  border-radius: 14px;
  padding: 16px;
  margin: 12px 0 18px;
  color: #18374c;
  min-width: 0;
}
.health-head,
.tools {
  display: flex;
  gap: 10px;
  align-items: center;
  flex-wrap: wrap;
}
.health-head {
  justify-content: space-between;
  font-size: 16px;
}
.health-head span {
  color: #147460;
  font-size: 13px;
}
.summary {
  display: grid;
  grid-template-columns: repeat(5, minmax(0, 1fr));
  gap: 12px;
  margin: 16px 0 8px;
  color: #51667c;
  font-size: 13px;
}
.summary b {
  display: block;
  font-size: 23px;
  color: #132f49;
  margin-top: 6px;
  font-variant-numeric: tabular-nums;
}
.scope {
  font-size: 12px;
  color: #546a7e;
  padding: 8px 0;
}
.scope strong,
.summary .warn,
.health-head .warn {
  color: #a74015;
}
.alert {
  background: #fff0de;
  color: #914215;
  margin-top: 6px;
  padding: 8px 10px;
  font-size: 14px;
  border-radius: 6px;
}
.bars {
  height: 34px;
  display: flex;
  align-items: end;
  gap: 4px;
  margin-bottom: 5px;
}
.bars i {
  flex: 1;
  background: #229582;
  border-radius: 3px 3px 0 0;
}
.bars .failed {
  background: #cb5527;
}
summary {
  cursor: pointer;
  font-weight: 600;
  color: #146959;
  font-size: 14px;
}
.tools {
  margin-top: 12px;
}
.tools input {
  width: min(100%, 280px);
}
.tools [aria-pressed="true"] {
  background: #156e60;
  color: white;
}
.scroll {
  max-height: 330px;
  overflow: auto;
}
code {
  user-select: all;
}
@media (max-width: 1050px) {
  .summary {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
  .hist {
    grid-column: 1/-1;
  }
}
</style>
