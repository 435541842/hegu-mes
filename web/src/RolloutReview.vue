<script setup lang="ts">
import { computed, ref, watch, onUnmounted } from 'vue';
import { date, request, type Row } from './api';
import { download } from './excel';
const props = defineProps<{ offline: boolean; factory: string }>();
defineEmits<{ open: [id: number] }>();
const kinds: Record<string, string> = {
  andon: '安灯',
  stop: '停线',
  station: '终端',
  paused: '观察暂停',
  expiry: '授权临期',
  expired: '离线超期',
  settle: '授权核账',
  quality: '待复验',
  recall: '隔离或召回',
  running: '在产工单',
};
const filters = ref({ days: '30', pilot: '', wave: '', line: '', kind: '' });
const result = ref<Row>(),
  busy = ref(false),
  error = ref('');
const summary = computed(() => result.value?.summary);
const seconds = (v: number | null) =>
  v == null
    ? '—'
    : v < 60
      ? v + ' 秒'
      : Math.floor(v / 60) + ' 分 ' + (v % 60) + ' 秒';
const recurrence = (r: Row) =>
  r.prior_alert === null
    ? '首次触发'
    : r.prior_alert === r.alert
      ? '同单复发'
      : '结案后复发';
const level = (r: Row) =>
  ['未投递', '首报', '一级升级', '二级升级'][r.stage + 1];
