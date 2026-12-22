<script setup lang="ts">
import { computed, onUnmounted, ref, watch } from 'vue';
import {
  ChevronLeft,
  ChevronRight,
  Download,
  RefreshCw,
} from 'lucide-vue-next';
import { authorizedExport,actions, fmt, request, type Row } from './api';
const props = defineProps<{ query: string; offline: boolean; recent: Row[] }>();
const items = ref<Row[]>([]),
  action = ref(''),
  size = ref(50),
  busy = ref(false),
  error = ref(''),
  next = ref(''),
  path = ref(['']),
  newer = ref(false);
const time = new Intl.DateTimeFormat('zh-CN', {
  timeZone: 'Asia/Shanghai',
  year: 'numeric',
  month: '2-digit',
  day: '2-digit',
  hour: '2-digit',
  minute: '2-digit',
  second: '2-digit',
  hourCycle: 'h23',
});
const when = (v: string) => time.format(new Date(v));
const summary = (e: Row) =>
  [
    e.wo,
    e.batch,
    e.lot,
    e.source_device && e.source_device !== e.device
      ? '来源 ' + e.source_device
      : '',
    e.note,
  ]
    .filter(Boolean)
    .join(' · ');
const actor = (e: Row) =>
  e.full_name && e.full_name !== e.actor
    ? e.full_name + ' (' + e.actor + ')'
    : e.actor;
const rows = computed(() =>
  props.offline
    ? props.recent.filter(
        (e) =>
          (!action.value || action.value === e.action) &&
          JSON.stringify(e)
            .toLowerCase()
            .includes(props.query.trim().toLowerCase()),
      )
    : items.value,
);
let timer = 0,
  version = 0;
