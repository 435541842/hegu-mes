<script setup lang="ts">
import { ref, computed, watch, onBeforeUnmount, nextTick } from 'vue';
import { RefreshCw, Calculator, Lock, FileText, X } from 'lucide-vue-next';
import { request, terminal, date, fmt, actions, type Row } from './api';
const props = defineProps<{ session: Row; device: string; offline: boolean }>();
const emit = defineEmits(['reload', 'toast', 'batch']);
const data = ref<Row>(),
  month = ref(''),
  page = ref(0),
  history = ref(0),
  loading = ref(false),
  error = ref('');
const op = ref(''),
  dialog = ref<HTMLDialogElement>(),
  form = ref<Row>({}),
  busy = ref(false),
  failure = ref(''),
  retry = ref<Row>();
const can = (key: string) =>
  props.session.can
    ? props.session.can(key)
    : props.session.roleKey === 'admin';
const money = (n?: number) =>
  n == null
    ? '—'
    : n.toLocaleString('zh-CN', { style: 'currency', currency: 'CNY' });
const fields = [
  ['labor', '公共人工'],
  ['depreciation', '设备折旧'],
  ['water', '水费'],
  ['power', '电费'],
];
const allFields = [...fields, ['gas','燃气费'], ['steam','蒸汽费']];
const parts = [
  ['gas','燃气费','#90785a'], ['steam','蒸汽费','#719b70'],
  ['materials', '材料', '#08766b'],
  ['labor', '人工', '#449e9a'],
  ['overhead', '其他制造', '#406493'],
  ['depreciation', '折旧', '#9b7db5'],
  ['water', '水费', '#5fb2d3'],
  ['power', '电费', '#df9c4d'],
];
const summary = computed<Row>(() => data.value?.summary || {});
const stale = computed(
  () =>
    data.value?.expected !== summary.value.batches ||
    (summary.value.batches > 0 &&
      summary.value.pool_revision !== (data.value?.pool?.revision ?? 0)),
);
const warn = computed(() => {
  const d = data.value,
    s = summary.value;
  if (!d) return '';
  if (d.last_closed && d.last_closed.slice(0, 7) > d.month)
    return '已有更晚月份结转，请按月份倒序反结。';
  if (d.locked) return '';
  if (!d.expected) return '本月暂无已结批次。可先登记月度费用。';
  if (d.metered && !d.pool?.energy) return '本月启用了计费表，请先在能源管理确认关联成本。';
  if (stale.value) return '费用或批次已变化，请执行核算后复核。';
  if (s.invalid) return '存在零产出批次，请先核对。';
  if (s.missing)
    return (
      '有 ' +
      s.missing +
      ' 个批次缺少实际成本，请先补齐批号价格、加工费用或分摊依据。'
    );
  if (!(s.actual > 0)) return '结转金额必须大于零。';
  return d.month === d.today ? '本月尚未结束，可试算，次月起可结转。' : '';
});
let token = 0;
async function read() {
  const n = ++token;
  if (props.offline) {
    loading.value = false;
    return;
  }
  loading.value = true;
  error.value = '';
  try {
    const query = new URLSearchParams({
      page: String(page.value),
      history: String(history.value),
    });
    if (month.value) query.set('month', month.value);
    const result = await request('cost-period?' + query);
    if (n === token) {
      month.value = result.month;
      data.value = result;
    }
  } catch (e: any) {
    if (n === token) {
      error.value = e.message;
      data.value = undefined;
    }
  } finally {
    if (n === token) loading.value = false;
  }
}
watch(() => props.offline, read, { immediate: true });
onBeforeUnmount(() => ++token);
function change() {
  page.value = 0;
  history.value = 0;
  data.value = undefined;
  read();
}
function open(k: string) {
  const d = data.value;
  if (!d || props.offline || loading.value || busy.value || !can(k)) return;
  op.value = k;
  failure.value = '';
  retry.value = undefined;
  const pool = d.pool || {};
  form.value = {
    id: crypto.randomUUID(),
    terminal,
    device: props.device,
    note: '',
    ...(k === 'costRun' ? {} : { month: d.month }),
    ...(k === 'costPool'
      ? {
          basis: pool.basis || '产量',
          revision: pool.revision || 0,
          labor: pool.labor ?? 0,
          depreciation: pool.depreciation ?? 0,
          water: pool.water ?? 0,
          power: pool.power ?? 0,
        }
      : k === 'costRun'
        ? {}
        : { run: d.run, revision: d.journal?.revision || 0 }),
  };
  nextTick(() => dialog.value?.showModal());
}
function close() {
  if (!busy.value) {
    dialog.value?.close();
    op.value = '';
    retry.value = undefined;
  }
}
async function submit() {
  const k = op.value,
    body = retry.value || { ...form.value };
  if (!k || !can(k) || busy.value || props.offline) return;
  busy.value = true;
  failure.value = '';
  try {
    const result = await request('actions/' + k, body);
    if (!result.ok || result.id !== body.id) throw Error('回执不完整');
    busy.value = false;
    close();
    emit('toast', result.voucher || actions[k] + '成功');
    emit('reload');
    page.value = 0;
    history.value = 0;
    await read();
  } catch (e: any) {
    if (!e.status || e.status >= 500) {
      retry.value = body;
      failure.value = '回执未确认，请用原操作号重试。';
    } else {
      retry.value = undefined;
      failure.value = e.message;
    }
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <div class="period">
    <div class="spreadline">
      <div class="inlineops">
        <label
          >核算月份
          <input
            aria-label="核算月份"
            type="month"
            v-model="month"
            min="2000-01"
            :max="data?.today"
            @change="change"
            :disabled="busy || loading"
        /></label>
        <button class="btn" @click="read" :disabled="loading || offline">
          <RefreshCw :size="15" />刷新
        </button>
      </div>
      <div class="inlineops" v-if="data">
        <button
          v-if="!data.locked && can('costPool')"
          class="btn"
          @click="open('costPool')"
          :disabled="offline || loading"
        >
          登记分摊费用
        </button>
        <button
          v-if="!data.locked && can('costRun')"
          class="btn"
          @click="open('costRun')"
          :disabled="offline || loading"
        >
          <Calculator :size="15" />执行核算
        </button>
        <button
          v-if="!data.locked && can('costClose')"
          class="primary"
          :disabled="offline || loading || !!warn"
          @click="open('costClose')"
        >
          <Lock :size="15" />月末结转
        </button>
        <button
          v-if="data.locked && can('costReopen')"
          class="btn"
          :disabled="offline || loading || !!warn"
          @click="open('costReopen')"
        >
          反结本月
        </button>
      </div>
    </div>
    <p v-if="error || offline" class="warning">
      {{ offline ? '财务操作须联网，恢复后请刷新。' : error }}
    </p>
    <template v-if="data">
      <article class="panel">
        <div class="spreadline">
          <b
            >{{ data.month }} ·
            {{ data.locked ? '已结转' : data.journal ? '已反结' : '未结转' }}</b
          ><small
            >{{ data.run || '尚未核算' }} · {{ summary.orders }} 张工单 /
            {{ summary.batches }} 个批次</small
          >
        </div>
        <div class="totals">
          <div>
            批次实际成本合计<b>{{ money(summary.actual) }}</b>
          </div>
          <div>
            标准成本<b>{{ money(summary.standard) }}</b>
          </div>
          <div>
            实际减标准<b
              :class="{
                warn:
                  summary.actual > summary.standard && summary.standard != null,
              }"
              >{{
                summary.actual == null || summary.standard == null
                  ? '—'
                  : money(summary.actual - summary.standard)
              }}</b
            >
          </div>
        </div>
        <p v-if="data.maintenance?.jobs" class="eam-period">
          本月验收 {{ data.maintenance.jobs }} 单维修 · 可核算直接费用 {{ money(data.maintenance.confirmed) }}
          · 待核 {{ data.maintenance.incomplete }} 单 · 已估算停机损失 {{ money(data.maintenance.losses) }}
          · 缺费率 {{ data.maintenance.missing_rate }} 单。仅供核对，未自动计入批次成本或凭证。
        </p>
        <template v-if="summary.actual > 0">
          <div class="strip">
            <span
              v-for="[k, label, color] in parts"
              :key="k"
              :style="{
                background: color,
                width: (100 * summary[k]) / summary.actual + '%',
              }"
            ></span>
          </div>
          <div class="legend">
            <span v-for="[k, label, color] in parts" :key="k"
              ><i :style="{ background: color }"></i>{{ label }}
              {{ money(summary[k]) }}</span
            >
          </div>
        </template>
        <p>
          上海自然月 ·
          按结批时间归属。批次合计包含工序间结转，不能作为全厂新增支出。
        </p>
        <p class="warning" v-if="warn">{{ warn }}</p>
        <p v-if="summary.no_standard">
          {{ summary.no_standard }} 个批次缺少标准，无法计算完整标准差异。
        </p>
      </article>
      <article>
        <div class="spreadline">
          <b>本月公共费用</b
          ><strong>{{
            data.pool
              ? data.pool.basis + '分摊 · 第 ' + data.pool.revision + ' 版'
              : '未登记'
          }}</strong>
        </div>
        <div class="figures">
          <div v-for="[k, label] in allFields" :key="k">
            {{ label }}<b>{{ money(data.pool?.[k]) }}</b>
          </div>
        </div>
        <p v-if="data.pool">
          {{ data.pool.actor }} · {{ date(data.pool.created) }} ·
          {{ data.pool.note }}
        </p>
        <p>
          <b v-if="data.pool?.energy">已关联能源费用，计费项目由能源管理更新。</b>只登记尚未计入批次的费用。批次加工费请在「加工费用」维护。试算后核对下方结果再结转。
        </p>
      </article>
      <div class="spreadline">
        <h2>批次分摊明细</h2>
        <a
          v-if="
            session.menu
              ? session.menu('profit')
              : ['viewer', 'admin'].includes(session.roleKey)
          "
          href="#profit"
          >查看产品及订单毛利</a
        >
      </div>
      <p v-if="!data.rows.length" class="blank">本月暂无批次核算结果</p>
      <article v-for="r in data.rows" :key="r.batch" class="batch-cost">
        <div class="spreadline">
          <b>{{ r.batch }} · {{ r.product }}</b
          ><strong>{{ money(r.actual) }}</strong>
        </div>
        <p>
          {{ r.wo }} · 产量 {{ fmt(r.qty) }} · {{ date(r.closed) }} ·
          {{ r.allocation?.basis || '无公共费用' }}
          <span v-if="r.allocation?.total && r.allocation.basis"
            >占比
            {{
              ((r.allocation.weight * 100) / r.allocation.total).toFixed(2)
            }}%</span
          >
        </p>
        <div class="figures">
          <div v-for="[k, label] in allFields" :key="k">
            {{ label }}<b>{{ money(r.allocation?.[k]) }}</b>
          </div>
        </div>
        <div class="spreadline">
          <p>
            材料 {{ money(r.materials) }} · 直接人工 {{ money(r.labor) }} ·
            其他制造 {{ money(r.overhead) }}
          </p>
          <button class="link" @click="emit('batch', r.batch)">
            查看耗用和差异
          </button>
        </div>
      </article>
      <div class="inlineops" v-if="page || data.rowsMore">
        <button
          class="btn"
          :disabled="loading || !page"
          @click="
            page--;
            read();
          "
        >
          上一页</button
        >第 {{ page + 1 }} 页<button
          class="btn"
          :disabled="loading || !data.rowsMore"
          @click="
            page++;
            read();
          "
        >
          下一页
        </button>
      </div>
      <h2>结转与冲销凭证</h2>
      <p v-if="!data.history.length" class="blank">尚无本月凭证</p>
      <article v-for="v in data.history" :key="v.voucher" class="voucher">
        <div class="spreadline">
          <b><FileText :size="15" /> {{ v.kind }} · {{ v.voucher }}</b
          ><strong>{{ money(v.amount) }}</strong>
        </div>
        <p>
          {{ v.actor }} · {{ date(v.created) }} · {{ v.note }} · {{ v.run }}
          <span v-if="v.reversal_of">冲销原凭证 {{ v.reversal_of }}</span>
        </p>
        <details>
          <summary>查看分录</summary>
          <div class="entry"><b>科目</b><b>借方</b><b>贷方</b></div>
          <div v-for="line in v.lines" :key="line.account" class="entry">
            <span>{{ line.account }}</span
            ><span>{{ line.debit ? money(line.debit) : '—' }}</span
            ><span>{{ line.credit ? money(line.credit) : '—' }}</span>
          </div>
          <div class="entry">
            <b>合计</b><b>{{ money(v.amount) }}</b
            ><b>{{ money(v.amount) }}</b>
          </div>
        </details>
      </article>
      <div class="inlineops" v-if="history || data.historyMore">
        <button
          class="btn"
          :disabled="loading || !history"
          @click="
            history--;
            read();
          "
        >
          上一组凭证
        </button>
        <button
          class="btn"
          :disabled="loading || !data.historyMore"
          @click="
            history++;
            read();
          "
        >
          下一组凭证
        </button>
      </div>
    </template>
    <dialog ref="dialog" @cancel.prevent="close">
      <form v-if="op" @submit.prevent="submit">
        <div class="spreadline">
          <h2>{{ actions[op] }}</h2>
          <button
            type="button"
            class="btn"
            aria-label="关闭"
            :disabled="busy"
            @click="close"
          >
            <X :size="16" />
          </button>
        </div>
        <fieldset :disabled="busy || !!retry">
          <template v-if="op === 'costPool'">
            <p>
              {{ month }} ·
              只填写尚未在批次中计入的公共费用，以元为单位。无费用填零。
            </p>
            <label
              >分摊依据<select v-model="form.basis">
                <option>产量</option>
                <option>生产时长</option>
              </select></label
            >
            <label v-for="[k, label] in fields" :key="k"
              >{{ label
              }}<input
                type="number"
                min="0"
                max="100000000"
                step="0.01"
                required
                v-model.number="form[k]"
                :readonly="(k==='power'||k==='water') && data?.pool?.energy?.fees?.[label.slice(0,1)]!=null"
            /></label>
          </template>
          <p v-else-if="op === 'costRun'">
            重算所有已结批次，已结转月份沿用原结转快照。
          </p>
          <p class="warning" v-else-if="op === 'costClose'">
            确认 {{ month }} 的 {{ summary.batches }} 个批次，合计
            {{ money(summary.actual) }}。结转将锁定本月成本并生成凭证。
          </p>
          <p class="warning" v-else>
            反结 {{ month }} 将冲销 {{ data?.journal?.voucher }}，金额
            {{ money(data?.journal?.amount) }}。请核对 ERP
            状态，反结后重新核算。
          </p>
          <label
            >操作说明<input v-model.trim="form.note" required maxlength="200"
          /></label>
        </fieldset>
        <p class="warning" v-if="failure">{{ failure }}</p>
        <button type="submit" class="primary" :disabled="offline || busy">
          {{ retry ? '原单重试' : actions[op] }}
        </button>
      </form>
    </dialog>
  </div>
