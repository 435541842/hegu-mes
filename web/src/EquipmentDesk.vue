<script setup lang="ts">
import { ref, computed, watch, onBeforeUnmount } from 'vue';
import {
  RefreshCw,
  ScanLine,
  Plus,
  Activity,
  CalendarClock,
  Wrench,
  TimerOff,
} from 'lucide-vue-next';
import { actions, request, fmt, date, type Row } from './api';
import EquipmentDialog from './EquipmentDialog.vue';
const props = defineProps<{
  menu: string;
  shortcut?: Row;
  andonVisible?: boolean;
  session: Row;
  device: string;
  onsite: boolean;
  offline: boolean;
}>();
const emit = defineEmits(['reload', 'toast', 'label', 'andon']);
const sections: Row = {
  equipment: {
    assets: '设备档案',
    plans: '点检保养',
    repairs: '维修工单',
    stops: '停机记录',
    costs: '维修费用',
    reliability: '可靠性分析',
    history: '设备履历',
  },
  spares: { parts: '备件库存', ledger: '收发流水' },
  oee: {
    metrics: '班次效率',
    entry: '产量登记',
    loss: '停机分析',
    versions: '登记历史',
  },
};
const headings: Row = {
  equipment: ['设备管理', 'EAM · 点检保养、故障抢修与设备全生命周期追溯'],
  spares: [
    '备品备件',
    '领用和退回须关联维修中的工单。库存低于或等于安全量时提示补货。',
  ],
  oee: [
    '设备综合效率',
    'OEE = 时间开动率 × 性能效率 × 良品率。按生产日分班统计，停机仅计算计划时段内的部分。',
  ],
};
const call = ref<Row>(),
  line = ref(0),
  due = ref(''),
  days = ref(30);
const yuan = (v?: number) => (v == null ? '—' : '¥' + Number(v).toFixed(2));
const hours = (v?: number) => (v == null ? '—' : v + ' h');
const tabs = sections[props.menu],
  tab = ref(Object.keys(tabs)[0]),
  q = ref(''),
  day = ref(''),
  data = ref<Row>({}),
  page = ref(0),
  loading = ref(false),
  error = ref('');
const rows = computed<Row[]>(() => data.value.rows || []);
const op = ref(''),
  target = ref<Row>({});
const titles: Row = {
  availability: '时间开动率',
  performance: '性能效率',
  quality: '良品率',
};
const pct = (v: number | null) => (v == null ? '—' : fmt(v) + '%');
const fixed: Row = {
  machineSave: ['leader'],
  repairAssign: ['leader'],
  repairFinish: ['leader'],
  repairAccept: ['leader'],
  spareSave: ['warehouse'],
  sparePost: ['warehouse'],
};
function may(k: string) {
  if (
    !props.onsite &&
    !['machineSave', 'spareSave', 'repairAssign'].includes(k)
  )
    return false;
  if (props.session.can) return props.session.can(k);
  return (
    props.session.roleKey === 'admin' ||
    (fixed[k] || ['leader', 'operator']).includes(props.session.roleKey)
  );
}
let token = 0,
  timer = 0;
