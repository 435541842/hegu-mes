<script setup lang="ts">
import { ref, computed, watch, onBeforeUnmount } from 'vue';
import {
  Bell,
  RefreshCw,
  X,
  CheckCheck,
  Search,
  ChevronRight,
  ChevronLeft,
  Inbox,
  ClipboardCheck,
  Boxes,
  Truck,
  FileSpreadsheet,
} from 'lucide-vue-next';
import { request, type Row } from './api';
const props = defineProps<{ offline: boolean; attention: boolean }>();
const emit = defineEmits<{ open: []; go: [item: Row] }>();
const panel = ref<HTMLDialogElement>(),
  board = ref<Row>(),
  busy = ref(false),
  error = ref('');
const category = ref(''),
  filter = ref(''),
  page = ref(0),
  input = ref(''),
  query = ref('');
const types: Record<string, string> = {
  workflow: '流程审批',
  result: '审批结果',
  purchase: '采购业务',
  stock: '库存预警',
  mdm:'主数据审批',
  ebr:'批记录',
  sop:'作业指导',
  eam:'设备维保',
  andon:'安灯呼叫',
  linecase:'停线处置',
  freeze:'现场冻结',
  operations:'运维告警',
  automation:'自动化通知',
  analytics:'报表订阅',
  transfers: '文件任务',
};
const icons: Record<string, typeof Bell> = {
  workflow: ClipboardCheck,
  result: CheckCheck,
  purchase: Truck,
  stock: Boxes,
  mdm: ClipboardCheck,
  ebr: ClipboardCheck,
  sop: ClipboardCheck,
  eam: ClipboardCheck,
  andon: Bell,
  linecase: ClipboardCheck,
  freeze: ClipboardCheck,
  operations: Bell,
  automation: Bell,
  analytics: FileSpreadsheet,
  transfers: FileSpreadsheet,
};
const counters = [
  ['', '全部消息', 'total'],
  ['unread', '未读', 'unread'],
  ['urgent', '紧急', 'urgent'],
];
const unread = computed(
  () => board.value?.items.filter((x: Row) => !x.seen) || [],
);
let seq = 0;
function invalidate() {
  seq++;
  busy.value = false;
  board.value = undefined;
  error.value = '';
}
onBeforeUnmount(invalidate);
watch(
  () => props.offline,
  (offline) => {
    invalidate();
    if (!offline && panel.value?.open) void load();
  },
);
async function load(target = page.value, mark?: Row[], seen = true) {
  if (props.offline || busy.value) return;
  busy.value = true;
  error.value = '';
  const id = ++seq;
  try {
    if (mark)
      await request('messages/read', {
        tokens: mark.map((x) => x.token),
        seen,
      });
    if (id !== seq) return;
    const getPage = (n: number) =>
      request(
        'messages?' +
          new URLSearchParams({
            category: category.value,
            filter: filter.value,
            page: String(n),
            q: query.value,
          }),
      );
    let data = await getPage(target);
    if (id !== seq) return;
    if (target > 0 && !data.items.length) {
      target = Math.max(0, Math.ceil(data.matched / 20) - 1);
      data = await getPage(target);
    }
    if (id !== seq) return;
    page.value = target;
    board.value = data;
    panel.value?.querySelector('.msg-list')?.scrollTo(0, 0);
  } catch (e: any) {
    if (id === seq) {
      error.value = e.message || '消息暂时不可用，请刷新';
      board.value = undefined;
    }
  } finally {
    if (id === seq) busy.value = false;
  }
}
function show() {
  emit('open');
  invalidate();
  page.value = 0;
  filter.value = category.value = input.value = query.value = '';
  panel.value?.showModal();
  void load();
}
function visit(item: Row) {
  if (props.offline || busy.value) return;
  panel.value?.close();
  emit('go', item);
}
</script>

