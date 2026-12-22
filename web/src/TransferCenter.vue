<script setup lang="ts">
import { ref, computed, onMounted, onBeforeUnmount, watch } from 'vue';
import {
  Download,
  Upload,
  RefreshCw,
  FileSpreadsheet,
  ArrowDownToLine,
} from 'lucide-vue-next';
import { authorizedExport,request, readResponse, terminal, date, fmt, type Row } from './api';
import { businessExample } from './excel';
const props = defineProps<{
  today?: string;
  offline: boolean;
  session: Row;
  canImport: boolean;
  focus?: string;
}>();
const focused=ref(props.focus || '');
const emit = defineEmits(['back']);
const kinds =
  props.session.roleKey === 'warehouse'
    ? ['库存明细', '客商档案', '出货记录']
    : [
        '操作流水',
        '生产工单',
        '库存明细',
        '报工记录',
        '质检记录',
        '出货记录',
        '客商档案',
      ];
const kind = ref(kinds[0]),
  format = ref('xlsx'),
  from = ref(''),
  to = ref(''),
  line = ref(0),
  items = ref<Row[]>([]),
  busy = ref(false),
  error = ref(''),
  warning = ref(''),
  notice = ref(''),
  note = ref(''),
  selection = ref<Row>(),
  stack = ref(['']),
  more = ref(false),
  file = ref<File>(),
  loadError = ref('');
const dated = computed(() => !['库存明细', '客商档案'].includes(kind.value));
const byLine = computed(() => ['报工记录', '生产工单'].includes(kind.value));
watch(
  () => props.today,
  (d) => {
    if (d && !to.value) {
      to.value = d;
      from.value = new Date(Date.parse(d) - 6 * 86400000)
        .toISOString()
        .slice(0, 10);
    }
  },
  { immediate: true },
);
let seq = 0,
  timer = 0,
  hint = 0,
  uploadId = '';