async function read() {
  clearTimeout(timer);
  const id = ++token;
  if (props.offline) {
    loading.value = false;
    return;
  }
  loading.value = true;
  try {
    const result = await request(
      props.menu +
        '?' +
        new URLSearchParams({
          section: tab.value,
          line: String(line.value),
          due: tab.value === 'plans' ? due.value : '',
          days: String(days.value),
          q: q.value,
          page: String(page.value),
          day: day.value,
        }),
    );
    if (id === token) {
      data.value = result;
      error.value = '';
    }
  } catch (e: any) {
    if (id === token) {
      error.value = e.message;
      data.value = {};
    }
  } finally {
    if (id === token) loading.value = false;
  }
}
function go(k: string, filter = '') {
  due.value = '';
  call.value = undefined;
  q.value = filter;
  tab.value = k;
  page.value = 0;
  data.value = {};
  read();
}
watch(
  [q, day, line, days, due],
  () => {
    ++token;
    clearTimeout(timer);
    page.value = 0;
    timer = window.setTimeout(read, 200);
  },
  { flush: 'sync' },
);
watch(
  () => props.shortcut,
  (jump) => {
    if (props.menu !== 'equipment' || !jump) return;
    line.value = jump.fromCall?.line || 0;
    go(
      jump.section && Object.hasOwn(tabs, jump.section)
        ? jump.section
        : 'assets',
      jump.q || '',
    );
    call.value = jump.fromCall;
  },
  { immediate: true },
);
watch(() => props.offline, read, {
  immediate: !props.shortcut || props.menu !== 'equipment',
});
onBeforeUnmount(() => {
  ++token;
  clearTimeout(timer);
});
function open(k: string, r: Row = {}, kind = '') {
  if (!may(k) || props.offline || loading.value) return;
  target.value = {
    ...r,
    kind,
    call: k === 'repairOpen' ? call.value : undefined,
  };
  op.value = k;
}
function saved(res: Row, f: Row) {
  const k = op.value;
  op.value = '';
  emit(
    'toast',
    actions[k] + '成功 · ' + (res.ticket || res.stop || f.machine || f.part),
  );
  if (res.ticket) go('repairs', res.ticket);
  else if (res.stop) go('stops', res.stop);
  else if (k === 'oeeSave') {
    day.value = f.day;
    go('metrics', f.machine);
  } else if (k === 'sparePost') go('ledger', f.voucher);
  else if (k === 'spareSave') go('parts', f.part);
  else if (k === 'machineSave') go('assets', f.machine);
  else read();
  emit('reload');
}
const stats = [
  ['active', '启用设备', Activity, 'assets'],
  ['due', '到期设备', CalendarClock, 'plans'],
  ['pending', '未结维修', Wrench, 'repairs'],
  ['stopped', '正在停机', TimerOff, 'stops'],
] as const;
</script>
<template>
  <section class="fin equipment">
    <div class="spreadline">
      <div>
        <h1>{{ headings[menu][0] }}</h1>
        <p>{{ headings[menu][1] }}</p>
      </div>
      <div class="inlineops">
        <button class="btn" @click="read" :disabled="offline || loading">
          <RefreshCw :size="15" />刷新
        </button>
        <button
          v-if="!call && menu === 'equipment' && may('machineSave')"
          class="primary"
          :disabled="offline || loading"
          @click="open('machineSave')"
        >
          <Plus :size="16" />新增设备
        </button>
        <button
          v-if="menu === 'spares' && may('spareSave')"
          class="primary"
          :disabled="offline || loading"
          @click="open('spareSave')"
        >
          <Plus :size="16" />新增备件
        </button>
      </div>
    </div>
    <div v-if="call" class="eam-banner spreadline">
      <div>
        <b>安灯 #{{ call.id }} · {{ call.name }} · 请选择故障设备</b>
        <p>{{ call.summary }}</p>
      </div>
      <button class="btn" @click="emit('andon', call.id)">返回安灯</button>
    </div>
    <div class="stats" v-if="menu === 'equipment' && !call">
      <button
        v-for="[key, title, icon, section] in stats"
        :key="key"
        @click="go(section)"
      >
        <component :is="icon" :size="21" />{{ title
        }}<b>{{ data[key] ?? '—' }}</b>
      </button>
    </div>
    <div class="switcher" v-if="!call">
      <button
        v-for="(title, key) in tabs"
        :key="key"
        :class="{ chosen: tab === key }"
        @click="go(String(key))"
      >
        {{ title }}
      </button>
    </div>
    <div class="spreadline">
      <label class="filterbox"
        ><ScanLine :size="19" /><input
          type="search"
          maxlength="100"
          v-model.trim="q"
          :placeholder="
            menu === 'spares'
              ? '备件编码、名称或流水凭证'
              : '扫码或输入设备码、设备名称'
          "
          @keydown.enter.prevent="read"
      /></label>
      <label v-if="menu === 'equipment' && !call"
        >产线
        <select v-model="line" aria-label="筛选产线">
          <option :value="0">全部产线</option>
          <option v-for="l in data.lines" :key="l.id" :value="l.id">
            {{ l.name }}
          </option>
        </select>
      </label>
      <label v-if="tab === 'plans'"
        >到期范围<select v-model="due">
          <option value="">全部计划</option>
          <option value="late">已逾期</option>
          <option value="today">截至今日</option>
          <option value="week">截至 7 天后</option>
          <option value="month">截至 30 天后</option>
        </select></label
      >
      <label v-if="tab === 'reliability'"
        >统计区间
        <select v-model="days">
          <option v-for="d in [7, 30, 90, 365]" :value="d" :key="d">
            近 {{ d }} 天
          </option>
        </select>
      </label>
      <label v-if="menu === 'oee' && tab !== 'entry'"
        >生产日 <input type="date" v-model="day"
      /></label>
      <small>第 {{ page + 1 }} 页</small>
    </div>
    <p v-if="tab === 'plans'">
      到期设备按最早应执行日期排列。异常结果自动生成维修工单，复查正常后更新周期。
    </p>
    <p v-if="tab === 'reliability'">
      MTBF 按已登记 OEE 班次内的运行小时和新发生故障次数计算。MTTR
      取期内已恢复设备故障的平均停机时间。无样本显示「—」。
    </p>
    <p v-if="tab === 'costs'">
      直接费用含人工、外协与净领用备件。估算损失只计算随单登记的故障停机，单独列示。验收后进入成本月报核对。
    </p>
    <p v-if="tab === 'loss'">
      按原因汇总已登记班次计划时段内的设备停机分钟数。同一产线多台设备分别计时。
    </p>
    <p v-if="tab === 'metrics'">
      按设备分别计算，理想节拍以登记版本为准。报工发生变化时请复核修订。
    </p>
    <p v-if="error || offline" class="warning">
      {{ offline ? '连接中断，请联网后再操作。' : error }}
    </p>
    <div v-if="!rows.length && !error" class="blank">
      {{
        loading
          ? '读取中…'
          : tab === 'metrics'
            ? '暂无记录，请从产量登记选择设备与班次。'
            : '暂无匹配记录'
      }}
    </div>
    <article
      v-for="r in rows"
      :key="
        r.operation ||
        (r.ticket && ['repairs', 'costs'].includes(tab) && r.ticket) ||
        r.code ||
        r.reason
      "
    >
      <template v-if="tab === 'assets' || tab === 'plans'">
        <div class="spreadline">
          <b>{{ r.code }} · {{ r.name }}</b
          ><strong :class="{ warn: r.stopped || !r.enabled }">{{
            r.retired
              ? '已退役'
              : !r.enabled
                ? '已停用'
                : r.stopped
                  ? '停机中'
                  : r.line_name
          }}</strong>
        </div>
        <p>
          {{ r.model }} · 负责人 {{ r.owner_name }} · 理想节拍
          {{ r.ideal }} 秒/{{ r.unit }} ·
          {{
            r.protocol === '手工'
              ? '手工登记'
              : r.protocol + ' · 点位 ' + r.point
          }}
        </p>
        <div class="figures">
          <div>
            点检 · 每 {{ r.inspect_days }} 天<b
              :class="{ warn: r.inspect_due <= data.today }"
              >{{ r.inspect_due }}</b
            >
          </div>
          <div>
            保养 · 每 {{ r.maintain_days }} 天<b
              :class="{ warn: r.maintain_due <= data.today }"
              >{{ r.maintain_due }}</b
            >
          </div>
          <div>
            未结维修<b>{{ r.jobs }} 单</b>
          </div>
        </div>
        <p>
          {{ r.instructions }}
          <span v-if="r.checklist">
            · {{ r.checklist.split('|').join(' / ') }}</span
          >
        </p>
        <p v-if="r.serial_no || r.commissioned || r.warranty || r.retired">
          出厂编号 {{ r.serial_no || '—' }} · 投用 {{ r.commissioned || '—' }} ·
          保修至
          <span :class="{ warn: r.warranty && r.warranty < data.today }">{{
            r.warranty || '—'
          }}</span>
          <span v-if="r.retired"> · 退役 {{ r.retired }}</span>
        </p>
        <p v-if="r.enabled" :class="{ warn: r.remaining < 0 }">
          {{
            r.remaining < 0
              ? '已逾期 ' + -r.remaining + ' 天'
              : r.remaining === 0
                ? '今日到期'
                : '距下次维保 ' + r.remaining + ' 天'
          }}
          · 停机标准 {{ yuan(r.loss_rate) }}/小时
        </p>
        <div class="inlineops ops">
          <template v-if="r.enabled">
            <template v-if="!call && may('serviceLog')"
              ><button
                v-for="k in ['点检', '保养']"
                :key="k"
                class="btn"
                :disabled="offline"
                @click="open('serviceLog', r, k)"
              >
                登记{{ k }}
              </button></template
            >
            <button
              v-if="may('repairOpen')"
              class="primary"
              :disabled="offline"
              @click="open('repairOpen', r)"
            >
              {{ call ? '为此设备报修' : '故障报修' }}
            </button>
            <button
              v-if="!call && !r.stopped && may('stopLog')"
              class="btn"
              :disabled="offline"
              @click="open('stopLog', r)"
            >
              登记停机
            </button>
            <button
              v-if="!call && r.stopped && may('stopEnd')"
              class="btn"
              :disabled="offline"
              @click="open('stopEnd', r)"
            >
              确认复机
            </button>
          </template>
          <button
            class="link"
            v-if="!call && may('machineSave')"
            :disabled="offline"
            @click="open('machineSave', r)"
          >
            编辑档案
          </button>
          <button
            class="link"
            v-if="onsite && !offline"
            @click="
              emit('label', r.code, '设备 · ' + r.name + ' · ' + r.line_name)
            "
          >
            设备二维码
          </button>
          <button class="link" @click="go('history', r.code)">履历</button>
        </div></template
      >
      <template v-else-if="tab === 'repairs'">
        <div class="spreadline">
          <b>{{ r.ticket }} · {{ r.name }}</b
          ><strong :class="{ warn: r.status === '待派工' }">{{
            r.status
          }}</strong>
        </div>
        <p>
          {{ r.machine }} · {{ r.reporter }} 报修于 {{ date(r.created) }} ·
          维修人 {{ r.assignee || '待指派' }}
        </p>
        <p>
          <strong :class="{ warn: r.priority === '紧急' }"
            >{{ r.priority || '历史' }} · {{ r.source || '报修' }}</strong
          >　{{ r.description }}
        </p>
        <button
          v-if="andonVisible && r.andon"
          class="link"
          @click="emit('andon', r.andon)"
        >
          安灯 #{{ r.andon }}
        </button>
        <p>最新进度 {{ r.last_note }}</p>
        <p v-if="r.parts">
          备件净领用
          <span v-for="x in r.parts" :key="x.part"
            >{{ x.part }} × {{ x.net }}　</span
          >
        </p>
        <div class="inlineops ops">
          <button
            class="primary"
            v-if="
              ['待派工', '维修中'].includes(r.status) && may('repairAssign')
            "
            :disabled="offline"
            @click="open('repairAssign', r)"
          >
            {{ r.assignee ? '重新派工' : '维修派工' }}
          </button>
          <button
            class="primary"
            v-if="
              r.status === '维修中' &&
              may('repairFinish') &&
              r.assignee === session.user
            "
            :disabled="offline"
            @click="open('repairFinish', r)"
          >
            维修完工
          </button>
          <button
            class="primary"
            v-if="
              r.status === '待验收' &&
              may('repairAccept') &&
              r.finisher !== session.user
            "
            :disabled="offline"
            @click="open('repairAccept', r)"
          >
            维修验收
          </button>
          <button class="link" @click="go('costs', r.ticket)">费用明细</button>
          <button class="link" @click="go('history', r.ticket)">
            工单履历
          </button>
        </div>
      </template>
      <template v-else-if="tab === 'reliability'">
        <div class="spreadline">
          <b>{{ r.code }} · {{ r.name }}</b
          ><strong
            >{{ r.line_name }} · {{ r.enabled ? '在册' : '已停用' }}</strong
          >
        </div>
        <div class="eam-grid">
          <div>
            平均故障间隔 MTBF<b>{{ hours(r.mtbf) }}</b>
          </div>
          <div>
            平均修复时长 MTTR<b>{{ hours(r.mttr) }}</b>
          </div>
          <div>
            运行 / 计划小时<b>{{
              r.planned ? r.running + ' / ' + r.planned : '未登记班次'
            }}</b>
          </div>
          <div>
            班内故障 / 期内修复<b>{{ r.failures }} / {{ r.restored }}</b>
          </div>
        </div>
        <div class="meter" v-if="r.planned">
          <div :style="{ width: (100 * r.running) / r.planned + '%' }"></div>
        </div>
        <div class="spreadline">
          <p>
            累计点检保养 {{ r.lifetime_services }} 次 · 维修
            {{ r.lifetime_jobs }} 单
          </p>
          <button class="link" @click="go('history', r.code)">
            查看设备履历
          </button>
        </div>
      </template>
      <template v-else-if="tab === 'costs'">
        <div class="spreadline">
          <b>{{ r.ticket }} · {{ r.name }} · {{ r.machine }}</b
          ><strong>{{ r.status }}</strong>
        </div>
        <div class="eam-grid">
          <div>
            维修直接费用<b>{{
              r.direct == null
                ? r.missing || r.unpriced
                  ? '待核'
                  : '未完工'
                : yuan(r.direct)
            }}</b>
          </div>
          <div>
            人工 · {{ r.minutes ?? '—' }} 分钟<b>{{ yuan(r.labor) }}</b>
          </div>
          <div>
            净领用备件<b>{{ yuan(r.spares) }}</b>
          </div>
          <div>
            外协费用<b>{{ yuan(r.external_fee) }}</b>
          </div>
        </div>
        <p class="warn" v-if="r.missing || r.unpriced">
          缺失 {{ r.missing }} 次费用记录、{{ r.unpriced }}
          种备件单价，分项只计已知金额。
        </p>
        <div class="spreadline">
          <p>
            {{
              r.downtime == null
                ? '无随单停机记录'
                : '停机 ' + r.downtime + ' 分钟 · 估算损失 ' + yuan(r.loss)
            }}
            · {{ date(r.updated) }}
          </p>
          <button class="link" @click="go('repairs', r.ticket)">
            查看维修单
          </button>
        </div>
      </template>
      <template v-else-if="tab === 'stops'">
        <div class="spreadline">
          <b>{{ r.machine }} · {{ r.name }} · {{ r.reason }}</b
          ><strong>{{ fmt(r.minutes) }} 分钟</strong>
        </div>
        <p>
          {{ r.code }} · {{ date(r.started) }} 至
          {{ r.ended ? date(r.ended) : '尚未复机' }} {{ r.ticket }}
        </p>
        <p>{{ r.actor }} · {{ r.note }}</p>
        <button
          v-if="!r.ended && may('stopEnd')"
          class="btn ops"
          :disabled="offline"
          @click="open('stopEnd', r)"
        >
          确认复机
        </button>
      </template>
      <template v-else-if="tab === 'history'">
        <div class="spreadline">
          <b>{{ r.machine }} · {{ actions[r.action] }} {{ r.details.kind }}</b
          ><small>{{ date(r.created) }} · {{ r.actor }}</small>
        </div>
        <p>
          {{ r.ticket }} {{ r.details.result }} {{ r.details.decision }}
          {{ r.details.assignee }} {{ r.note }}
        </p>
        <p v-if="r.action === 'machineSave'">
          {{
            r.details.retired ? '退役归档' : r.details.enabled ? '启用' : '停用'
          }}
          · {{ r.details.model }} · 负责人 {{ r.details.owner }} · 投用
          {{ r.details.commissioned || '—' }} · 保修至
          {{ r.details.warranty || '—' }}
        </p>
        <p v-if="r.details.tasks">
          {{
            r.details.tasks
              .split('|')
              .map((t: string, i: number) => t + ' · ' + r.details.findings[i])
              .join('　')
          }}
        </p>
        <p v-if="r.details.minutes != null">
          本次人工 {{ r.details.minutes }} 分钟 · 小时标准
          {{ yuan(r.details.hourly) }} · 外协 {{ yuan(r.details.external) }}
        </p>
      </template>
      <template v-else-if="tab === 'parts'">
        <div class="spreadline">
          <b>{{ r.code }} · {{ r.name }}</b
          ><strong :class="{ warn: r.balance <= r.minimum }"
            >{{ fmt(r.balance) }} {{ r.unit }}
            {{ r.balance <= r.minimum ? ' · 建议补货' : '' }}</strong
          >
        </div>
        <p>
          安全库存 {{ r.minimum }} {{ r.unit }} · 标准单价
          {{ yuan(r.unit_cost) }}
        </p>
        <div class="inlineops ops">
          <template v-if="may('sparePost')"
            ><button
              v-for="k in ['入库', '领用', '退回']"
              :key="k"
              class="btn"
              :disabled="offline"
              @click="open('sparePost', r, k)"
            >
              {{ k }}
            </button></template
          >
          <button
            class="link"
            v-if="may('spareSave')"
            :disabled="offline"
            @click="open('spareSave', r)"
          >
            编辑备件</button
          ><button class="link" @click="go('ledger', r.code)">查看流水</button>
        </div>
      </template>
      <template v-else-if="tab === 'ledger'">
        <div class="spreadline">
          <b>{{ r.name }} · {{ r.kind }} {{ r.amount }} {{ r.unit }}</b
          ><strong>结存 {{ r.balance }} {{ r.unit }}</strong>
        </div>
        <p>
          {{ r.part }} · 凭证 {{ r.voucher }} {{ r.ticket }} {{ r.machine }} ·
          {{ date(r.created) }} · {{ r.actor }}
        </p>
        <p>{{ r.note }}</p>
      </template>
      <template v-else-if="tab === 'entry'">
        <div class="spreadline">
          <b>{{ r.code }} · {{ r.name }} · {{ r.line }} 号线</b
          ><button
            v-if="may('oeeSave')"
            class="primary"
            :disabled="offline"
            @click="open('oeeSave', r)"
          >
            登记班次产量
          </button>
        </div>
        <p>
          标准节拍 {{ r.ideal }} 秒/{{ r.unit }} · 一台设备每班保留一份有效记录
        </p>
      </template>
      <template v-else-if="tab === 'loss'">
        <div class="spreadline">
          <b>{{ r.reason }}</b
          ><strong>{{ fmt(r.seconds / 60) }} 分钟</strong>
        </div>
        <div class="meter">
          <div
            :style="{ width: (100 * r.seconds) / rows[0].seconds + '%' }"
          ></div>
        </div>
        <small>涉及 {{ r.spans }} 个设备班次</small>
      </template>
      <template v-else>
        <div class="spreadline">
          <b>{{ r.machine }} · {{ r.name }}</b
          ><small>{{ r.day }} · {{ r.shift }} · 第 {{ r.revision }} 版</small>
        </div>
        <div class="score" v-if="tab === 'metrics'">
          <div class="oee">
            <span>OEE</span><b>{{ pct(r.rates.oee) }}</b>
          </div>
          <div v-for="(title, key) in titles" :key="key">
            <span>{{ title }}</span
            ><b>{{ pct(r.rates[key]) }}</b>
            <div class="meter">
              <div
                :style="{ width: Math.min(100, r.rates[key] || 0) + '%' }"
              ></div>
            </div>
          </div>
        </div>
        <p>
          {{ date(r.starts) }} 至 {{ date(r.ends) }} · {{ r.source }}
          {{ fmt(r.total) }} {{ r.unit }} · 不良 {{ fmt(r.rejects) }}
          {{ r.unit }} · 节拍 {{ r.ideal }} 秒/{{ r.unit }}
        </p>
        <p v-if="r.evidence">
          采集依据 · 通道版本 {{ r.evidence.revision }} · 样本
          {{ r.evidence.samples }} 个 · 计数 {{ r.evidence.first }} 至
          {{ r.evidence.last }} · 不良 {{ r.evidence.firstBad }} 至
          {{ r.evidence.lastBad }}
        </p>
        <template v-if="tab === 'metrics'">
          <p>
            计划 {{ fmt(r.planned / 60) }} 分钟 · 运行
            {{ fmt((r.planned - r.lost) / 60) }} 分钟 · 停机
            {{ fmt(r.lost / 60) }} 分钟
            <span v-for="x in r.reasons" :key="x.reason">
              · {{ x.reason }} {{ fmt(x.seconds / 60) }} 分钟</span
            >
          </p>
          <p v-if="r.rates.abnormal" class="warning">
            理想加工时间超出实际运行时间，请核对节拍、产量与停机。
          </p>
          <p
            v-if="r.reported != null && r.reported !== r.total"
            class="warning"
          >
            报工已变更，目前为 {{ r.reported }} 箱，请复核并修订。
          </p>
          <div class="inlineops ops">
            <button
              class="link"
              v-if="may('oeeSave')"
              :disabled="offline"
              @click="open('oeeSave', r)"
            >
              修订本班</button
            ><button class="link" @click="go('versions', r.machine)">
              查看版本
            </button>
          </div>
        </template>
        <p v-else>{{ r.actor }} · {{ r.note }}</p>
      </template>
    </article>
    <div class="inlineops">
      <button
        class="btn"
        :disabled="!page || loading || offline"
        @click="
          page--;
          read();
        "
      >
        上一页</button
      ><button
        class="btn"
        :disabled="!data.more || loading || offline"
        @click="
          page++;
          read();
        "
      >
        下一页
      </button>
    </div>
    <EquipmentDialog
      v-if="op"
      :op="op"
      :row="target"
      :model="data"
      :device="device"
      :disabled="offline || !may(op)"
      @close="op = ''"
      @saved="saved"
    />
  </section>
