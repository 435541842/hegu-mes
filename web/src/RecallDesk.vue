<script setup lang="ts">
import { ref, computed, watch } from 'vue';
import { request, terminal, date, type Row, actions } from './api';
import { download } from './excel';
import { ShieldAlert, Download } from 'lucide-vue-next';
const props = defineProps<{
  session: Row;
  device: string;
  batches: Row[];
  shipments: Row[];
  paged?: boolean;
  offline: boolean;
  clock?: string;
  initial: string;
}>();
const emit = defineEmits(['back', 'lookup', 'toast', 'reload']);
const rows = ref<Row[]>([]),
  chosen = ref(props.initial),
  mode = ref('处理中'),
  edit = ref<Row>(),
  note = ref(''),
  qty = ref<number>(),
  error = ref(''),
  busy = ref(false),
  stale = ref(true);
const eligible = computed(() =>
  props.batches.filter((b) => b.state !== '生产中' && !b.rules?.wipMaterial),
);
const batch = computed(() =>
  eligible.value.find((b) => b.code === chosen.value),
);
const active = (r: Row) => ['召回中', '隔离中'].includes(r.status);
const visible = computed(() =>
  rows.value.filter((r) =>
    chosen.value
      ? r.batch === chosen.value
      : mode.value === '全部' || active(r),
  ),
);
const deliveries = computed(() =>
  props.shipments.filter((s) => s.batch === chosen.value),
);
const can = (code: string) => !props.session.can || props.session.can(code);
const quality = computed(
  () =>
    props.session.onsite &&
    ['admin', 'qc', 'custom'].includes(props.session.roleKey),
);
const warehouse = computed(
  () =>
    props.session.onsite &&
    ['admin', 'warehouse', 'custom'].includes(props.session.roleKey),
);
const blocked = computed(() => busy.value || props.offline || stale.value);
const pending = (s: Row) => s.qty - s.recovered - s.disposed;
const remaining = (r: Row) =>
  r.deliveries.reduce((n: number, s: Row) => n + pending(s), 0);