async function load() {
  if (props.offline) return;
  const v = ++seq;
  try {
    const data = await request('transfers?before=' + stack.value.at(-1) + '&focus=' + encodeURIComponent(focused.value));
    if (v !== seq) return;
    if (!Array.isArray(data)) throw Error('未取得任务记录');
    more.value = data.length > 30;
    items.value = data.slice(0, 30);
    loadError.value = '';
  } catch (e: any) {
    if (v === seq) loadError.value = e.message;
  }
}
function refresh() {
  if (!hint)
    hint = window.setTimeout(() => {
      hint = 0;
      load();
    }, 400);
}
onMounted(() => {
  load();
  timer = window.setInterval(load, 5000);
  window.addEventListener('mes-transfer', refresh);
});
onBeforeUnmount(() => {
  seq++;
  clearInterval(timer);
  clearTimeout(hint);
  window.removeEventListener('mes-transfer', refresh);
});
watch(() => props.offline, load);
function pick(e: Event) {
  const el = e.target as HTMLInputElement;
  file.value = el.files?.[0];
  el.value = '';
  uploadId = crypto.randomUUID();
  error.value = '';
  notice.value = '';
  if (
    file.value &&
    (!/\.xlsx$/i.test(file.value.name) || file.value.size > 128 * 1024 * 1024)
  ) {
    file.value = undefined;
    error.value = '请使用 128 MB 以内的 XLSX 文件';
  }
}
async function run(task: () => Promise<void>) {
  if (busy.value || props.offline) return;
  error.value = notice.value = '';
  busy.value = true;
  try {
    await task();
    stack.value = [''];
    await load();
  } catch (e: any) {
    error.value = e.message;
    await load();
  } finally {
    busy.value = false;
  }
}
function upload() {
  run(async () => {
    if (!file.value) return;
    const r = await fetch(
      '/api/v1/transfers/upload?' +
        new URLSearchParams({ id: uploadId, name: file.value.name }),
      {
        method: 'POST',
        headers: {
          'X-Mes': '1',
          'X-Mes-Envelope': '1',
          'X-Terminal': terminal,
          'X-Expected-User': props.session.user,
        },
        body: file.value,
      },
    );
    const data = await readResponse(r);
    if (!r.ok || data.id !== uploadId)
      throw Error(data.error || '上传结果待核对，请刷新列表或重试原文件');
    file.value = undefined;
    notice.value = '上传完成，正在后台预检。核对结果后再确认入账。';
  });
}
function submit() {
  run(async () => {
    const id = crypto.randomUUID();
    const r = await request('transfers/export', {
      kind: kind.value,
      format: format.value,
      id,
      from: dated.value ? from.value : '',
      to: dated.value ? to.value : '',
      line: byLine.value ? line.value : 0,
    });
    if (r.id !== id) throw Error('提交结果待核对，请刷新列表');
    notice.value = '导出已提交，可以离开页面。完成后在任务记录下载。';
  });
}
function downloadFile(t:Row){
  run(async()=>{
    const path='transfers/'+t.id
    if(t.kind!=='业务导入'){
      const permit=await authorizedExport(path+'/permit',{})
      if(!permit.ready){notice.value=permit.approval;return}
    }
    const a=document.createElement('a')
    a.href='/api/v1/'+path+'/file'
    a.download=''
    a.click()
  })
}
function control(t: Row, op: string) {
  run(async () => {
    await request('transfers/' + t.id + '/control', {
      op,
      stage: t.stage,
      attempt: t.attempt,
      note: note.value,
    });
    selection.value = undefined;
    note.value = '';
    notice.value =
      op === '确认' ? '已提交入账，后台会重新校验全部数据。' : '已提交' + op;
  });
}
function choose(t: Row, op: string) {
  warning.value = op;
  selection.value = t;
  note.value = '';
  error.value = '';
}
function changePage(next: boolean) {
  if (next) stack.value.push(items.value.at(-1)!.id);
  else stack.value.pop();
  load();
}
</script>
<template>
  <section class="transfer">
    <div class="spread">
      <div>
        <h1>导入导出任务中心</h1>
        <p>上传完成后即可离开。任务记录仅本人可见。</p>
      </div>
      <button class="btn" @click="emit('back')">返回总览</button>
    </div>
    <div class="panels" :class="{ dual: canImport }">
      <form
        v-if="!session.can || session.can('exportTask')"
        class="card padded"
        @submit.prevent="submit"
      >
        <h2><Download :size="18" />后台导出</h2>
        <div class="grid">
          <label
            >数据范围<select v-model="kind">
              <option v-for="k in kinds">{{ k }}</option>
            </select></label
          >
          <label
            >文件格式<select v-model="format">
              <option value="xlsx">Excel 工作簿</option>
              <option value="csv">CSV 压缩包</option>
            </select></label
          >
          <template v-if="dated"
            ><label>开始日期<input required type="date" v-model="from" /></label
            ><label
              >结束日期<input
                required
                type="date"
                v-model="to"
                :min="from" /></label
          ></template>
          <label v-if="byLine"
            >生产线<select v-model="line">
              <option :value="0">全部产线</option>
              <option v-for="i in 15" :value="i">{{ i }} 号线</option>
            </select></label
          >
        </div>
        <p>
          {{
            kind === '报工记录'
              ? '按生产日归班'
              : kind === '生产工单'
                ? '按计划日筛选'
                : dated
                  ? '按上海时间自然日筛选'
                  : '按任务执行时的完整快照导出'
          }}，大文件自动拆分。
        </p>
        <button class="primary" :disabled="busy || offline">提交导出</button>
      </form>
      <div v-if="canImport" class="card padded">
        <h2><Upload :size="18" />批量业务导入</h2>
        <p>
          客商、期初库存、计划工单。请替换全部示例，保留一个工作表，编码使用文本格式。
        </p>
        <label class="picker"
          ><FileSpreadsheet :size="24" /><b>{{
            file?.name || '选择 XLSX 工作簿'
          }}</b
          ><small>最多 50 万行 · 128 MB</small
          ><input
            type="file"
            hidden
            accept=".xlsx"
            :disabled="offline || busy"
            @change="pick"
        /></label>
        <div class="tools">
          <button
            class="primary"
            :disabled="busy || offline || !file"
            @click="upload"
          >
            上传并预检</button
          ><button
            class="btn"
            :disabled="!today"
            @click="businessExample(today!)"
          >
            下载业务模板
          </button>
        </div>
      </div>
    </div>
    <p role="status" class="hint" v-if="notice || busy">
      {{ busy ? '正在提交，请暂时保留页面…' : notice }}
    </p>
    <p class="warning" v-if="error || offline || loadError">
      {{ offline ? '已离线，联网后再查看任务状态' : error || loadError }}
    </p>
    <div v-if="selection" class="confirm card padded">
      <h2>
        {{ warning === '确认' ? '确认整表入账' : '取消后台任务' }} ·
        {{ selection.kind }}
      </h2>
      <p>
        {{ selection.params.name || selection.id }} ·
        {{ fmt(selection.total) }} 行。{{
          warning === '确认'
            ? '请确认来源与行数，期初库存将增加仓库余额。'
            : '取消后未提交的数据将被丢弃。'
        }}
      </p>
      <div class="tools">
        <input
          v-if="warning === '确认'"
          placeholder="来源单据或盘点说明"
          maxlength="200"
          v-model.trim="note"
        /><button
          class="primary"
          :disabled="offline || busy || (warning === '确认' && !note)"
          @click="control(selection!, warning)"
        >
          {{ warning === '确认' ? '确认入账' : '确认取消' }}</button
        ><button class="btn" @click="selection = undefined">返回</button>
      </div>
    </div>
    <div class="card padded history">
      <div class="spread">
        <h2>我的任务</h2>
        <button v-if="focused" class="btn" @click="focused='';load()">显示全部任务</button>
        <button class="btn" :disabled="offline" @click="load">
          <RefreshCw :size="15" />刷新
        </button>
      </div>
      <p v-if="!items.length && !loadError">
        暂无任务。提交后可在这里查看进度、核对结果及下载文件。
      </p>
      <article v-for="t in items" :key="t.id">
        <div>
          <b>{{ t.kind }}</b> · {{ t.format.toUpperCase()
          }}<small
            >{{ date(t.created) }} · {{ t.id.slice(0, 8) }} ·
            {{ t.stage }}</small
          >
          <small
            >{{
              t.params.name ||
              [t.params.from, t.params.to].filter(Boolean).join(' 至 ')
            }}
            {{ t.params.line ? t.params.line + ' 号线' : '' }}</small
          >
        </div>
        <div>
          <span
            :class="{
              bad: ['失败', '有错误'].includes(t.status),
              pass: t.status === '已完成',
            }"
            >{{ t.status }}</span
          >
          <progress
            v-if="t.status === '处理中'"
            :value="t.total && t.stage === '导出' ? t.done : undefined"
            :max="t.total || 1"
          />
          <small
            >{{ fmt(t.done) }}
            {{ t.stage === '导出' && t.total ? '/ ' + fmt(t.total) : '' }} 行
            {{ t.errors ? ' · 异常 ' + fmt(t.errors) + ' 行' : '' }}</small
          >
          <small class="bad" v-if="t.stale">账号授权已变更，旧任务不能确认、下载或重试。请核对状态后重新提交。</small>
          <small v-if="t.expired">文件已过期</small
          ><small v-if="t.message">{{ t.message }}</small>
        </div>
        <div class="tools">
          <a
            class="btn"
            v-if="t.downloadable && !offline"
            href="#" @click.prevent="downloadFile(t)"
            ><ArrowDownToLine :size="16" />{{
              t.errors ? '下载错误清单' : '下载文件'
            }}</a
          >
          <button
            class="primary"
            v-if="t.status === '待确认' && !t.stale"
            :disabled="offline || busy"
            @click="choose(t, '确认')"
          >
            核对入账
          </button>
          <button
            class="btn"
            v-if="t.status === '失败' && !t.expired && !t.stale"
            :disabled="offline || busy"
            @click="control(t, '重试')"
          >
            重试
          </button>
          <button
            class="btn"
            v-if="['排队中', '处理中', '待确认'].includes(t.status)"
            :disabled="offline || busy"
            @click="choose(t, '取消')"
          >
            取消任务
          </button>
        </div>
      </article>
      <div class="tools" v-if="more || stack.length > 1">
        <button
          class="btn"
          :disabled="stack.length === 1"
          @click="changePage(false)"
        >
          上一页</button
        >{{ stack.length
        }}<button class="btn" :disabled="!more" @click="changePage(true)">
          下一页
        </button>
      </div>
    </div>
  </section>