let controller: AbortController | undefined;
const cursor = ref<{ before: number; revision: number }[]>([]);
async function load(page = 0) {
  controller?.abort();
  const current = new AbortController();
  controller = current;
  error.value = '';
  if (!page) {
    cursor.value = [];
    result.value = undefined;
  }
  if (props.offline) {
    busy.value = false;
    return;
  }
  const query = new URLSearchParams();
  for (const [k, v] of Object.entries(filters.value))
    if (v !== '') query.set(k, String(v));
  if (page) {
    const pos = cursor.value[page - 1]!;
    query.set('before', String(pos.before));
    query.set('revision', String(pos.revision));
  }
  busy.value = true;
  try {
    const data = await request(
      'operations/rollout-review?' + query,
      undefined,
      undefined,
      current.signal,
    );
    if (!current.signal.aborted) {
      result.value = data;
      cursor.value.length = page;
    }
  } catch (e) {
    if (!current.signal.aborted) {
      result.value = undefined;
      error.value = (e as Error).message;
      cursor.value = [];
    }
  } finally {
    if (!current.signal.aborted) busy.value = false;
  }
}
function next() {
  const last = result.value!.rows.at(-1);
  cursor.value.push({ before: last.alert, revision: last.event });
  load(cursor.value.length);
}
watch(
  () => [props.offline, props.factory],
  () => load(),
  { immediate: true },
);
onUnmounted(() => controller?.abort());
watch(
  filters,
  () => {
    controller?.abort();
    result.value = undefined;
    busy.value = false;
    error.value = '';
    cursor.value = [];
  },
  { deep: true },
);
function exportReview() {
  const b = result.value!,
    f = filters.value;
  download('灰度复盘-' + props.factory + '-' + b.days + '天', [
    [
      '灰度风险复盘',
      props.factory,
      b.demo ? '演练' : '正式',
      b.sampled,
      '近 ' + b.days + ' 天',
    ],
    [
      '试点',
      f.pilot || '全部',
      '批次',
      f.wave || '全部',
      '线号',
      f.line || '全部',
      '风险',
      kinds[f.kind] || '全部',
    ],
    [
      '线号',
      '工单',
      '触发',
      '未恢复',
      '严重未恢复',
      '恢复待结',
      '已关闭工单',
      '同单复发',
      '结案后复发',
      '一级升级',
      '二级升级',
      '累计投递',
      '转交轮数',
      '无响应记录',
      '平均响应秒',
      '平均恢复秒',
      '复核退回',
      '建议',
    ],
    ...[b.summary, ...b.lines].map((r) => [
      r.line ?? '合计',
      r.tickets,
      r.cycles,
      r.active,
      r.critical,
      r.pending,
      r.closed,
      r.repeated,
      r.reopened,
      r.escalated,
      r.broadcast,
      r.deliveries,
      r.fallback,
      r.missing,
      r.response,
      r.recovery,
      r.returned,
      r.advice,
    ]),
    ['当前页触发记录', cursor.value.length + 1, b.more ? '尚有下一页' : '末页'],
    [
      '工单',
      '事件',
      '版本',
      '试点',
      '批次',
      '线号',
      '风险',
      '分类',
      '触发',
      '响应',
      '恢复',
      '最高投递',
      '投递数',
      '当前负责人',
      '工单当前状态',
    ],
    ...b.rows.map((r: Row) => [
      r.alert,
      r.event,
      r.release,
      r.pilot,
      r.wave,
      r.line,
      r.title,
      recurrence(r),
      r.raised,
      r.responded,
      r.recovered,
      level(r),
      r.deliveries,
      r.owner,
      r.state,
    ]),
  ]);
}
</script>
<template>
  <section aria-label="灰度风险复盘" class="review">
    <div class="heading">
      <div>
        <h3>灰度风险复盘</h3>
        <small>{{ factory }} · 含历史版本 · 以触发时间统计</small>
      </div>
      <button
        class="btn"
        :disabled="!summary?.cycles || busy || offline"
        @click="exportReview"
      >
        导出复盘表
      </button>
    </div>
    <form @submit.prevent="load()">
      <label
        >周期<select v-model="filters.days">
          <option v-for="n in [7, 30, 90]" :value="String(n)">
            近 {{ n }} 天
          </option>
        </select></label
      >
      <label
        v-for="(name, k) in {
          pilot: '试点流水',
          wave: '推广批次',
          line: '产线号',
        }"
        >{{ name
        }}<input
          v-model="filters[k]"
          inputmode="numeric"
          pattern="[1-9][0-9]*"
          placeholder="全部"
      /></label>
      <label
        >风险类型<select v-model="filters.kind">
          <option value="">全部风险</option>
          <option v-for="(name, k) in kinds" :value="k">{{ name }}</option>
        </select></label
      >
      <button class="primary" :disabled="busy || offline">查询复盘</button>
    </form>
    <p v-if="offline">联网后可查询本厂复盘记录。</p>
    <p v-else-if="busy" role="status">正在核对触发和处理流水…</p>
    <p v-else-if="error" role="alert">{{ error }}</p>
    <p v-else-if="!result">条件已变更，请重新查询。</p>
    <p v-else-if="!summary.cycles">
      当前范围内没有触发记录，请同时核对巡检是否正常。
    </p>
    <template v-else>
      <div class="tiles">
        <div
          v-for="(pair, k) in [
            ['触发轮数', summary.cycles, summary.tickets + ' 张工单'],
            ['未恢复', summary.active, '严重 ' + summary.critical + ' 轮'],
            [
              '平均响应',
              seconds(summary.response),
              '无记录 ' + summary.missing + ' 轮',
            ],
            [
              '平均恢复',
              seconds(summary.recovery),
              '恢复待结 ' + summary.pending + ' 单',
            ],
            [
              '一级 / 二级升级',
              summary.escalated + ' / ' + summary.broadcast,
              '共投递 ' + summary.deliveries + ' 人次',
            ],
            [
              '同单 / 结案后复发',
              summary.repeated + ' / ' + summary.reopened,
              '复核退回 ' + summary.returned + ' 次',
            ],
          ]"
          :key="k"
        >
          {{ pair[0] }}<strong>{{ pair[1] }}</strong
          >{{ pair[2] }}
        </div>
      </div>
      <small
        >统计于
        {{
          date(result.sampled)
        }}。响应取每轮首次认领、接管或提交处理，平均值只含有记录的轮次。每级每轮只计一次。</small
      >
      <h3>逐线跟进</h3>
      <article v-for="r in result.lines" :key="r.line">
        <div class="heading">
          <b>{{ r.line }} 号线 · {{ r.cycles }} 轮</b
          ><span>{{ r.closed }} / {{ r.tickets }} 单已关闭</span>
        </div>
        <div class="bar">
          <i :style="{ width: (100 * r.closed) / r.tickets + '%' }"></i>
        </div>
        <div>
          未恢复 {{ r.active }} · 恢复待结 {{ r.pending }} · 同单复发
          {{ r.repeated }} · 结案后复发 {{ r.reopened }} · 复核退回
          {{ r.returned }}
        </div>
        <div>
          平均响应 {{ seconds(r.response) }} · 平均恢复
          {{ seconds(r.recovery) }} · 一级 {{ r.escalated }} / 二级
          {{ r.broadcast }} · 转交 {{ r.fallback }} 轮
        </div>
        <b class="advice">{{ r.advice }}</b>
      </article>
      <h3>触发记录 · 第 {{ cursor.length + 1 }} 页</h3>
      <article v-for="r in result.rows" :key="r.alert + '-' + r.event">
        <div class="heading">
          <b>{{ r.title }}</b
          ><button class="link" @click="$emit('open', r.alert)">
            查看工单 #{{ r.alert }} ↗
          </button>
        </div>
        <div>
          {{ r.release }} · 试点 #{{ r.pilot }} · 事件 {{ r.event }} ·
          {{ date(r.raised) }} {{ recurrence(r) }} · {{ level(r) }} · 投递
          {{ r.deliveries }} 人次
        </div>
        <div>
          响应 {{ seconds(r.response_seconds) }} ·
          {{
            r.recovered ? '恢复用时 ' + seconds(r.recovery_seconds) : '未恢复'
          }}
          · 当前工单 {{ r.state }} {{ r.owner }}
        </div>
      </article>
      <footer v-if="result.more || cursor.length">
        <button
          class="btn"
          :disabled="!cursor.length"
          @click="load(cursor.length - 1)"
        >
          上一页</button
        ><button class="btn" :disabled="!result.more" @click="next">
          下一页
        </button>
      </footer>
    </template>
  </section>
</template>
<style scoped>
.review {
  display: grid;
  gap: 14px;
  min-width: 0;
  color: #365269;
  overflow-wrap: anywhere;
  font-size: 14px;
}
.heading,
footer {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  flex-wrap: wrap;
}
form,
.tiles {
  display: grid;
  grid-template-columns: repeat(6, minmax(0, 1fr));
  align-items: end;
  gap: 10px;
}
form input,
form select {
  width: 100%;
  min-width: 0;
  margin-top: 5px;
}
.tiles > div {
  background: #f1f6fa;
  border-radius: 10px;
  padding: 14px;
  font-size: 12px;
}
strong {
  display: block;
  font-size: 20px;
  color: #143956;
  margin: 6px 0;
}
article {
  border: 1px solid #d9e4eb;
  border-radius: 10px;
  padding: 14px;
  line-height: 1.9;
}
.bar {
  background: #edf1f5;
  height: 5px;
  margin: 9px 0;
  border-radius: 4px;
  overflow: hidden;
}
i {
  display: block;
  height: 100%;
  background: #108879;
}
.advice {
  color: #096f65;
}
@media (max-width: 1150px) {
  form,
  .tiles {
    grid-template-columns: repeat(3, minmax(0, 1fr));
  }
}
@media (max-width: 650px) {
  form,
  .tiles {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}
</style>
