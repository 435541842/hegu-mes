<script setup lang="ts">
import { ref, computed, watch } from 'vue';
import { ChevronDown, ChevronUp, History } from 'lucide-vue-next';
import { request, fmt, terminal, type Row } from './api';
const props = defineProps<{
  batch: Row;
  device: string;
  offline: boolean;
  cursor?: string;
}>();
const emit = defineEmits(['updated']);
const opened = ref(false),
  kind = ref('feed'),
  query = ref(''),
  search = ref(''),
  items = ref<Row[]>([]),
  cursors = ref<string[]>(['']),
  next = ref(''),
  loading = ref(false),
  busy = ref(false),
  error = ref(''),
  chosen = ref<Row>(),
  qty = ref<number>(),
  note = ref(''),
  saved = ref('');
const feed = computed(() => kind.value === 'feed');
const shown = (x: Row) =>
  new Date(x.occurred_at || x.at).toLocaleString('zh-CN', {
    timeZone: 'Asia/Shanghai',
    hour12: false,
  });
let seq = 0;
async function read() {
  const stamp = ++seq;
  if (!opened.value || props.offline) return;
  loading.value = true;
  try {
    const params = new URLSearchParams({
      kind: kind.value,
      search: search.value,
      before: cursors.value.at(-1) || '',
    });
    const data = await request(
      'corrections/' + encodeURIComponent(props.batch.code) + '?' + params,
    );
    if (stamp !== seq) return;
    items.value = data.items;
    next.value = data.next;
  } catch (e: any) {
    if (stamp === seq) {
      error.value = e.message;
      items.value = [];
    }
  } finally {
    if (stamp === seq) loading.value = false;
  }
}
function reset() {
  chosen.value = undefined;
  cursors.value = [''];
  items.value = [];
  next.value = '';
  error.value = '';
  saved.value = '';
  read();
}
watch([opened, kind], reset);
watch([() => props.offline, () => props.cursor], () => {
  if (!busy.value) read();
});
function choose(r: Row) {
  chosen.value = r;
  qty.value = r.qty;
  note.value = '';
  error.value = '';
  saved.value = '';
}
async function save() {
  const r = chosen.value;
  if (!r || busy.value || props.offline || !note.value.trim()) return;
  busy.value = true;
  error.value = '';
  try {
    const payload = {
      id: crypto.randomUUID(),
      device: props.device,
      terminal,
      batch: props.batch.code,
      original: r.id,
      note: note.value.trim(),
      ...(!feed.value ? { qty: qty.value, revision: r.revision } : {}),
    };
    const res = await request(
      'actions/' + (feed.value ? 'undoFeed' : 'adjustReport'),
      payload,
    );
    if (res.id !== payload.id || !res.ok) throw Error('回执不完整');
    chosen.value = undefined;
    saved.value = feed.value
      ? '投料已撤销，原设备线边余量增加 ' + r.qty + ' ' + (r.weighing?.stockUnit || '件')
      : qty.value === 0
        ? '该笔报工已作废'
        : '报工已改为 ' + qty.value + ' 箱';
    emit('updated');
    await read();
  } catch (e: any) {
    error.value = e.message + '，请核对最新流水';
    await read();
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <section class="card padded corrections">
    <button
      class="spread"
      :aria-expanded="opened"
      :disabled="busy"
      @click="opened = !opened"
    >
      <span class="row"><History :size="18" /><b>投料撤销与报工纠正</b></span
      ><component :is="opened ? ChevronUp : ChevronDown" :size="17" />
    </button>
    <template v-if="opened">
      <p v-if="offline" class="warning">
        纠错需要厂内联网，请恢复连接后核对流水。
      </p>
      <template v-else>
        <p>
          只处理当前在产批次
          {{ batch.code }}。原操作保留，调整原因和数量差额写入操作流水。
        </p>
        <div class="spread controls">
          <div class="switch">
            <button
              v-for="k in ['feed', 'report']"
              :disabled="busy"
              :class="{ active: kind === k }"
              @click="kind = k"
            >
              {{ k === 'feed' ? '扫码投料' : '产量报工' }}
            </button>
          </div>
          <form
            class="row"
            @submit.prevent="
              search = query.trim();
              reset();
            "
          >
            <input
              v-model="query"
              maxlength="100"
              placeholder="批号、设备、账号或操作号"
            /><button class="btn" :disabled="busy">查询</button>
          </form>
        </div>
        <form v-if="chosen" class="edit" @submit.prevent="save">
          <b
            >{{ shown(chosen) }} · {{ chosen.device }} · {{ chosen.actor }} ·
            {{ feed ? chosen.lot : chosen.qty + ' 箱' }}</b
          >
          <small>原操作号 {{ chosen.id }}</small>
          <p v-if="feed">
            <b v-if="chosen.weighing">回补 {{chosen.qty}} {{chosen.weighing.stockUnit}} · </b>请确认这笔物料未实际投入，并把实物放回原设备。仅撤销本次扫码，不改变仓库库存。
          </p>
          <template v-else
            ><label
              >修正后箱数<input
                type="number"
                v-model="qty"
                min="0"
                max="10000000"
                step="1"
                required
            /></label>
            <p v-if="qty === 0" class="dangertext">
              填 0 会作废整笔报工，其报废和散料也将退出汇总。
            </p>
            <p v-else>
              修正后差额
              {{
                qty == null ? '—' : fmt(qty - chosen.qty)
              }}
              箱。保留原报工时间、报废及散料重量。
            </p>
            <p v-if="batch.config.printing === '报工打印'">
              仅可同步调整尚未打开打印窗口的标签任务。
            </p></template
          >
          <label
            >纠正原因<input
              required
              maxlength="200"
              v-model="note"
              placeholder="填写实物核对结果"
          /></label>
          <div class="tools end">
            <button
              type="button"
              class="btn"
              :disabled="busy"
              @click="chosen = undefined"
            >
              取消
            </button>
            <button
              class="primary"
              :disabled="busy || !note.trim() || (!feed && qty === chosen.qty)"
            >
              {{
                feed
                  ? '确认撤销投料'
                  : qty === 0
                    ? '确认作废报工'
                    : '确认修正报工'
              }}
            </button>
          </div>
        </form>
        <p v-if="saved" class="success" role="status">{{ saved }}</p>
        <p v-if="error" class="dangertext">{{ error }}</p>
        <div class="scroll">
          <table>
            <thead>
              <tr>
                <th>时间</th>
                <th>设备 / 账号</th>
                <th>{{ feed ? '物料批号' : '箱数' }}</th>
                <th>状态</th>
                <th>操作</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="r in items" :key="r.id">
                <td>
                  {{ shown(r) }}<small>{{ r.id }}</small>
                </td>
                <td>{{ r.device }} / {{ r.actor }}</td>
                <td>
                  {{ feed ? r.lot : r.qty
                  }}<small v-if="feed && r.weighing">称量 {{r.qty}} {{r.weighing.stockUnit}} · 净量 {{r.weighing.net}} {{r.weighing.unit}}</small><small v-if="!feed && r.qty !== r.original_qty"
                    >原报 {{ r.original_qty }} 箱</small
                  >
                </td>
                <td>
                  {{
                    feed
                      ? r.reversed
                        ? '已撤销'
                        : r.action === 'sync'
                          ? '离线补传'
                          : r.weighing ? '精密称量' : '在线扫码'
                      : r.voided
                        ? '已作废'
                        : r.confirmed
                          ? '已确认'
                          : '待确认'
                  }}
                </td>
                <td>
                  <button
                    v-if="!r.reversed && !r.voided"
                    :disabled="busy || loading"
                    class="link"
                    @click="choose(r)"
                  >
                    {{ feed ? '撤销投料' : '修正报工' }}
                  </button>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
        <p v-if="!items.length" class="empty">
          {{ loading ? '正在查询…' : '暂无匹配记录' }}
        </p>
        <div class="tools end" v-if="cursors.length > 1 || next">
          <button
            class="btn"
            :disabled="busy || loading || cursors.length <= 1"
            @click="
              cursors.pop();
              chosen = undefined;
              read();
            "
          >
            上一页</button
          ><button
            class="btn"
            :disabled="busy || loading || !next"
            @click="
              cursors.push(next);
              chosen = undefined;
              read();
            "
          >
            下一页
          </button>
        </div>
      </template></template
    >
  </section>
</template>
<style scoped>
.corrections > button {
  width: 100%;
  font-size: 16px;
}
.controls {
  margin: 16px 0;
  flex-wrap: wrap;
}
.edit {
  background: #f4f8fa;
  border-radius: 10px;
  padding: 16px;
  margin-bottom: 12px;
}
.edit label,
small {
  display: block;
  margin: 8px 0;
  overflow-wrap: anywhere;
}
.edit input {
  margin-left: 8px;
}
td small {
  font-size: 11px;
  max-width: 190px;
  white-space: normal;
}
.success {
  color: var(--green);
  padding: 12px;
  background: #e6f7ef;
}
</style>