</template>
<style scoped>
.transfer,
.panels,
.grid,
label {
  display: grid;
  gap: 14px;
  min-width: 0;
}
.transfer {
  grid-template-columns: minmax(0, 1fr);
  font-size: 14px;
}
.dual,
.grid {
  grid-template-columns: repeat(2, minmax(0, 1fr));
}
.card {
  min-width: 0;
}
h1 {
  font-size: 22px;
}
h2,
.picker,
.tools,
.spread {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}
h2 {
  margin-bottom: 12px;
}
h2 svg,
.picker svg,
.pass,
.hint {
  color: #007e6a;
}
p,
small,
label {
  color: #607487;
  line-height: 1.6;
  font-size: 13px;
}
label {
  gap: 4px;
}
select,
input {
  min-width: 0;
  width: 100%;
}
.picker {
  border: 1px dashed #92bbae;
  background: #f1faf7;
  border-radius: 10px;
  cursor: pointer;
  padding: 20px;
  justify-content: center;
  flex-direction: column;
  margin: 14px 0;
  overflow-wrap: anywhere;
}
article {
  border-top: 1px solid #e4eaef;
  display: grid;
  align-items: center;
  grid-template-columns: 1.2fr 1fr minmax(190px, auto);
  gap: 16px;
  padding: 15px 0;
  overflow-wrap: anywhere;
}
small,
progress {
  display: block;
  margin-top: 4px;
}
progress {
  accent-color: #0e9479;
  width: 95%;
  height: 8px;
}
article .tools {
  justify-content: flex-end;
}
.bad {
  color: #bd3c1f;
}
.confirm {
  border: 1px solid #da9d3d;
}
.confirm input {
  max-width: 340px;
}
@media (max-width: 960px) {
  .dual {
    grid-template-columns: minmax(0, 1fr);
  }
  article {
    grid-template-columns: 1fr 1fr;
  }
  article .tools {
    grid-column: 1/-1;
    justify-content: start;
  }
}
@media (max-width: 560px) {
  .grid {
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
