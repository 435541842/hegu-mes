<script setup lang="ts">
import CostPeriodDesk from './CostPeriodDesk.vue';
import { computed, ref, watch, nextTick, onBeforeUnmount } from 'vue';
import { RefreshCw, Calculator, Search, X, ArrowRight } from 'lucide-vue-next';
import { request, terminal, date, fmt, actions, type Row } from './api';
const p = defineProps<{
  costing: boolean;
  session: Row;
  offline: boolean;
  device: string;
}>();
const emit = defineEmits(['toast', 'reload']);
const tabs = p.costing
  ? [
      [
        'batches',
        '批次成本',
        '核算范围为已结批次。展开查看物料耗用、人工、制造费用和重量损耗。',
      ],
      [
        'orders',
        '工单汇总',
        '仅汇总已结批部分。任一批次缺少成本时，工单对应合计留空。',
      ],
      [
        'stocks',
        '移动均价',
        '按物料汇总仓内及线边未耗数量，排除按单待检及不合格批次。缺价请查批号和上游加工费。',
      ],
      [
        'standards',
        '标准单价',
        '填写每个库存单位的目标成本，与批次配方中的标准用量相乘。',
      ],
      [
        'lots',
        '批号补价',
        '有采购单价时自动沿用。仅补录无单价的外购批号，零价必须明确填写。',
      ],
      [
        'expenses',
        '加工费用',
        '按已结批次填写人工总额、制造费用总额和每单位产出的标准加工费。',
      ],
    ]
  : [
      [
        'payables',
        '应付台账',
        '采购对账一致后确认应付和到期日。付款、退款均为已发生业务的凭证登记。',
      ],
      [
        'aging',
        '供应商账龄',
        '按到期日计算逾期天数。仅统计最新已确认账款，待复核与未确认单据另计。',
      ],
      [
        'journal',
        '收付与发票记录',
        '按登记顺序查看原始凭证。可搜索采购单、供应商、凭证号、业务类型或操作人。',
      ],
    ];
const tab = ref(tabs[0][0]),
  q = ref(''),
  page = ref(0),
  run = ref(''),
  data = ref<Row>({}),
  error = ref(''),
  loading = ref(false);
const rows = computed<Row[]>(() => data.value.rows || []);
const isResult = computed(() =>
  ['stocks', 'batches', 'orders'].includes(tab.value),
);
const kind = computed(
  () =>
    (
      ({ standards: '标准价', lots: '批号价', expenses: '加工费' }) as Record<
        string,
        string
      >
    )[tab.value],
);
const modal = ref<HTMLDialogElement>(),
  form = ref<Row>({}),
  target = ref<Row>({}),
  command = ref(''),
  busy = ref(false),
  failure = ref(''),
  retry = ref<Row>();
const may = (k: string) =>
  p.session.can ? p.session.can(k) : p.session.roleKey === 'admin';
const cash = (n?: number, d = 2) =>
  n == null
    ? '—'
    : '¥' +
      n.toLocaleString('zh-CN', {
        minimumFractionDigits: d,
        maximumFractionDigits: d,
      });
const val = (n?: number) => (n == null ? '—' : fmt(n));
const hints: Record<string, string> = {
  aging: '供应商名称',
  journal: '单号、供应商、类型、凭证号',
  batches: '工单、批次、产品编码',
  orders: '工单号',
  expenses: '工单、批次、产品编码',
  lots: '批号、供应商、物料',
  standards: '物料编码或名称',
  stocks: '物料编码或名称',
};
let ticket = 0,
  timer = 0;