async function load(stack: string[] = ['']) {
  const read = ++version;
  clearTimeout(timer);
  if (props.offline) {
    busy.value = false;
    return;
  }
  error.value = '';
  busy.value = true;
  const params = new URLSearchParams({
    before: stack.at(-1) || '',
    action: action.value,
    q: props.query.trim(),
    size: String(size.value),
  });
  try {
    const data = await request('events?' + params);
    if (read !== version) return;
    items.value = data.items;
    next.value = data.next || '';
    path.value = stack;
    if (stack.length === 1) newer.value = false;
  } catch (e: any) {
    if (read === version) error.value = e.message;
  } finally {
    if (read === version) busy.value = false;
  }
}
watch(
  [() => props.query, action, size, () => props.offline],
  () => {
    version++;
    clearTimeout(timer);
    items.value = [];
    path.value = [''];
    next.value = '';
    error.value = '';
    busy.value = !props.offline;
    if (!props.offline)
      timer = window.setTimeout(() => load(), props.query ? 250 : 0);
  },
  { immediate: true },
);
watch(
  () => props.recent[0]?.id,
  (id, old) => {
    if (!id || props.offline) return;
    if (!old && !items.value.length) return;
    if (items.value[0]?.id !== id) newer.value = true;
  },
);
onUnmounted(() => {
  clearTimeout(timer);
  version++;
});
async function downloadPage(){
  if(props.offline||busy.value)return
  const list=rows.value.slice()
  busy.value=true
  error.value=''
  try{
    const data=await authorizedExport('events/export',{ids:list.map(e=>e.id)})
    if(data.approval){error.value=data.approval;return}
    savePage(list,data.watermark)
  }catch(e:any){error.value=e.message}finally{busy.value=false}
}
function savePage(list:Row[],watermark:string){
  const records = [
    [
      '操作时间',
      '操作',
      '工单',
      '成品批次',
      '物料批号',
      '数量',
      '姓名',
      '账号',
      '设备',
      '来源设备',
      '备注',
      '操作号',
      '导出标识',
    ],
    ...list.map((e) => [
      when(e.at),
      actions[e.action] || e.action,
      e.wo,
      e.batch,
      e.lot,
      e.qty,
      e.full_name,
      e.actor,
      e.device,
      e.source_device,
      e.note,
      e.id,watermark,
    ]),
  ];
  const csv = records
    .map((row) =>
      row
        .map(
          (v) =>
            '"' +
            String(v ?? '')
              .replace(/^(\s*[=+@-])/, "'$1")
              .replaceAll('"', '""') +
            '"',
        )
        .join(','),
    )
    .join('\r\n');
  const a = document.createElement('a');
  a.href = URL.createObjectURL(
    new Blob(['\ufeff' + csv], { type: 'text/csv' }),
  );
  a.download = '操作流水-第' + path.value.length + '页.csv';
  // The browser may consume the URL after click() returns.
  const href = a.href;
  try { a.click(); } finally { setTimeout(() => URL.revokeObjectURL(href), 5000); }
}
</script>
<template>
  <section class="card tablecard audit">
    <div class="spread controls">
      <div class="tools">
        <select v-model="action" aria-label="操作类型">
          <option value="">全部操作</option>
          <option v-for="(title, key) in actions" :value="key">
            {{ title }}
          </option>
        </select>
        <button class="link" :disabled="busy || offline" @click="load()">
          <RefreshCw :size="14" />{{ newer ? '有新流水，回到最新' : '刷新' }}
        </button>
      </div>
      <button
        class="btn"
        @click="downloadPage"
        :disabled="offline || busy || !rows.length"
      >
        <Download :size="16" />导出本页 CSV
      </button>
    </div>
    <p class="hint" v-if="offline">
      离线期间仅显示本机最近缓存的流水，联网后可查全部记录。
    </p>
    <p class="hint dangertext" v-if="error">{{ error }}</p>
    <div class="scroll">
      <table>
        <thead>
          <tr>
            <th>时间</th>
            <th>操作</th>
            <th>工单 / 批次 / 备注</th>
            <th>数量</th>
            <th>账号 / 设备</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="e in rows" :key="e.id">
            <td>{{ when(e.at) }}</td>
            <td>{{ actions[e.action] || e.action }}</td>
            <td class="info">
              <details>
                <summary>{{ summary(e) || '查看操作号' }}</summary>
                <small>操作号 {{ e.id }}</small>
              </details>
            </td>
            <td>{{ fmt(e.qty) }}</td>
            <td>{{ actor(e) }} · {{ e.device }}</td>
          </tr>
          <tr v-if="!rows.length">
            <td class="empty" colspan="5">
              {{ busy ? '查询中…' : error ? '读取失败' : '暂无匹配的操作' }}
            </td>
          </tr>
        </tbody>
      </table>
    </div>
    <div class="spread controls" v-if="!offline">
      <div class="tools">
        <select aria-label="每页条数" v-model="size">
          <option v-for="n in [25, 50, 100, 250]" :value="n">
            每页 {{ n }} 条
          </option></select
        ><small>第 {{ path.length }} 页 · {{ rows.length }} 条</small>
      </div>
      <div class="tools">
        <button
          class="btn"
          :disabled="busy || path.length === 1"
          @click="load(path.slice(0, -1))"
        >
          <ChevronLeft :size="15" />上一页
        </button>
        <button
          class="btn"
          :disabled="busy || !next"
          @click="load([...path, next])"
        >
          下一页<ChevronRight :size="15" />
        </button>
      </div>
    </div>
  </section>
</template>
<style scoped>
.controls {
  padding: 15px 18px;
  flex-wrap: wrap;
  gap: 10px;
}
.info {
  white-space: normal;
  min-width: 230px;
  overflow-wrap: anywhere;
}
summary {
  cursor: pointer;
}
.hint {
  padding: 0 18px 12px;
}
@media (max-width: 680px) {
  .audit table,
  .audit tbody,
  .audit tr {
    display: block;
    width: 100%;
    min-width: 0;
  }
  .audit thead {
    display: none;
  }
  .audit tr {
    padding: 12px 14px;
    border-top: 1px solid var(--line);
  }
  .audit td {
    display: block;
    height: auto;
    padding: 3px 0;
    border: none;
    white-space: normal;
  }
  .audit td:first-child,
  .audit td:last-child {
    font-size: 12px;
    color: var(--muted);
  }
  .audit td:nth-child(2) {
    font-weight: 600;
    color: var(--green);
  }
  .audit td:nth-child(4)::before {
    content: '数量 ';
  }
  .controls {
    padding: 12px;
  }
}
</style>