<template>
  <button
    class="plain bell message-trigger"
    title="消息与待办"
    aria-label="消息与待办"
    aria-haspopup="dialog"
    @click="show"
  >
    <Bell :size="19" /><i v-if="attention" title="有待办或预警"></i>
  </button>
  <Teleport to="body">
    <dialog
      ref="panel"
      class="message-center"
      aria-labelledby="message-heading"
      @close="invalidate"
      @keydown.stop
    >
      <div class="msg-heading">
        <div>
          <h2 id="message-heading">消息与待办</h2>
          <small>已读仅作个人标记，业务处理请进入对应单据。</small>
        </div>
        <button
          class="plain"
          aria-label="刷新消息"
          :disabled="busy || offline"
          @click="load()"
        >
          <RefreshCw :size="17" />
        </button>
        <button class="plain" aria-label="关闭消息" @click="panel?.close()">
          <X :size="20" />
        </button>
      </div>
      <div class="msg-count">
        <button
          v-for="[key, label, field] in counters"
          :key="field"
          :aria-label="label"
          :aria-pressed="filter === key"
          :disabled="busy || offline"
          @click="
            filter = key;
            load(0);
          "
        >
          {{ label }}<strong>{{ board?.[field] ?? '—' }}</strong>
        </button>
      </div>
      <form
        class="msg-filter"
        @submit.prevent="
          query = input.trim();
          load(0);
        "
      >
        <select
          aria-label="消息来源"
          v-model="category"
          :disabled="busy || offline"
          @change="load(0)"
        >
          <option value="">全部来源</option>
          <option v-for="(name, key) in types" :key="key" :value="key">
            {{ name }}
          </option>
        </select>
        <label
          ><Search :size="16" /><input
            type="search"
            maxlength="96"
            aria-label="搜索消息"
            placeholder="单号、批次或关键词"
            v-model="input"
            :disabled="busy || offline"
            @search="
              if (!input) {
                query = '';
                load(0);
              }
            "
        /></label>
        <button class="btn" :disabled="busy || offline">查询</button>
      </form>
      <div class="msg-tools">
        <span role="status">{{
          busy ? '正在更新…' : board ? '筛选结果 ' + board.matched + ' 条' : ''
        }}</span>
        <button
          class="link"
          :disabled="!unread.length || busy || offline"
          @click="load(page, unread)"
        >
          <CheckCheck :size="16" />本页标为已读
        </button>
      </div>
      <div class="msg-list" :aria-busy="busy">
        <div v-if="offline || error || !board?.items.length" class="msg-blank">
          <Inbox :size="34" />
          {{
            offline
              ? '离线中，联网后自动刷新消息'
              : error || (busy ? '正在加载消息' : '暂无符合条件的消息')
          }}
        </div>
        <article
          v-for="m in board?.items"
          :key="m.token"
          :class="{ seen: m.seen, urgent: m.urgent }"
        >
          <span class="msg-icon"
            ><component :is="icons[m.category]" :size="19"
          /></span>
          <div class="msg-content">
            <div class="msg-type">
              {{ types[m.category] }}<em v-if="m.urgent">紧急</em
              ><span v-if="!m.seen">未读</span>
            </div>
            <b>{{ m.title }}</b>
            <div class="msg-code">{{ m.code }}</div>
            <small
              >{{ m.detail
              }}<template v-if="m.category !== 'stock'">
                ·
                {{
                  ['transfers', 'result','analytics','automation','mdm','operations'].includes(m.category)
                    ? '更新'
                    : m.category === 'workflow'
                      ? '截止'
                      : '交期'
                }}
                {{
                  new Date(m.due).toLocaleString('zh-CN', {
                    timeZone: 'Asia/Shanghai',
                    dateStyle: 'short',
                    timeStyle: m.category === 'purchase' ? undefined : 'short',
                    hour12: false,
                  })
                }}</template
              ></small
            >
          </div>
          <div class="msg-actions">
            <button class="link" :disabled="busy || offline" @click="visit(m)">
              查看{{
                m.category === 'stock'
                  ? '库存'
                  : m.category === 'transfers'
                    ? '任务'
                    : m.category === 'analytics' ? '报表' : '单据'
              }}<ChevronRight :size="14" />
            </button>
            <button
              class="plain"
              :disabled="busy || offline"
              @click="load(page, [m], !m.seen)"
            >
              {{ m.seen ? '标为未读' : '标为已读' }}
            </button>
          </div>
        </article>
      </div>
      <div class="msg-pages">
        <button
          class="btn"
          aria-label="上一页消息"
          :disabled="!board || !page || busy"
          @click="load(page - 1)"
        >
          <ChevronLeft :size="16" />
        </button>
        {{ page + 1 }} /
        {{ Math.max(1, Math.ceil((board?.matched || 0) / 20)) }}
        <button
          class="btn"
          aria-label="下一页消息"
          :disabled="!board || (page + 1) * 20 >= board.matched || busy"
          @click="load(page + 1)"
        >
          <ChevronRight :size="16" />
        </button>
      </div>
    </dialog>
  </Teleport>
</template>