</template>
<style scoped src="./desk.css"></style>
<style scoped>
.eam-banner {
  margin: 16px 0;
  padding: 16px;
  border-radius: 12px;
  background: #0d4455;
  color: white;
}
.eam-banner p {
  color: #bde4ed;
}
.eam-grid {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 12px;
  margin: 16px 0;
  padding: 16px;
  border-radius: 10px;
  background: #f1f6f9;
  color: #536b80;
  font-size: 13px;
}
.eam-grid b {
  display: block;
  color: #183449;
  font-size: 19px;
  margin-top: 6px;
}
.eam-grid div:first-child b {
  color: #047362;
}
@media (max-width: 750px) {
  .eam-grid {
    grid-template-columns: 1fr 1fr;
  }
  .eam-grid b {
    font-size: 16px;
  }
}

.stats,
.score {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 12px;
  margin: 18px 0;
}
.stats button,
.score > div {
  display: grid;
  text-align: left;
  gap: 8px;
  padding: 16px;
  border-radius: 12px;
  color: #486175;
  background: #f1f6f9;
  font-size: 14px;
  min-width: 0;
}
.stats button {
  border: 1px solid #dae5ec;
  background: white;
  grid-template-columns: 1fr auto;
}
.stats svg {
  grid-column: 2;
  grid-row: 1/3;
  align-self: center;
  color: #078576;
}
.stats b,
.score b {
  font-size: 24px;
  color: #183449;
}
.stats button:first-child,
.score .oee {
  background: #075d56;
  color: #b6ede1;
}
.stats button:first-child :is(svg, b),
.score .oee b {
  color: white;
}
.ops {
  margin-top: 12px;
}
.meter {
  height: 6px;
  border-radius: 8px;
  overflow: hidden;
  background: #dce6ed;
  margin: 9px 0;
}
.meter > div {
  background: #0b9382;
  height: 100%;
}
.score .meter {
  margin: 0;
}
@media (max-width: 650px) {
  .stats,
  .score {
    grid-template-columns: 1fr 1fr;
    gap: 8px;
  }
  .stats button,
  .score > div {
    padding: 12px;
  }
  .stats b,
  .score b {
    font-size: 20px;
  }
  .filterbox input {
    min-width: 0;
  }
}
</style>
