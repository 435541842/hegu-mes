<script setup lang="ts">
import {
  defineAsyncComponent,
  ref,
  computed,
  onMounted,
  onBeforeUnmount,
  nextTick,
  watch,
} from 'vue';
import {
  ChartColumn,
  Search,
  SlidersHorizontal,
  Columns3,
  Bookmark,
  ArrowLeft,
  ArrowRight,
  ArrowUpDown,
  X,
  Settings2,
} from 'lucide-vue-next';
import { request, ApiError, type Row } from './api';
import DeskLayout from './DeskLayout.vue';
const ReportStudio=defineAsyncComponent(()=>import('./ReportStudio.vue'))
const delivery=ref('')
const props = defineProps<{
  menus: Row[];
  all: Row[];
  lines: Row[];
  offline: boolean;
  page: string;
}>();
const desk = defineModel<Row>('desk', { required: true });
const emit = defineEmits(['visit', 'toast', 'open']);
const modal = ref<HTMLDialogElement>(),
  text = ref<HTMLInputElement>(),
  mode = ref('query');
const titles: Record<string, string> = {
  orders: '生产工单',
  qc: '生产批次',
  stock: '批次库存',
  purchase: '采购单',
};
const fields: Record<string, string> = {
  kind: '来源',
  code: '编号',
  name: '产品 / 物料',
  status: '状态',
  place: '产线 / 仓区',
  day: '业务日期',
  qty: '数量',
  reference: '关联信息',
};
const statuses: Record<string, string[]> = {
  orders: ['待开工', '生产中', '已完工', '已取消'],
  qc: ['生产中', '已结批', '待放行', '已放行'],
  stock: ['已冻结', '上游冻结', '已过期', '临期', '正常'],
  purchase: [
    '待审批',
    '已批准',
    '部分到货',
    '已收齐',
    '已驳回',
    '已撤销',
    '已关闭',
  ],
};
const dateLabel = computed(
  () =>
    (
      ({
        orders: '计划日',
        qc: '开批日',
        stock: '有效期',
        purchase: '交期',
      }) as Row
    )[form.value.kind] || '业务日期',
);
const initial = (kind = '') => ({
  kind,
  q: '',
  status: '',
  line: null,
  zone: '',
  from: null,
  to: null,
  min: null,
  max: null,
  sort: 'day',
  desc: true,
  page: 0,
});
const form = ref<Row>(initial()),
  columns = ref(Object.keys(fields)),
  visible = ref(false),
  editing = ref(false);
const selected = ref(''),
  name = ref(''),
  error = ref(''),
  conflict = ref(false),
  busy = ref(false),
  results = ref<Row[]>([]),
  more = ref(false);
const prepared = computed(() => ({
  ...form.value,
  from: form.value.from || null,
  to: form.value.to || null,
  min: form.value.min === '' ? null : form.value.min,
  max: form.value.max === '' ? null : form.value.max,
}));
const last = ref(''),
  dirty = computed(() => last.value !== JSON.stringify(prepared.value));