let token = 0;
async function load() {
  const n = ++token;
  if (props.offline) {
    stale.value = true;
    return;
  }
  try {
    const data = await request('recalls');
    if (n === token) {
      rows.value = data;
      stale.value = false;
    }
  } catch {
    if (n === token) stale.value = true;
  }
}
watch(() => [props.clock, props.offline], load, { immediate: true });
function open(action: string, r?: Row, s?: Row) {
  edit.value = {
    action,
    id: crypto.randomUUID(),
    batch: r?.batch || chosen.value,
    recall: r?.id,
    revision: r?.revision,
    slip: s?.slip,
    customer: s?.customer,
    limit: s ? pending(s) : r?.onsite,
  };
  qty.value = undefined;
  note.value = '';
  error.value = '';
}
async function submit() {
  if (blocked.value || !edit.value) return;
  const { action, id, batch, recall, revision, slip } = edit.value;
  busy.value = true;
  error.value = '';
  try {
    await request('actions/' + action, {
      id,
      batch,
      device: props.device,
      terminal,
      recall,
      revision,
      slip,
      note: note.value,
      qty: qty.value,
    });
    emit('toast', actions[action] + '已记录');
    edit.value = undefined;
    emit('reload');
  } catch (e: any) {
    error.value = e.message || '请刷新后核对处理结果';
  } finally {
    await load();
    busy.value = false;
  }
}
function exportRecord(r: Row) {
  download('成品召回-' + r.batch, [
    [
      '成品批号',
      '状态',
      '发起人',
      '发起时间',
      '原因',
      '总箱数',
      '未发箱数',
      '厂内核实人',
      '隔离凭证',
    ],
    [
      r.batch,
      r.status,
      r.opened_by,
      r.opened_at,
      r.reason,
      r.qty,
      r.onsite,
      r.isolated_by,
      r.isolation,
    ],
    [
      '客户',
      '出货单',
      '已发',
      '通知人',
      '通知时间',
      '通知凭证',
      '已回收',
      '客户处置',
      '待核销',
    ],
    ...r.deliveries.map((s: Row) => [
      s.customer,
      s.slip,
      s.qty,
      s.notified_by,
      s.notified_at,
      s.evidence,
      s.recovered,
      s.disposed,
      pending(s),
    ]),
    ['序号', '时间', '经手人', '动作', '箱数', '凭证或说明'],
    ...r.history.map((h: Row) => [
      h.revision,
      h.at,
      h.actor,
      actions[h.action],
      h.qty,
      h.note,
    ]),
  ]);
}
</script>
<template>
  <section class="recalls">
    <div class="spread">
      <h1><ShieldAlert :size="22" /> 成品隔离与召回</h1>
      <button class="btn" @click="emit('back')">返回质检</button>
    </div>
    <p>
      在产风险先停线并冻结物料。结批后按成品批号隔离，已发客户须由现场人员另行通知。
    </p>
    <div class="card padded">
      <div class="tools">
        <select v-model="chosen" aria-label="成品批号" :disabled="!!edit">
          <option value="">所有成品批号</option>
          <option v-for="b in eligible" :value="b.code">
            {{ b.code }} · {{ b.product }} · {{ b.recall || b.state }}
          </option>
        </select>
        <select v-if="!chosen" v-model="mode" aria-label="召回状态">
          <option>处理中</option>
          <option>全部</option>
        </select>
        <button class="btn" @click="load">刷新</button>
        <button class="link" v-if="chosen" @click="emit('lookup', chosen)">
          批次追溯
        </button>
        <button
          :disabled="blocked || !!edit"
          class="primary"
          v-if="batch && !batch.recall && quality && can('recallHold')"
          @click="open('recallHold')"
        >
          发起隔离
        </button>
      </div>
      <p v-if="batch">
        生产 {{ batch.qty }} 箱 · 未发 {{ batch.qty - batch.shipped }} 箱 · 已发
        {{ batch.shipped }} 箱
        {{
          paged ? '· 隔离后核对全部出货单' : ' / ' + deliveries.length + ' 单'
        }}
      </p>
      <small v-if="!eligible.length">暂无已结批成品</small>
    </div>
    <p v-if="stale || offline" class="warning">
      召回清单未更新，请联网核对。紧急情况请同时通知现场停发。
    </p>
    <div v-if="edit" class="mask" @click.self="!busy && (edit = undefined)">
      <form class="card dialog" @submit.prevent="submit">
        <h2>{{ actions[edit.action] }} · {{ edit.batch }}</h2>
        <p v-if="edit.slip">{{ edit.customer }} · {{ edit.slip }}</p>
        <p v-if="edit.action === 'recallConfirm'" class="warning">
          确认后永久停发本批次。请复核风险依据与客户范围。
        </p>
        <p v-if="edit.action === 'recallClear'" class="warning">
          排除风险后将解除本次隔离，原质检要求仍生效。
        </p>
        <p v-if="edit.action === 'recallHold'">
          隔离立即拦截入库、放行及出货。请同步通知现场清点并暂停已提交的打印任务。
        </p>
        <p v-if="edit.action === 'recallClose'">
          请核验全部凭证，记录厂内及回收品最终处置。结案后仍禁止发货。
        </p>
        <label
          v-if="
            ['recallReceive', 'recallDispose', 'recallIsolate'].includes(
              edit.action,
            )
          "
          >{{
            edit.action === 'recallIsolate' ? '厂内实物箱数' : '本次核销箱数'
          }}
          · 应核 {{ edit.limit }} 箱
          <input
            type="number"
            v-model.number="qty"
            :min="edit.action === 'recallIsolate' ? 0 : 1"
            :max="edit.limit"
            step="1"
            required
        /></label>
        <label
          >原因或凭证编号<input v-model.trim="note" required maxlength="200"
        /></label>
        <p v-if="error" role="alert" class="dangertext">{{ error }}</p>
        <div class="tools">
          <button class="primary" :disabled="blocked || !note">确认记录</button
          ><button
            type="button"
            class="btn"
            :disabled="busy"
            @click="edit = undefined"
          >
            取消
          </button>
        </div>
      </form>
    </div>
    <article class="card padded" v-for="r in visible" :key="r.id">
      <div class="spread">
        <div>
          <button class="link" @click="emit('lookup', r.batch)">
            {{ r.batch }}
          </button>
          <span :class="['pill', active(r) ? 'danger' : '']">{{
            r.status
          }}</span>
        </div>
        <button
          class="btn"
          @click="exportRecord(r)"
          :disabled="stale || offline"
        >
          <Download :size="15" />导出记录
        </button>
      </div>
      <p>{{ r.reason }} · {{ r.opened_by }} · {{ date(r.opened_at) }}</p>
      <div class="figures">
        <span
          >厂内未发 <b>{{ r.onsite }}</b> 箱 ·
          {{ r.isolated_by ? '已核实' : '未核实' }}</span
        ><span
          >已发 <b>{{ r.shipped }}</b> 箱</span
        ><span v-if="r.status !== '已排除'"
          >待核销 <b>{{ remaining(r) }}</b> 箱</span
        >
      </div>
      <div class="tools" v-if="r.status === '隔离中'">
        <template
          v-if="
            (can('recallConfirm') || can('recallClear')) &&
            quality &&
            session.user !== r.opened_by
          "
          ><button
            v-if="can('recallConfirm')"
            class="primary"
            :disabled="blocked"
            @click="open('recallConfirm', r)"
          >
            确认召回</button
          ><button
            v-if="can('recallClear')"
            class="btn"
            :disabled="blocked"
            @click="open('recallClear', r)"
          >
            排除风险
          </button></template
        >
        <small v-else>等待另一位质检员或管理员复核</small>
      </div>
      <div class="tools" v-if="r.status === '召回中'">
        <button
          v-if="warehouse && can('recallIsolate') && !r.isolated_by"
          class="btn"
          :disabled="blocked"
          @click="open('recallIsolate', r)"
        >
          核对厂内隔离
        </button>
        <button
          v-if="
            quality && can('recallClose') && r.confirmed_by !== session.user
          "
          class="primary"
          :disabled="blocked || !r.isolated_by || remaining(r) > 0"
          @click="open('recallClose', r)"
        >
          复核结案
        </button>
        <small v-if="session.user === r.confirmed_by"
          >结案须由其他质检员或管理员复核</small
        >
      </div>
      <div v-for="s in r.deliveries" class="delivery" :key="s.slip">
        <b>{{ s.customer }}</b> · {{ s.slip }} · {{ s.qty }} 箱
        <p>
          {{
            s.notified_at
              ? '已登记通知 · ' + s.notified_by + ' · ' + s.evidence
              : '未登记通知'
          }}
          · 已回收 {{ s.recovered }} · 客户处置 {{ s.disposed }}
        </p>
        <div v-if="warehouse && r.status === '召回中'" class="tools">
          <button
            v-if="!s.notified_at && can('recallNotify')"
            class="btn"
            :disabled="blocked"
            @click="open('recallNotify', r, s)"
          >
            登记通知
          </button>
          <template v-else-if="pending(s) > 0"
            ><button
              v-for="a in ['recallReceive', 'recallDispose'].filter(can)"
              class="btn"
              :disabled="blocked"
              @click="open(a, r, s)"
            >
              {{ actions[a] }}
            </button></template
          >
        </div>
      </div>
      <details>
        <summary>处置记录 · {{ r.history.length }} 条</summary>
        <p v-for="h in r.history" :key="h.revision">
          {{ date(h.at) }} · {{ h.actor }} · {{ actions[h.action] }}
          {{ h.qty ? h.qty + ' 箱' : '' }} · {{ h.note }}
        </p>
      </details>
    </article>
    <div v-if="!stale && !visible.length" class="card empty">
      当前范围暂无隔离或召回记录
    </div>
  </section>
</template>
<style scoped>
.recalls {
  font-size: 14px;
  overflow-wrap: anywhere;
}
h1,
.figures,
.spread,
.tools {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}
h1 {
  font-size: 20px;
  margin: 0;
}
.card {
  margin-top: 14px;
}
p {
  line-height: 1.6;
  color: #54687b;
  margin: 12px 0;
}
.figures {
  padding: 14px;
  background: #f3f7fa;
  border-radius: 9px;
  gap: 18px;
}
.figures b {
  font-size: 20px;
}
.tools,
details {
  margin-top: 12px;
}
select {
  max-width: 100%;
  width: auto;
}
.delivery {
  margin-top: 14px;
  padding-top: 14px;
  border-top: 1px solid #dce5ea;
}
summary {
  cursor: pointer;
  color: #047765;
}
.mask {
  background: #0b203c99;
  inset: 0;
  position: fixed;
  z-index: 120;
  display: grid;
  place-items: center;
  padding: 14px;
}
.dialog {
  width: min(100%, 470px);
  padding: 22px;
  max-height: 90vh;
  overflow: auto;
}
label {
  display: block;
  margin-top: 14px;
}
input {
  width: 100%;
  margin-top: 6px;
}
</style>