async function read() {
  clearTimeout(timer);
  const n = ++ticket;
  if (p.offline || tab.value === 'period') {
    loading.value = false;
    return;
  }
  loading.value = true;
  try {
    const res = await request(
      (p.costing ? 'costing?' : 'finance?') +
        new URLSearchParams({
          section: tab.value,
          q: q.value,
          run: run.value,
          page: String(page.value),
        }),
    );
    if (n === ticket) {
      data.value = res;
      error.value = '';
    }
  } catch (e: any) {
    if (n === ticket) {
      error.value = e.message;
      data.value = {};
    }
  } finally {
    if (n === ticket) loading.value = false;
  }
}
function schedule() {
  clearTimeout(timer);
  ticket++;
  page.value = 0;
  data.value = { ...data.value, rows: [] };
  timer = window.setTimeout(read, 220);
}
watch([q, run, tab], schedule);
watch(() => p.offline, read, { immediate: true });
onBeforeUnmount(() => {
  clearTimeout(timer);
  ticket++;
});
function select(s: string, filter = '') {
  tab.value = s;
  q.value = filter;
  page.value = 0;
  schedule();
}
function next(n: number) {
  page.value += n;
  read();
}
function open(k: string, r: Row = {}) {
  if (p.offline || !may(k) || busy.value) return;
  target.value = r;
  command.value = k;
  failure.value = '';
  retry.value = undefined;
  const base = {
    id: crypto.randomUUID(),
    terminal,
    device: p.device,
    note: '',
  };
  if (k === 'costRun')
    form.value = { ...base, note: '按当前资料核算已结批成本' };
  else if (k === 'costInput')
    form.value = {
      ...base,
      target: r.target,
      revision: r.revision || 0,
      kind: kind.value,
      price: r.price,
      labor: r.labor,
      overhead: r.overhead,
    };
  else {
    const order = {
      ...base,
      po: r.code,
      statement: r.statement,
      revision: r.revision,
    };
    form.value =
      k === 'postPayable'
        ? { ...order, due: r.due || data.value.today }
        : {
            ...order,
            booked: data.value.today,
            kind:
              k === 'payment'
                ? r.balance > 0
                  ? '付款'
                  : '退款'
                : r.unbilled > 0
                  ? '发票'
                  : '红字',
          };
  }
  nextTick(() => modal.value?.showModal());
}
function close() {
  if (busy.value) return;
  modal.value?.close();
  command.value = '';
  retry.value = undefined;
}
async function save() {
  const k = command.value;
  if (p.offline || !may(k) || busy.value) return;
  const body = retry.value || { ...form.value };
  busy.value = true;
  failure.value = '';
  try {
    const receipt = await request('actions/' + k, body);
    if (!receipt.ok || receipt.id !== body.id) throw Error('回执不完整');
    busy.value = false;
    close();
    if (k === 'costRun') {
      run.value = '';
      select('batches');
      emit('toast', '已核算 ' + receipt.count + ' 个批次');
    } else if(receipt.workflow) emit('toast','已提交流程审批，暂未入账 · '+receipt.workflow);
    else emit('toast', actions[k] + '成功');
    await nextTick();
    await read();
    emit('reload');
  } catch (e: any) {
    if (!e.status || e.status >= 500) {
      retry.value = body;
      failure.value = '回执未确认，请使用原操作号重试。';
    } else {
      retry.value = undefined;
      failure.value = e.message;
    }
  } finally {
    busy.value = false;
  }
}
const max = computed(
  () =>
    (
      ({
        付款: target.value.balance,
        退款: target.value.paid,
        发票: target.value.unbilled,
        红字: target.value.invoiced,
      }) as Row
    )[form.value.kind],
);
const aging = [
  ['upcoming', '未到期'],
  ['age30', '1–30 天'],
  ['age60', '31–60 天'],
  ['age90', '61–90 天'],
  ['oldest', '超过 90 天'],
];
</script>
<template>
  <section class="fin">
    <div class="spreadline">
      <div>
        <h1>{{ costing ? '生产成本' : '采购财务' }}</h1>
        <p>
          {{
            costing
              ? '移动加权计价 · 已结批次 · 人民币'
              : '采购对账、应付和凭证登记 · 人民币'
          }}
        </p>
      </div>
      <div class="inlineops" v-if="tab !== 'period'">
        <button class="btn" :disabled="offline || loading" @click="read">
          <RefreshCw :size="15" />刷新
        </button>
        <button
          v-if="costing && may('costRun')"
          class="primary"
          :disabled="offline || loading"
          @click="open('costRun')"
        >
          <Calculator :size="15" />执行核算
        </button>
      </div>
    </div>
    <div class="switcher">
      <button
        v-for="[id, name] in tabs"
        :key="id"
        :class="{ chosen: tab === id }"
        @click="select(id)"
      >
        {{ name }}
      </button>
      <button
        v-if="costing"
        :class="{ chosen: tab === 'period' }"
        @click="select('period')"
      >
        月度分摊与结转
      </button>
    </div>
    <CostPeriodDesk
      v-if="tab === 'period'"
      :session="session"
      :device="device"
      :offline="offline"
      @toast="emit('toast', $event)"
      @reload="
        run = '';
        emit('reload');
      "
      @batch="
        (b: string) => {
          run = '';
          select('batches', b);
        }
      "
    />
    <template v-else>
      <div class="spreadline">
        <label class="filterbox"
          ><Search :size="16" /><input
            v-model="q"
            type="search"
            :placeholder="hints[tab] || '采购单、供应商、物料'"
            maxlength="100"
        /></label>
        <select v-if="costing && isResult" aria-label="核算版本" v-model="run">
          <option value="">
            最近核算 · {{ data.runs?.[0]?.code || '暂无' }}
          </option>
          <option v-for="v in data.runs" :key="v.code" :value="v.code">
            {{ date(v.created) }} · {{ v.code }}
          </option>
        </select>
      </div>
      <p>{{ tabs.find((t) => t[0] === tab)?.[2] }}</p>
      <p v-if="costing" class="info">
        {{ isResult ? '核算结果保留当时的数据。' : '保存后请重新执行核算。' }}
        缺少资料时显示「—」，请核对批号价、加工费、标准价及配方用量。
      </p>
      <p v-if="offline || error" class="warning">
        {{ offline ? '网络断开，请联网后刷新。' : error }}
      </p>
      <div v-if="!rows.length && !error" class="blank">
        {{
          loading
            ? '正在读取…'
            : costing && isResult && !data.run
              ? '暂无核算结果，请先维护成本资料并执行核算。'
              : '暂无匹配记录'
        }}
      </div>
      <article
        v-for="r in rows"
        :key="
          r.seq ||
          r.batch ||
          r.target ||
          r.code ||
          r.wo ||
          r.supplier ||
          r.material
        "
      >
        <template v-if="tab === 'payables'">
          <div class="spreadline">
            <b>{{ r.supplier }} · {{ r.code }}</b>
            <strong
              :class="{
                warn:
                  !r.current_bill ||
                  r.balance < 0 ||
                  (r.overdue > 0 && r.balance > 0),
              }"
              >{{
                !r.matched
                  ? '待重新对账'
                  : !r.current_bill
                    ? '待确认应付'
                    : r.balance < 0
                      ? '待退款'
                      : !r.balance
                        ? '已付清'
                        : r.overdue > 0
                          ? '逾期 ' + r.overdue + ' 天'
                          : '待付款'
              }}</strong
            >
          </div>
          <p>
            {{ r.name }} · 净认可 {{ val(r.accepted) }} {{ r.unit }} · 最新应核
            {{ cash(r.payable) }} · {{ r.reference || '暂无对账单' }}
            {{ r.due ? ' · 到期 ' + r.due : '' }}
          </p>
          <div class="figures">
            <div>
              已确认应付<b>{{ cash(r.posted) }}</b>
            </div>
            <div>
              净付款<b>{{ cash(r.paid) }}</b>
            </div>
            <div>
              {{ r.balance < 0 ? '应退款' : '待付款'
              }}<b>{{ r.current_bill ? cash(Math.abs(r.balance)) : '—' }}</b>
            </div>
            <div>
              净发票<b>{{ cash(r.invoiced) }}</b>
            </div>
            <div>
              {{ r.unbilled < 0 ? '需红冲' : '未开票'
              }}<b>{{ r.current_bill ? cash(Math.abs(r.unbilled)) : '—' }}</b>
            </div>
          </div>
          <div class="inlineops">
            <button
              v-if="may('postPayable') && r.matched && !r.current_bill"
              :disabled="offline"
              class="primary"
              @click="open('postPayable', r)"
            >
              确认应付
            </button>
            <button
              v-if="may('payment') && r.current_bill"
              :disabled="offline"
              class="btn"
              @click="open('payment', r)"
            >
              登记收付款
            </button>
            <button
              v-if="may('invoice') && r.current_bill"
              :disabled="offline"
              class="btn"
              @click="open('invoice', r)"
            >
              登记发票
            </button>
            <button class="link" @click="select('journal', r.code)">
              查看凭证<ArrowRight :size="14" />
            </button></div
        ></template>
        <template v-else-if="tab === 'aging'">
          <div class="spreadline">
            <b>{{ r.supplier }}</b
            ><strong>待付款 {{ cash(r.outstanding) }}</strong>
          </div>
          <p>
            已确认 {{ r.bills }} 单 · 应付 {{ cash(r.posted) }} · 已付
            {{ cash(r.paid) }} · 待退款 {{ cash(r.refund) }} · 待确认或复核
            {{ r.pending }} 单
          </p>
          <div class="figures">
            <div v-for="[key, title] in aging" :key="key">
              {{ title }}<b>{{ cash(r[key]) }}</b>
            </div>
          </div>
          <button class="link" @click="select('payables', r.supplier)">
            查看应付明细
          </button></template
        >
        <template v-else-if="tab === 'journal'">
          <div class="spreadline">
            <b
              >{{ r.kind === '确认' ? '确认应付' : r.kind }} ·
              {{ r.reference }}</b
            ><strong>{{ cash(r.amount) }}</strong>
          </div>
          <p>
            {{ r.supplier }} · {{ r.po }} · 业务日 {{ r.booked }}
            {{ r.due ? ' · 到期 ' + r.due : '' }}
          </p>
          <p>{{ r.note }} · {{ r.actor }} · {{ date(r.created) }}</p></template
        >
        <template v-else-if="tab === 'orders' || tab === 'batches'">
          <div class="spreadline">
            <b>{{ r.batch || r.wo }} · {{ r.product || r.products }}</b>
            <strong :class="{ warn: r.actual == null }">{{
              r.actual == null ? '实际成本待补' : '实际成本 ' + cash(r.actual)
            }}</strong>
          </div>
          <p>
            {{
              r.batch
                ? r.wo + ' · 结批 ' + date(r.closed)
                : r.batches + ' 个已结批次'
            }}
            · 产量 {{ r.qty }}
          </p>
          <div class="figures">
            <div>
              单位成本<b>{{ cash(r.perunit, 4) }}</b>
            </div>
            <div>
              标准成本<b>{{ cash(r.standard) }}</b>
            </div>
            <div>
              实际减标准<b :class="{ warn: r.variance > 0 }">{{
                cash(r.variance)
              }}</b>
            </div>
            <template v-if="r.detail"
              ><div>
                物料成本<b>{{ cash(r.detail.materials) }}</b>
              </div>
              <div>
                直接人工 / 其他制造<b
                  >{{ cash(r.detail.labor) }} / {{ cash(r.detail.overhead) }}</b
                >
              </div>
              <div v-if="r.detail.allocation">
                分摊人工 / 折旧<b
                  >{{ cash(r.detail.allocation.labor) }} /
                  {{ cash(r.detail.allocation.depreciation) }}</b
                >
              </div>
              <div v-if="r.detail.allocation">
                分摊水费 / 电费 / 燃气 / 蒸汽<b
                  >{{ cash(r.detail.allocation.water) }} /
                  {{ cash(r.detail.allocation.power) }} / {{ cash(r.detail.allocation.gas ?? 0) }} / {{ cash(r.detail.allocation.steam ?? 0) }}</b
                >
              </div>
              <div v-if="r.detail.allocation">
                加工费差异<b>{{ cash(r.detail.processing_delta) }}</b>
              </div>
            </template>
          </div>
          <button
            v-if="!r.detail"
            class="link"
            @click="select('batches', r.wo)"
          >
            查看批次明细
          </button>
          <details v-else>
            <summary>物料耗用及损耗</summary>
            <p>
              重量单位 kg · 净投 {{ val(r.detail.input) }} · 产出
              {{ val(r.detail.output) }} · 散料 {{ val(r.detail.loose) }} · 报废
              {{ val(r.detail.scrap) }} · 含报废损耗 {{ val(r.detail.loss) }} ·
              产出率 {{ val(r.detail.yield) }}%
            </p>
            <p>
              标准加工费 {{ cash(r.detail.rate, 4) }} / 单位 · 标准物料
              {{ cash(r.detail.baseline) }}
            </p>
            <div v-for="u in r.detail.inputs" :key="u.material" class="use">
              <b>{{ u.name }} · {{ u.material }} {{ u.kind }}</b>
              <p v-if="u.kind">
                累计投料 {{ val(u.gross) }} · 退余料 {{ val(u.returned) }} ·
                用量差异 {{ cash(u.usage_delta) }} · 价格差异
                {{ cash(u.price_delta)
                }}<span v-if="u.kind === '包材'">
                  · 包材超耗率
                  {{
                    u.packaging_loss_pct == null
                      ? '—'
                      : u.packaging_loss_pct + '%'
                  }}</span
                >
              </p>
              <p>
                实际 {{ val(u.net) }} {{ u.unit }} · 标准
                {{ val(u.standard) }} · 超耗 {{ val(u.variance) }} · 标准价
                {{ cash(u.price, 4) }} · 实际金额 {{ cash(u.actual) }} ·
                标准金额 {{ cash(u.expected) }}
              </p>
            </div>
            <button class="link" @click="select('expenses', r.batch)">
              查看加工费用
            </button>
          </details></template
        >
        <template v-else-if="tab === 'stocks'">
          <div class="spreadline">
            <b>{{ r.material }} · {{ r.name }}</b
            ><strong>移动均价 {{ cash(r.price, 6) }} / {{ r.unit }}</strong>
          </div>
          <p>
            未耗 {{ val(r.qty) }} {{ r.unit }} · 结存金额 {{ cash(r.value) }}
          </p></template
        >
        <template v-else>
          <div class="spreadline">
            <b>{{ r.target }} · {{ r.name || r.product }}</b>
            <button
              v-if="may('costInput') && r.purchase == null"
              class="btn"
              :disabled="offline"
              @click="open('costInput', r)"
            >
              {{ r.revision ? '修改' : '录入' }}{{ kind }}
            </button>
          </div>
          <p v-if="tab === 'expenses'">
            {{ r.wo }} · 产量 {{ r.qty }} · 人工 {{ cash(r.labor) }} · 制造费用
            {{ cash(r.overhead) }} · 单位标准加工费 {{ cash(r.price, 4) }}
          </p>
          <p v-else>
            {{ r.supplier || r.kind }} ·
            {{ r.purchase != null ? '采购价' : kind }}
            {{ cash(r.purchase ?? r.price, 4) }} / {{ r.unit }}
            {{ r.verdict || '' }}
          </p>
          <p v-if="r.revision">
            {{ r.actor }} · {{ date(r.updated) }} · {{ r.note }}
          </p>
        </template>
      </article>
      <div class="spreadline">
        <button class="btn" :disabled="!page || loading" @click="next(-1)">
          上一页</button
        >第 {{ page + 1 }} 页<button
          class="btn"
          :disabled="!data.more || loading"
          @click="next(1)"
        >
          下一页
        </button>
      </div>
    </template>
    <dialog ref="modal" @cancel.prevent="close">
      <form v-if="command" @submit.prevent="save">
        <div class="spreadline">
          <h2>{{ actions[command] }}</h2>
          <button
            class="btn"
            type="button"
            @click="close"
            :disabled="busy"
            aria-label="关闭"
          >
            <X :size="16" />
          </button>
        </div>
        <fieldset :disabled="busy || !!retry">
          <template v-if="command === 'costRun'"
            ><p>
              使用当前价格、净耗和费用重新计算所有已结批次，保留以往核算结果。执行期间请勿关闭页面。
            </p></template
          >
          <template v-else-if="command === 'costInput'">
            <p>{{ target.target }} · {{ target.name || target.product }}</p>
            <template v-if="kind === '加工费'"
              ><label
                >本批人工总额<input
                  type="number"
                  required
                  min="0"
                  step="0.01"
                  v-model="form.labor" /></label
              ><label
                >本批制造费用总额<input
                  type="number"
                  required
                  min="0"
                  step="0.01"
                  v-model="form.overhead" /></label
            ></template>
            <label
              >{{
                kind === '加工费'
                  ? '单位标准加工费'
                  : kind + '（元 / ' + target.unit + '）'
              }}<input
                type="number"
                required
                min="0"
                step="0.0001"
                v-model="form.price"
            /></label>
          </template>
          <template v-else-if="command === 'postPayable'">
            <p>
              {{ target.supplier }} · {{ target.code }} · 对账单
              {{ target.reference }}
            </p>
            <b
              >本次确认 {{ cash(target.payable) }} · 历史净付款
              {{ cash(target.paid) }}</b
            >
            <label
              >付款到期日<input
                required
                type="date"
                v-model="form.due" /></label
          ></template>
          <template v-else>
            <p>
              {{ target.supplier }} · {{ target.code }} · 应付
              {{ cash(target.posted) }}
            </p>
            <label
              >凭证类型<select v-model="form.kind">
                <template v-if="command === 'payment'"
                  ><option>付款</option>
                  <option>退款</option></template
                ><template v-else
                  ><option>发票</option>
                  <option>红字</option></template
                >
              </select></label
            >
            <label
              >凭证号<input
                required
                maxlength="80"
                v-model.trim="form.reference"
            /></label>
            <label
              >金额（最高 {{ cash(Math.max(0, max)) }}）<input
                required
                type="number"
                step="0.01"
                min="0.01"
                :max="max"
                v-model="form.amount"
            /></label>
            <label
              >凭证日期<input
                required
                type="date"
                :max="data.today"
                v-model="form.booked"
            /></label>
            <p>
              仅登记已发生业务。凭证保留原记录，纠正时需登记对应退款或红字凭证。
            </p></template
          >
          <label
            >操作说明<input required maxlength="300" v-model.trim="form.note"
          /></label>
        </fieldset>
        <p v-if="failure" class="warning">{{ failure }}</p>
        <button class="primary wide" :disabled="offline || busy">
          {{ busy ? '正在处理…' : retry ? '重试原操作' : actions[command] }}
        </button>
      </form>
    </dialog>
  </section>
</template>
<style scoped src="./desk.css"></style>