const allowed = computed<string[]>(() => desk.value.kinds || []);
const loaded = computed(() => desk.value.layout != null);
const choices = computed(() =>
  form.value.kind
    ? statuses[form.value.kind]
    : Array.from(new Set(allowed.value.flatMap((k) => statuses[k]))),
);
let generation = 0;
function fail(e: any) {
  error.value = e.message || '无法取得工作台数据';
  conflict.value = e instanceof ApiError && e.status === 409;
}
async function load() {
  const id = ++generation;
  if (props.offline) return;
  busy.value = true;
  error.value = '';
  conflict.value = false;
  try {
    const data = await request('desk');
    if (id !== generation) return;
    desk.value = data;
  } catch (e) {
    if (id === generation) fail(e);
  } finally {
    if (id === generation) busy.value = false;
  }
}
async function search(page = 0) {
  if (props.offline || busy.value || conflict.value || !allowed.value.length)
    return;
  const id = ++generation;
  busy.value = true;
  error.value = '';
  form.value.page = page;
  const criteria = prepared.value;
  results.value = [];
  more.value = false;
  last.value = '';
  try {
    const data = await request('lookup', criteria);
    if (id !== generation) return;
    results.value = data.items;
    more.value = data.more;
    last.value = JSON.stringify(criteria);
    modal.value?.querySelector('.studio-table')?.scrollTo(0, 0);
  } catch (e) {
    if (id === generation) fail(e);
  } finally {
    if (id === generation) busy.value = false;
  }
}
function start(kind = '') {
  selected.value = name.value = '';
  form.value = initial(kind);
  columns.value = Object.keys(fields);
}
function apply(n: string) {
  const v = desk.value.views?.find((x: Row) => x.name === n);
  if (!v) start();
  else {
    name.value = selected.value = v.name;
    columns.value = [...v.columns];
    form.value = { ...v.query };
  }
  editing.value = false;
  void search();
}
async function show(tab = 'query', view = '') {
  emit('open');
  delivery.value=tab==='analytics'?view:''
  mode.value = tab;
  visible.value = editing.value = false;
  results.value = [];
  more.value = false;
  last.value = '';
  start(allowed.value.includes(props.page) ? props.page : '');
  modal.value?.showModal();
  await load();
  if (!modal.value?.open || error.value || tab !== 'query') return;
  applyDefault(view);
}
function applyDefault(view = '') {
  if (view) apply(view);
  else void search();
  nextTick(() => text.value?.focus());
}
function close() {
  modal.value?.close();
}
function visit(r: Row) {
  if (props.offline || busy.value || dirty.value) return;
  close();
  emit('visit', r);
}
function sort(key: string) {
  if (form.value.sort === key) form.value.desc = !form.value.desc;
  else {
    form.value.sort = key;
    form.value.desc = false;
  }
  void search();
}
function toggle(k: string) {
  columns.value = columns.value.includes(k)
    ? columns.value.filter((x) => x !== k)
    : [...columns.value, k];
}
function move(i: number, d: number) {
  const c = columns.value;
  c.splice(i + d, 0, ...c.splice(i, 1));
}
async function save(payload: Row, notice = '布局已保存') {
  if (busy.value || props.offline || conflict.value) return;
  busy.value = true;
  error.value = '';
  const id = ++generation;
  try {
    const data = await request('desk', payload);
    if (id !== generation) return;
    desk.value = data;
    if (mode.value === 'layout') close();
    else selected.value = name.value;
    emit('toast', notice);
  } catch (e) {
    if (id === generation) fail(e);
  } finally {
    if (id === generation) busy.value = false;
  }
}
function changeView(remove = false) {
  const n = name.value.trim();
  const current = desk.value.views as Row[];
  const found = current.some((v) => v.name === n);
  if (!n || (remove && !found)) return;
  if (
    (remove || found) &&
    !confirm((remove ? '删除' : '更新') + '查询方案「' + n + '」？')
  )
    return;
  const views = current.filter((v) => v.name !== n);
  if (!remove)
    views.push({
      name: n,
      query: { ...prepared.value, page: 0 },
      columns: columns.value,
    });
  name.value = remove ? '' : n;
  void save(
    {
      target: 'self',
      revision: desk.value.revision,
      layout: desk.value.personal ? desk.value.layout : null,
      views,
    },
    remove ? '查询方案已删除' : '查询方案已保存',
  );
}
function keys(e: KeyboardEvent) {
  if (
    (e.metaKey || e.ctrlKey) &&
    e.key === '/' &&
    !document.querySelector('dialog[open],.overlay,.wall')
  ) {
    e.preventDefault();
    void show();
  }
}
watch(
  () => props.offline,
  (off) => {
    if (off) {
      generation++;
      busy.value = false;
      results.value = [];
      desk.value = {};
      close();
    } else void load();
  },
);
onMounted(() => {
  void load();
  window.addEventListener('keydown', keys);
});
onBeforeUnmount(() => {
  generation++;
  window.removeEventListener('keydown', keys);
});
defineExpose({ show });
</script>
<template>
  <button
    class="studio-trigger"
    aria-label="全局高级查询"
    title="全局高级查询  Ctrl /"
    :disabled="offline"
    @click="show()"
  >
    <Search :size="16" /><span>高级查询</span>
  </button>
  <Teleport to="body">
    <dialog
      ref="modal"
      aria-label="查询与布局"
      class="studio"
      @close="mode='query'"
      @keydown.stop
      @cancel="busy && $event.preventDefault()"
    >
      <div class="studio-head">
        <button
          class="plain"
          :disabled="busy"
          :class="{ active: mode === 'query' }"
          @click="show()"
        >
          <Search :size="17" />高级查询
        </button>
        <button
          class="plain"
          :disabled="busy"
          :class="{ active: mode === 'layout' }"
          @click="show('layout')"
        >
          <Settings2 :size="17" />首页布局
        </button>
        <button v-if="allowed.length" class="plain" :disabled="busy" :class="{active:mode==='analytics'}" @click="show('analytics')"><ChartColumn :size="17"/>报表设计</button>
        <button class="plain" aria-label="关闭查询面板" @click="close">
          <X :size="20" />
        </button>
      </div>
      <div v-if="error" class="studio-error" role="alert">
        {{ error }} <button class="link" @click="show(mode)">重新加载</button>
      </div>
      <p v-if="!loaded" class="studio-empty">
        {{ busy ? '正在读取设置…' : '请联网后重新加载' }}
      </p>
      <DeskLayout
        v-else-if="mode === 'layout'"
        :desk="desk"
        :menus="menus"
        :all="all"
        :busy="busy || conflict"
        @save="save"
      />
      <p v-else-if="!allowed.length" class="studio-empty">
        当前岗位没有可查询的业务模块
      </p>
      <ReportStudio v-else-if="mode==='analytics' && !busy && !error" :desk="desk" :lines="lines" :titles="titles" :statuses="statuses" :delivery="delivery"/>
      <div v-else-if="mode!=='analytics'" class="studio-body">
        <form @submit.prevent="search()">
          <div class="studio-search">
            <select
              v-model="form.kind"
              aria-label="业务来源"
              @change="
                form.line = null;
                form.zone = form.status = '';
                search();
              "
              :disabled="busy"
            >
              <option value="">全部来源</option>
              <option v-for="k in allowed" :value="k">{{ titles[k] }}</option>
            </select>
            <label
              ><Search :size="16" /><input
                ref="text"
                v-model.trim="form.q"
                type="search"
                maxlength="96"
                aria-label="查询关键词"
                placeholder="搜索单号、批次、品名或供应商"
            /></label>
            <button class="primary" :disabled="busy || conflict">查询</button>
            <button
              class="btn"
              type="button"
              :disabled="busy"
              @click="
                start();
                search();
              "
            >
              重置
            </button>
          </div>
          <div class="studio-filters">
            <label
              >业务状态<select v-model="form.status">
                <option value="">全部状态</option>
                <option v-for="x in choices">{{ x }}</option>
              </select></label
            >
            <label v-if="['orders', 'qc'].includes(form.kind)"
              >生产线<select v-model="form.line">
                <option :value="null">全部产线</option>
                <option v-for="l in lines" :value="l.id">{{ l.name }}</option>
              </select></label
            >
            <label v-if="['purchase', 'stock'].includes(form.kind)"
              >所属仓区<select v-model="form.zone">
                <option value="">全部仓区</option>
                <option v-for="z in desk.zones">{{ z }}</option>
              </select></label
            >
            <label
              >{{ dateLabel }}起<input type="date" v-model="form.from"
            /></label>
            <label
              >{{ dateLabel }}止<input type="date" v-model="form.to"
            /></label>
            <label
              >最小数量<input
                type="number"
                step="any"
                min="0"
                v-model.number="form.min"
                placeholder="不限"
            /></label>
            <label
              >最大数量<input
                type="number"
                step="any"
                min="0"
                v-model.number="form.max"
                placeholder="不限"
            /></label>
          </div>
        </form>
        <p class="studio-help">
          {{
            form.kind
              ? '日期和数量包含上下限。'
              : '工单按计划日、批次按开批日、库存按有效期、采购按交期。'
          }}数量分别为计划量、批次产量、在库量或采购量，单位随单据显示。
        </p>
        <div class="studio-tools">
          <select
            aria-label="已保存查询"
            v-model="selected"
            :disabled="busy"
            @change="apply(selected)"
          >
            <option value="">我的查询 · {{ desk.views.length }} / 12</option>
            <option v-for="v in desk.views" :value="v.name">
              {{ v.name }}
            </option>
          </select>
          <button
            class="btn"
            :aria-pressed="visible"
            @click="visible = !visible"
          >
            <Columns3 :size="15" />表格列
          </button>
          <button
            class="btn"
            :aria-pressed="editing"
            @click="editing = !editing"
          >
            <Bookmark :size="15" />保存方案
          </button>
        </div>
        <div v-if="visible" class="studio-edit">
          <div
            v-for="k in [
              ...columns,
              ...Object.keys(fields).filter((x) => !columns.includes(x)),
            ]"
          >
            <label
              ><input
                type="checkbox"
                :checked="columns.includes(k)"
                :disabled="k === 'code'"
                @change="toggle(k)"
              />{{ fields[k] }}</label
            >
            <template v-if="columns.includes(k)">
              <button
                class="plain"
                :aria-label="'前移' + fields[k]"
                @click="move(columns.indexOf(k), -1)"
                :disabled="!columns.indexOf(k)"
              >
                <ArrowLeft :size="14" />
              </button>
              <button
                class="plain"
                :aria-label="'后移' + fields[k]"
                @click="move(columns.indexOf(k), 1)"
                :disabled="columns.indexOf(k) === columns.length - 1"
              >
                <ArrowRight :size="14" />
              </button>
            </template>
          </div>
        </div>
        <div v-if="editing" class="studio-edit">
          <input
            aria-label="方案名称"
            placeholder="输入方案名，同名可更新"
            maxlength="32"
            v-model="name"
          />
          <button
            class="primary"
            :disabled="busy || conflict || !name.trim() || dirty"
            @click="changeView()"
          >
            保存当前方案
          </button>
          <button
            v-if="selected && selected === name"
            class="btn"
            :disabled="busy || conflict"
            @click="changeView(true)"
          >
            删除方案
          </button>
          <small>同时保存条件、列和排序。改名可另存。</small>
        </div>
        <div class="studio-page" role="status">
          <span>{{
            busy
              ? '正在读取…'
              : dirty
                ? '条件已变化，请查询或点击列头重新排序'
                : '第 ' +
                  (form.page + 1) +
                  ' 页 · 本页 ' +
                  results.length +
                  ' 条'
          }}</span>
          <button
            class="btn"
            :disabled="busy || dirty || !form.page"
            @click="search(form.page - 1)"
          >
            上一页
          </button>
          <button
            class="btn"
            :disabled="busy || dirty || !more"
            @click="search(form.page + 1)"
          >
            下一页
          </button>
        </div>
        <div class="mobile-sort">
          <select
            v-model="form.sort"
            aria-label="结果排序"
            @change="search()"
            :disabled="busy"
          >
            <option v-for="k in Object.keys(fields)" :value="k">
              {{ fields[k] }}
            </option>
          </select>
          <button class="btn" :disabled="busy" @click="sort(form.sort)">
            {{ form.desc ? '降序 ↓' : '升序 ↑' }}
          </button>
        </div>
        <div class="studio-table">
          <table>
            <thead>
              <tr>
                <th
                  v-for="k in columns"
                  :key="k"
                  :aria-sort="
                    k === form.sort
                      ? form.desc
                        ? 'descending'
                        : 'ascending'
                      : undefined
                  "
                >
                  <button class="plain" :disabled="busy" @click="sort(k)">
                    {{ fields[k]
                    }}<span v-if="k === form.sort">{{
                      form.desc ? '↓' : '↑'
                    }}</span
                    ><ArrowUpDown v-else :size="12" />
                  </button>
                </th>
              </tr>
            </thead>
            <tbody v-if="!dirty">
              <tr v-for="r in results" :key="r.kind + r.code">
                <td v-for="k in columns" :key="k" :data-caption="fields[k]">
                  <button
                    class="link"
                    v-if="k === 'code'"
                    :title="'前往' + titles[r.kind]"
                    @click="visit(r)"
                  >
                    {{ r.code }}
                  </button>
                  <span v-else-if="k === 'kind'" class="studio-kind">{{
                    titles[r.kind]
                  }}</span>
                  <template v-else>{{
                    k === 'qty' ? r.qty + ' ' + r.unit : r[k]
                  }}</template>
                </td>
              </tr>
            </tbody>
          </table>
          <p v-if="!dirty && !results.length" class="studio-empty">
            未找到符合条件的记录
          </p>
        </div>
      </div>
    </dialog>
  </Teleport>
</template>
<style scoped src="./studio.css"></style>
