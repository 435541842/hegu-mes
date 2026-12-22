<script setup lang="ts">
import { ref, computed } from 'vue';
import { request, terminal, type Row } from './api';
import {
  parse,
  businessExample,
  businessFields,
  businessColumns,
  download,
} from './excel';
import { Upload, Download, FileCheck2 } from 'lucide-vue-next';
const props = defineProps<{
  offline: boolean;
  today: string;
  device: string;
}>();
const emit = defineEmits(['back', 'reload','large']);
const items = ref<Row[]>([]),
  errors = ref<Row[]>([]),
  busy = ref(false),
  message = ref(''),
  valid = ref(false),
  note = ref(''),
  filter = ref(false),
  fileName = ref(''),
  done = ref(''),
  page = ref(0);
let id = '',
  payload: Row | undefined;
const issue = computed(
  () => new Map(errors.value.map((e) => [e.index, e.message])),
);
const rows = computed(() =>
  items.value
    .map((r, i) => ({ ...r, problem: issue.value.get(i) }) as Row)
    .filter((r) => !filter.value || r.problem),
);
const summary = computed(() =>
  ['客户', '供应商', '期初库存', '计划工单'].map((kind) => ({
    kind,
    n: items.value.filter((i) => i.kind === kind).length,
  })),
);
async function pick(e: Event) {
  const el = e.target as HTMLInputElement;
  const file = el.files?.[0];
  el.value = '';
  if (!file || busy.value) return;
  items.value = [];
  valid.value = false;
  message.value = '';
  done.value = '';
  note.value = '';
  fileName.value = file.name;
  errors.value = [];
  page.value = 0;
  filter.value = false;
  payload = undefined;
  busy.value = true;
  try {
    items.value = await parse(file, true);
    id = crypto.randomUUID();
  } catch (e: any) {
    message.value = e.message;
  } finally {
    busy.value = false;
  }
  if (items.value.length) await check();
}
async function check() {
  if (busy.value || props.offline) return;
  valid.value = false;
  busy.value = true;
  message.value = '';
  page.value = 0;
  try {
    const r = await request('business-preview', {
      items: items.value,
      device: props.device,
    });
    if (r.count !== items.value.length || !Array.isArray(r.errors))
      throw Error('预检结果不完整');
    errors.value = r.errors;
    filter.value = !!errors.value.length;
    valid.value = !filter.value;
  } catch (e: any) {
    message.value = e.message;
  } finally {
    busy.value = false;
  }
}
async function submit() {
  if (!valid.value || busy.value || !note.value || props.offline || done.value)
    return;
  busy.value = true;
  message.value = '';
  payload ??= {
    id,
    terminal,
    device: props.device,
    items: items.value,
    note: note.value,
  };
  try {
    const r = await request('actions/businessImport', payload);
    if (r.id !== id || r.count !== items.value.length) throw Error();
    done.value = '已导入 ' + r.count + ' 行 · 操作号 ' + id;
    valid.value = false;
    emit('reload');
  } catch (e: any) {
    if ([403, 409, 422].includes(e.status)) {
      valid.value = false;
      payload = undefined;
      message.value = e.message;
    } else
      message.value =
        '提交结果待核对，请保留本页并使用原操作号重试。操作号 ' + id;
  } finally {
    busy.value = false;
  }
}
function exportErrors() {
  download('业务导入错误', [
    ['原行号', '原因', ...businessColumns],
    ...errors.value.map((e) => [
      items.value[e.index].row,
      e.message,
      ...businessFields.map((k) => items.value[e.index][k]),
    ]),
  ]);
}
</script>
<template>
  <section class="business">
    <div class="spread">
      <h1>业务数据导入</h1>
      <button class="btn" @click="emit('back')">返回档案</button>
    </div>
    <div class="card padded">
      <div class="spread"><h2>准备 Excel 文件</h2><button class="btn" @click="emit('large')">大文件导入 · 最多 50 万行</button></div>
      <p>
        先在物料与配方中建档。模板含示例，请替换全部样例。日期用
        YYYY-MM-DD，批号和编码按文本填写，数量使用档案单位，工单按箱。期初库存会增加仓库余额，不能重复录入已收货批号。
      </p>
      <div class="tools">
        <button class="btn" @click="businessExample(today)">
          <Download :size="16" />业务模板
        </button>
        <label class="btn"
          ><Upload :size="16" />选择工作簿<input
            type="file"
            accept=".xlsx"
            hidden
            @change="pick"
            :disabled="busy || offline" /></label
        ><small>{{ fileName || '最多 1000 行 · 2 MB' }}</small>
      </div>
    </div>
    <p v-if="offline || message" class="warning">
      {{ offline ? '仅限厂内联网导入' : message }}
    </p>
    <div v-if="items.length" class="card padded">
      <div class="spread">
        <h2>整表预检 · {{ items.length }} 行</h2>
        <div class="tools">
          <button
            v-if="!done && !valid"
            class="btn"
            :disabled="offline || busy"
            @click="check"
          >
            重新预检</button
          ><button class="btn" v-if="errors.length" @click="exportErrors">
            导出错误清单
          </button>
        </div>
      </div>
      <div class="totals">
        <span v-for="t in summary"
          >{{ t.kind }} <b>{{ t.n }}</b></span
        >
      </div>
      <p class="warning" v-if="errors.length">
        {{ errors.length }} 行有误，整表未导入。修正原文件后重新选择。<label
          ><input
            type="checkbox"
            v-model="filter"
            @change="page = 0"
          />仅看错误</label
        >
      </p>
      <p v-if="done || valid" class="ok">
        <FileCheck2 :size="17" />
        {{ done || '预检通过，尚未写入。请核对明细后提交。' }}
      </p>
      <form class="tools" v-if="valid" @submit.prevent="submit">
        <input
          v-model.trim="note"
          maxlength="200"
          required
          placeholder="来源单据或导入说明"
          :readonly="!!payload"
        /><button class="primary" :disabled="busy || offline || !note">
          {{ payload ? '按原操作号重试' : '确认整表导入' }}
        </button>
      </form>
      <div class="scroll">
        <table>
          <thead>
            <tr>
              <th>行号</th>
              <th>检查</th>
              <th v-for="t in businessColumns">{{ t }}</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="r in rows.slice(page * 50, page * 50 + 50)" :key="r.row">
              <td>{{ r.row }}</td>
              <td :class="{ dangertext: r.problem }">
                {{
                  r.problem ||
                  (done ? '已入账' : valid || errors.length ? '通过' : '待检查')
                }}
              </td>
              <td v-for="k in businessFields">{{ r[k] || '—' }}</td>
            </tr>
          </tbody>
        </table>
      </div>
      <div v-if="rows.length > 50" class="tools">
        <button class="btn" @click="page--" :disabled="page === 0">
          上一页</button
        >{{ page + 1 }} / {{ Math.ceil(rows.length / 50)
        }}<button
          class="btn"
          @click="page++"
          :disabled="(page + 1) * 50 >= rows.length"
        >
          下一页
        </button>
      </div>
    </div>
    <p v-if="busy" role="status">服务器处理中，请勿关闭页面</p>
  </section>
</template>
<style scoped>
.business {
  font-size: 14px;
  overflow-wrap: anywhere;
  min-width: 0;
}
.card,
.tools,
.scroll {
  margin-top: 14px;
}
.spread,
.tools,
.totals,
.ok {
  display: flex;
  gap: 12px;
  align-items: center;
  flex-wrap: wrap;
}
p {
  line-height: 1.7;
  color: #54687b;
}
.totals {
  background: #f3f7fa;
  padding: 16px;
  border-radius: 10px;
  margin-top: 12px;
}
.totals b {
  font-size: 18px;
}
.ok {
  color: #087466;
}
input {
  width: auto;
  max-width: 100%;
}
h1 {
  font-size: 22px;
}
</style>