<style scoped>
.header-right .message-trigger.bell {
  display: inline-flex;
  align-items: center;
  justify-content: center;
}
.message-center {
  width: min(650px, 96vw);
  max-width: 100%;
  height: min(780px, 94dvh);
  max-height: 100%;
  padding: 0;
  border: 0;
  margin: auto;
  border-radius: 18px;
  color: #18354c;
  background: white;
  box-shadow: 0 16px 64px #0e243840;
  overflow: hidden;
  font-size: 14px;
}
.message-center::backdrop {
  background: #0e284566;
  backdrop-filter: blur(3px);
}
.message-center[open] {
  display: flex;
  flex-direction: column;
}
.msg-heading,
.msg-tools,
.msg-pages,
.msg-filter,
.msg-filter label,
.msg-list article,
.msg-type,
.msg-actions,
.message-center button {
  display: flex;
  align-items: center;
  gap: 10px;
}
.msg-heading {
  padding: 22px 24px 18px;
}
.msg-heading > div {
  flex: 1;
}
.msg-heading h2 {
  font-size: 21px;
  margin: 0 0 5px;
}
.message-center small,
.msg-tools,
.msg-pages,
.msg-code,
.msg-type {
  font-size: 12px;
  color: #5a7086;
  line-height: 1.55;
}
.message-center button {
  justify-content: center;
  gap: 4px;
  min-height: 34px;
  font-size: 13px;
  white-space: nowrap;
}
.msg-heading button {
  width: 34px;
}
.msg-count {
  display: grid;
  grid-template-columns: repeat(3, 1fr);
  gap: 10px;
  padding: 0 24px;
}
.msg-count button {
  border: 1px solid #dfe7ef;
  background: #f8fafc;
  color: #4e657b;
  gap: 10px;
  border-radius: 10px;
  padding: 11px 4px;
}
.msg-count strong {
  font-size: 20px;
  font-variant-numeric: tabular-nums;
}
.msg-count button:last-child strong {
  color: #b34a26;
}
.msg-count [aria-pressed='true'] {
  background: #e4f7f2;
  border-color: #0c9682;
  color: #006759;
}
.msg-filter {
  padding: 16px 24px 4px;
}
.msg-filter label,
.msg-filter select {
  height: 38px;
  border: 1px solid #cedae6;
  border-radius: 8px;
  padding: 0 10px;
  font-size: 13px;
  color: #4b657a;
  background: white;
}
.msg-filter label {
  flex: 1;
  min-width: 0;
}
.msg-filter label:focus-within {
  outline: 2px solid #0c9682;
}
.msg-filter input {
  min-width: 0;
  flex: 1;
  border: 0;
  outline: 0;
  height: 34px;
  padding: 0;
  font-size: 13px;
}
.msg-tools {
  justify-content: space-between;
  padding: 2px 24px;
}
.msg-list {
  flex: 1;
  min-height: 0;
  overflow: auto;
  overscroll-behavior: contain;
  border-block: 1px solid #e2e9f1;
}
.msg-list article {
  padding: 15px 24px;
  gap: 14px;
  border-bottom: 1px solid #e8eef4;
}
.msg-list article:last-child {
  border-bottom: 0;
}
.msg-icon {
  display: grid;
  place-items: center;
  width: 38px;
  height: 38px;
  background: #e8f7f3;
  border-radius: 11px;
  color: #00836e;
}
.urgent .msg-icon,
.msg-type em {
  background: #fff0e7;
  color: #b23d1d;
}
.msg-type em {
  font-style: normal;
  padding: 0 6px;
  border-radius: 5px;
}
.msg-type span {
  color: #007c69;
}
.msg-type span:before {
  content: '';
  display: inline-block;
  width: 6px;
  height: 6px;
  background: #0cae91;
  border-radius: 50%;
  margin-right: 5px;
}
.msg-content {
  flex: 1;
  min-width: 0;
  overflow-wrap: anywhere;
}
.msg-content b {
  display: block;
  margin: 5px 0 2px;
  font-size: 15px;
}
.seen {
  background: #f8fafc;
}
.seen b {
  font-weight: 500;
  color: #546a80;
}
.msg-actions {
  flex-direction: column;
  gap: 3px;
}
.msg-actions .plain {
  font-size: 12px;
  color: #5b7187;
}
.msg-blank {
  display: grid;
  justify-items: center;
  gap: 12px;
  padding: 42px 16px;
  color: #657b90;
}
.msg-pages {
  justify-content: center;
  padding: 10px;
}
@media (max-width: 560px) {
  .message-center {
    height: 100dvh;
    width: 100%;
    border-radius: 0;
  }
  .msg-heading,
  .msg-list article {
    padding: 14px;
  }
  .msg-list article {
    align-items: start;
    gap: 8px;
  }
  .msg-heading h2 {
    font-size: 18px;
  }
  .msg-count,
  .msg-filter,
  .msg-tools {
    padding-inline: 14px;
    gap: 6px;
  }
  .msg-count button {
    flex-direction: column;
    padding: 6px;
    gap: 2px;
  }
  .msg-filter select,
  .msg-filter label {
    padding: 0 6px;
    gap: 4px;
  }
  .msg-icon {
    display: none;
  }
  .message-center button {
    min-height: 40px;
  }
}
</style>