</template>
<style scoped src="./desk.css"></style>
<style scoped>
.period {
  font-variant-numeric: tabular-nums;
  overflow-wrap: anywhere;
}
.panel {
  border-top: 4px solid #067868;
}
.totals {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 12px;
  margin: 20px 0;
  color: #65758a;
}
.totals b {
  display: block;
  color: #163249;
  font-size: 24px;
  margin-top: 8px;
}
.totals b.warn {
  color: #bb4d1f;
}
.strip {
  display: flex;
  height: 12px;
  border-radius: 8px;
  overflow: hidden;
  background: #eff3f7;
}
.legend {
  display: flex;
  gap: 10px 18px;
  flex-wrap: wrap;
  margin: 14px 0;
  font-size: 13px;
}
.legend i {
  display: inline-block;
  width: 9px;
  height: 9px;
  margin-right: 5px;
  border-radius: 50%;
}
.entry {
  display: grid;
  grid-template-columns: 1.25fr 1fr 1fr;
  gap: 6px;
  padding: 10px 0;
  border-bottom: 1px solid #e2e9ef;
}
.entry :not(:first-child) {
  text-align: right;
}
.period h2 {
  font-size: 17px;
  margin-top: 14px;
}
summary {
  cursor: pointer;
  color: #087569;
  margin-top: 10px;
}
a {
  color: #087569;
}
fieldset {
  display: grid;
  gap: 12px;
  border: 0;
  padding: 12px 0;
  min-width: 0;
}
fieldset input,
fieldset select {
  width: 100%;
  min-width: 0;
}
@media (max-width: 680px) {
  .totals {
    grid-template-columns: repeat(2, minmax(0, 1fr));
    font-size: 13px;
  }
  .totals b {
    font-size: 18px;
  }
  .totals > div:first-child {
    grid-column: 1/-1;
  }
  .entry {
    font-size: 12px;
  }
}
</style>
