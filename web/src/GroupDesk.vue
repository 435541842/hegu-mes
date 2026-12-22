<script setup lang="ts">
import { ref, computed, nextTick, watch, onBeforeUnmount } from 'vue';
import {
  Building2,
  RefreshCw,
  ArrowRight,
  Download,
  Plus,
  X,
} from 'lucide-vue-next';
import { actions, type Row, request, terminal } from './api';
import { download } from './excel';
const props = defineProps<{
  shortcut?: Row;
  session: Row;
  device: string;
  onsite: boolean;
  offline: boolean;
}>();
const emit = defineEmits(['toast', 'reload']);
const data = ref<Row>(),
  month = ref(''),
  day = ref(''),
  tab = ref(props.shortcut?.tab==='route' ? 2 : 0),
  page = ref(0),
  kind = ref(props.shortcut?.tab==='route' ? '调拨' : ''),
  query = ref<string>(props.shortcut?.scan || ''),
  search = ref<string>(props.shortcut?.scan || ''),
  dept = ref(''),
  loading = ref(false),
  error = ref('');
const dialog = ref<HTMLDialogElement>(),
  op = ref(''),
  form = ref<Row>({}),
  busy = ref(false),
  retry = ref<Row>(),
  failure = ref(''),
  chosen = ref<Row>();
const tabs = computed(() => [
  '集团驾驶舱',
  '产能协调',
  '跨厂单据',
  ...(data.value?.head && data.value?.admin ? ['组织与授权'] : []),
]);
const sites = computed<Row[]>(() => data.value?.sites || []);
const units = computed<Row[]>(() => data.value?.units || []);
const branches = computed(() =>
  sites.value.filter((s) => s.code !== data.value?.site),
);
function under(s: Row, code: string) {
  let p = s.parent;
  while (p) {
    if (p === code) return true;
    p = units.value.find((u) => u.code === p)?.parent;
  }
  return false;
}
const visible = computed(() =>
  sites.value.filter((s) => !dept.value || under(s, dept.value)),
);
const fac = (code: string) =>
  sites.value.find((s) => s.code === code)?.name || code;
const parentName = (code: string) =>
  units.value.find((u) => u.code === code)?.name || code;
const fmt = (n?: number | null) =>
  n == null ? '—' : n.toLocaleString('zh-CN', { maximumFractionDigits: 3 });
const money = (n?: number | null) =>
  n == null
    ? '—'
    : n.toLocaleString('zh-CN', { style: 'currency', currency: 'CNY' });
const stamp = (s: string) =>
  new Date(s).toLocaleString('zh-CN', {
    timeZone: 'Asia/Shanghai',
    hour12: false,
  });
const sum = (list: Row[], metric: string) =>
  list.reduce((n, r) => n + (r[metric] || 0), 0);
const total = (key: string) =>
  sum(
    visible.value.map((s) => s.stats),
    key,
  );
function moneyTotal(k: string) {
  const list = visible.value.map((s) => s.stats.finance);
  return list.length && list.every((x) => x?.[k] != null) ? sum(list, k) : null;
}
const power = (s: Row) => s.stats.energy?.usage?.['电'];
const maxOutput = computed(() =>
  Math.max(1, ...visible.value.map((s) => s.stats.output)),
);
const capacity = (site: Row) =>
  site.stats.lines.filter((l: Row) => l.capacity != null);
const lines = computed<Row[]>(
  () =>
    sites.value.find((s) => s.code === form.value.destination)?.stats.lines ||
    [],
);
const targetLine = computed(() =>
  lines.value.find((l) => l.id === form.value.line),
);
function can(k: string) {
  if (props.offline || !data.value) return false;
  if (['groupShip', 'groupReceive', 'groupBack'].includes(k) && !props.onsite)
    return false;
  if (
    [
      'groupCreate',
      'groupGrant',
      'groupRoute',
      'groupCatalog',
      'groupPlan',
    ].includes(k) &&
    !data.value.head
  )
    return false;
  if (props.session.can) return props.session.can(k);
  const role = props.session.roleKey;
  return (
    role === 'admin' ||
    (role === 'leader' &&
      ['groupRoute', 'groupPlan', 'groupAccept'].includes(k)) ||
    (role === 'warehouse' &&
      ['groupRoute', 'groupShip', 'groupReceive', 'groupBack'].includes(k))
  );
}
function next(d: Row) {
  const home = data.value?.site;
  if (d.status === '待处理' && d.destination === home) {
    if (d.kind === '标准') return 'groupImport';
    if (d.kind === '计划') return 'groupAccept';
  }
  if (d.kind === '调拨') {
    if (d.status === '待处理' && d.origin === home) return 'groupShip';
    if (d.status === '在途' && d.destination === home) return 'groupReceive';
    if (d.status === '退回中' && d.origin === home) return 'groupBack';
  }
  return '';
}
let token = 0;
async function read() {
  const n = ++token;
  error.value = '';
  if (props.offline) {
    data.value = undefined;
    loading.value = false;
    return;
  }
  loading.value = true;
  const params = new URLSearchParams({
    page: String(page.value),
    q: search.value,
    kind: kind.value,
  });
  if (month.value) params.set('month', month.value);
  if (day.value) params.set('day', day.value);
  try {
    const d = await request('group?' + params);
    if (n !== token) return;
    data.value = d;
    month.value = d.month;
    day.value = d.day;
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
function filter(p = 0) {
  search.value = query.value.trim();
  page.value = p;
  read();
}
function open(k: string, d?: Row, reject = false) {
  if (!can(k) || loading.value || busy.value) return;
  chosen.value = d;
  op.value = k;
  retry.value = undefined;
  failure.value = '';
  const first = branches.value[0]?.code;
  const fields: Row = {
    groupCreate: {
      factory: true,
      parent: d?.code || 'ROOT',
      code: '',
      name: '',
    },
    groupGrant: {
      login: d?.login || '',
      destination: d?.site || first,
      enabled: !d?.enabled,
      revision: d?.revision || 0,
    },
    groupCatalog: { destination: first, recipe: true, code: '' },
    groupPlan: {
      destination: d?.code || first,
      product: '',
      line: d?.line || 1,
      day: day.value,
      boxes: 1,
    },
    groupRoute: {
      origin: data.value!.site,
      destination: first,
      material: '',
      amount: 1,
    },
  };
  form.value = {
    id: crypto.randomUUID(),
    device: props.device,
    terminal,
    note: '',
    ...(fields[k] || { ticket: d!.ticket, revision: d!.revision, reject }),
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
async function save() {
  const k = op.value;
  if (busy.value || !can(k)) return;
  const body = retry.value || { ...form.value };
  busy.value = true;
  failure.value = '';
  try {
    const result = await request('actions/' + k, body);
    if (!result.ok || result.id !== body.id) throw Error();
    busy.value = false;
    close();
    emit('toast', actions[k] + '成功 · ' + result.ticket);
    emit('reload');
    if (k === 'groupCreate' || k === 'groupGrant') tab.value = 3;
    else {
      tab.value = 2;
      kind.value = '';
      query.value = '';
      search.value = '';
      page.value = 0;
    }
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
function exportGroup() {
  download('集团经营_' + month.value, [
    [
      '工厂',
      '编码',
      '报工箱数',
      '在产工单',
      '冻结或过期批号',
      '已结转成本',
      '已关联销售净额',
      '已关联毛利',
      '缺成本发货',
      '未关联发货',
      '用电 kWh',
      '用水 m³',
      '燃气 m³',
      '蒸汽 t',
    ],
    ...visible.value.map((s) => {
      const f = s.stats.finance,
        u = s.stats.energy?.usage;
      return [
        s.name,
        s.code,
        s.stats.output,
        s.stats.running,
        s.stats.blocked,
        f?.settled ?? '',
        f?.revenue ?? '',
        f?.profit ?? '',
        f?.missing ?? '',
        f?.unlinked ?? '',
        u?.['电'] ?? '',
        u?.['水'] ?? '',
        u?.['燃气'] ?? '',
        u?.['蒸汽'] ?? '',
      ];
    }),
  ]);
}
</script>
<template>
  <section class="fin groupDesk">
    <div class="spreadline">
      <div>
        <h1>集团管理</h1>
        <p>当前入口 · {{ session.factoryName }} / {{ session.factoryCode }}</p>
      </div>
      <div class="inlineops">
        <button class="btn" @click="read" :disabled="loading || offline">
          <RefreshCw :size="15" />刷新
        </button>
        <button
          class="btn"
          v-if="tab === 0"
          @click="exportGroup"
          :disabled="!visible.length || loading"
        >
          <Download :size="15" />导出对比
        </button>
        <button
          v-if="can('groupCreate')"
          class="primary"
          @click="open('groupCreate')"
        >
          <Plus :size="16" />新建组织或工厂
        </button>
      </div>
    </div>
    <p v-if="offline || error" class="warn">
      {{ error || '集团协作须联网，离线时仅可使用产线本地功能。' }}
    </p>
    <p v-else-if="loading">正在核对工厂数据…</p>
    <template v-if="data">
      <div class="switcher">
        <button
          v-for="(name, i) in tabs"
          :key="name"
          :class="{ chosen: tab === i }"
          @click="tab = i"
        >
          {{ name }}
        </button>
      </div>
      <div class="inlineops" v-if="tab < 2">
        <label v-if="tab === 0"
          >经营月份
          <input
            type="month"
            min="2000-01"
            :max="data.today.slice(0, 7)"
            v-model="month"
            @change="read"
        /></label>
        <label v-else
          >排产日期 <input type="date" v-model="day" @change="read"
        /></label>
        <select aria-label="按组织筛选" v-if="units.length" v-model="dept">
          <option value="">全部组织</option>
          <option v-for="u in units" :key="u.code" :value="u.code">
            {{ u.name }}
          </option>
        </select>
        <button
          v-if="tab === 1 && can('groupPlan') && branches.length"
          class="primary"
          @click="open('groupPlan')"
        >
          分派计划
        </button>
      </div>
      <template v-if="tab === 0">
        <div class="summaryGrid">
          <div>
            <small>可见工厂</small><b>{{ visible.length }} <small>家</small></b>
          </div>
          <div>
            <small>确认产量 · 箱</small><b>{{ fmt(total('output')) }}</b>
          </div>
          <div>
            <small>当前在产工单</small><b>{{ fmt(total('running')) }}</b>
          </div>
          <div v-if="data.finance">
            <small>已关联发货毛利</small
            ><b>{{ money(moneyTotal('profit')) }}</b>
          </div>
          <div v-else>
            <small>冻结或过期批号</small><b>{{ fmt(total('blocked')) }}</b>
          </div>
        </div>
        <article>
          <div class="spreadline">
            <h2>工厂经营对比</h2>
            <small>{{ month }} · 上海时间</small>
          </div>
          <div v-for="s in visible" :key="s.code" class="use">
            <div class="spreadline">
              <b class="site"
                ><Building2 :size="18" />{{ s.name }}
                <small>{{ s.code }}</small></b
              ><span
                >{{ fmt(s.stats.output) }} 箱 · {{ s.stats.running }} 张在产 ·
                {{ s.stats.blocked }} 个冻结或过期批号</span
              >
            </div>
            <div class="factoryBar">
              <i
                :style="{ width: (s.stats.output / maxOutput) * 100 + '%' }"
              ></i>
            </div>
            <div v-if="data.finance" class="figures">
              <div>
                已结转生产成本<b>{{ money(s.stats.finance.settled) }}</b>
              </div>
              <div>
                关联销售净额<b>{{ money(s.stats.finance.revenue) }}</b>
              </div>
              <div>
                关联毛利<b>{{ money(s.stats.finance.profit) }}</b>
              </div>
              <div>
                缺成本 / 未关联发货<b
                  :class="{
                    warn: s.stats.finance.missing || s.stats.finance.unlinked,
                  }"
                  >{{ s.stats.finance.missing }} /
                  {{ s.stats.finance.unlinked }}</b
                >
              </div>
            </div>
            <div v-if="data.energy" class="inlineops energy">
              <span>已确认用能</span>
              <template v-if="s.stats.energy">
                <b v-for="(n, k) in s.stats.energy.usage" :key="k"
                  >{{ k }} {{ fmt(n) }}
                  {{ k === '电' ? 'kWh' : k === '蒸汽' ? 't' : 'm³' }} ·
                  {{ money(s.stats.energy.fees[k]) }}</b
                >
                <span v-if="power(s) != null && s.stats.output"
                  >每箱用电 {{ fmt(power(s) / s.stats.output) }} kWh</span
                ></template
              ><span v-else>本月尚未关联能源费用</span>
            </div>
          </div>
          <p v-if="!visible.length">该组织下暂无可见工厂。</p>
          <p v-if="data.finance">
            按发货月归集已关联销售，扣除退货并计入换货成本。缺少批次成本时不显示毛利。生产成本按结转月统计，未做内部交易抵销。
          </p>
        </article>
      </template>
      <template v-if="tab === 1">
        <p>
          分派只生成待承接计划，目标厂确认时再次核对配方和产能。仅显示已配置产能或存在工单的产线。
        </p>
        <article v-for="s in visible" :key="s.code">
          <div class="spreadline">
            <h2>{{ s.name }}</h2>
            <b
              >{{ capacity(s).length }} 条线已设产能 ·
              {{ fmt(sum(s.stats.lines, 'planned')) }} 箱已排</b
            >
          </div>
          <p v-if="!capacity(s).length">请在该厂的生产计划中维护当日产能。</p>
          <div
            class="use spreadline"
            v-for="l in s.stats.lines.filter(
              (x: Row) => x.capacity != null || x.planned,
            )"
            :key="l.id"
          >
            <b>{{ l.name }}</b
            ><span>已排 {{ fmt(l.planned) }} / {{ fmt(l.capacity) }} 箱</span
            ><strong :class="{ warn: l.remaining < 0 }"
              >余量 {{ fmt(l.remaining) }}</strong
            >
            <button
              class="btn"
              v-if="can('groupPlan') && s.code !== data.site"
              :disabled="!(l.remaining > 0)"
              @click="open('groupPlan', { code: s.code, line: l.id })"
            >
              分派到此线
            </button>
          </div>
        </article>
      </template>
      <template v-if="tab === 2">
        <div class="spreadline">
          <form class="inlineops" @submit.prevent="filter()">
            <select aria-label="单据类型" v-model="kind" @change="filter()">
              <option value="">全部单据</option>
              <option>标准</option>
              <option>计划</option>
              <option>调拨</option>
            </select>
            <input
              v-model="query"
              placeholder="单号、编码、批号或状态"
              maxlength="80"
            /><button class="btn">查询</button>
          </form>
          <div class="inlineops" v-if="branches.length">
            <button
              v-if="can('groupCatalog')"
              class="btn"
              @click="open('groupCatalog')"
            >
              下发标准
            </button>
            <button
              v-if="can('groupPlan')"
              class="btn"
              @click="open('groupPlan')"
            >
              分派计划
            </button>
            <button
              v-if="can('groupRoute')"
              class="primary"
              @click="open('groupRoute')"
            >
              申请调拨
            </button>
          </div>
        </div>
        <p v-if="data.head && !branches.length">
          当前仅可见本厂，请先建厂或联系总部管理员分配工厂权限。
        </p>
        <p v-if="!onsite">
          厂外入口可处理管理业务，出库、收货和退回签收须在对应厂内操作。
        </p>
        <article v-for="d in data.docs" :key="d.ticket">
          <div class="spreadline">
            <b class="site"
              >{{ d.kind }} · {{ fac(d.origin) }} <ArrowRight :size="15" />
              {{ fac(d.destination) }}</b
            >
            <strong
              :class="{ warn: ['待处理', '在途', '退回中'].includes(d.status) }"
              >{{ d.status }}</strong
            >
          </div>
          <p>
            {{ d.ticket }} · {{ stamp(d.created) }} · {{ d.actor }} ·
            {{ d.note }}
          </p>
          <div class="use" v-if="d.kind === '标准'">
            <b
              >{{ d.payload.code }} ·
              {{ d.payload.product?.name || d.payload.materials[0].name }}</b
            >
            <details>
              <summary>物料明细（{{ d.payload.materials.length }}）</summary>
              <p v-for="m in d.payload.materials" :key="m.code">
                {{ m.code }} · {{ m.name }} · {{ m.unit }} · 保质期
                {{ m.days }} 天
              </p>
            </details>
          </div>
          <div class="use" v-else-if="d.kind === '计划'">
            <b
              >{{ d.payload.product }} · {{ d.payload.day }} ·
              {{ d.payload.line }} 号线 · {{ fmt(d.payload.boxes) }} 箱</b
            >
            <p v-if="d.result?.wo">目标工单 {{ d.result.wo }}</p>
          </div>
          <div class="use" v-else>
            <b
              >{{ d.payload.material.name }} · {{ d.payload.material.code }} ·
              {{ fmt(d.payload.amount) }} {{ d.payload.material.unit }}</b
            >
            <p v-if="d.shipment">
              来源批号 {{ d.shipment.lot }} · {{ d.shipment.supplier }} ·
              有效期至 {{ d.shipment.expires }}
            </p>
            <p v-if="d.result?.lot && d.status === '已收货'">
              收货批号 {{ d.result.lot }} · 入库时冻结，需质检复核后解冻
            </p>
          </div>
          <div class="spreadline">
            <p v-if="d.handler">
              {{ d.handler }} · {{ stamp(d.handled) }} · {{ d.reply }}
            </p>
            <div class="inlineops" v-if="next(d) && can(next(d))">
              <button class="primary" @click="open(next(d), d)">
                {{ actions[next(d)] }}</button
              ><button
                v-if="next(d) !== 'groupBack'"
                class="btn"
                @click="open(next(d), d, true)"
              >
                {{
                  next(d) === 'groupShip'
                    ? '取消调拨'
                    : next(d) === 'groupReceive'
                      ? '拒收退回'
                      : '拒绝'
                }}
              </button>
            </div>
          </div>
        </article>
        <p v-if="!data.docs.length">暂无符合条件的跨厂单据。</p>
        <div class="inlineops use">
          <button
            class="btn"
            :disabled="!page || loading"
            @click="filter(page - 1)"
          >
            上一页</button
          >{{ page + 1
          }}<button
            class="btn"
            :disabled="!data.more || loading"
            @click="filter(page + 1)"
          >
            下一页
          </button>
        </div>
      </template>
      <template v-if="tab === 3 && data.head && data.admin">
        <article>
          <h2>集团组织</h2>
          <div class="spreadline use" v-for="u in units" :key="u.code">
            <div>
              <b>{{ u.name }} · {{ u.code }}</b>
              <p>
                {{
                  u.parent ? '上级 · ' + parentName(u.parent) : '根组织'
                }}　下属
                {{ sites.filter((s) => under(s, u.code)).length }} 家工厂
              </p>
              <p
                v-for="s in sites.filter((x) => x.parent === u.code)"
                :key="s.code"
              >
                ↳ {{ s.name }} （{{ s.code }}）
              </p>
            </div>
            <button class="btn" @click="open('groupCreate', u)">
              新增下级
            </button>
          </div>
        </article>
        <article>
          <div class="spreadline">
            <h2>总部账号的工厂范围</h2>
            <button
              class="btn"
              :disabled="!branches.length"
              @click="open('groupGrant')"
            >
              新增授权
            </button>
          </div>
          <p>
            现有角色决定可用功能。授权只扩展集团管理可见范围，不授予分厂登录权。
          </p>
          <div
            class="use spreadline"
            v-for="r in data.grants"
            :key="r.login + r.site"
          >
            <div>
              <b>{{ r.login }} · {{ fac(r.site) }}</b>
              <p>
                {{ r.enabled ? '已授权' : '已撤销' }} · 第 {{ r.revision }} 版 ·
                {{ r.note }}
              </p>
            </div>
            <button class="btn" @click="open('groupGrant', r)">
              {{ r.enabled ? '撤销授权' : '重新授权' }}
            </button>
          </div>
        </article></template
      >
    </template>
    <dialog ref="dialog" @cancel.prevent="close">
      <form v-if="op" @submit.prevent="save">
        <div class="spreadline">
          <h2>{{ form.reject ? '拒绝或退回' : actions[op] }}</h2>
          <button type="button" class="btn" @click="close" aria-label="关闭">
            <X :size="15" />
          </button>
        </div>
        <fieldset :disabled="busy || !!retry">
          <template v-if="op === 'groupCreate'">
            <label
              >上级组织<select v-model="form.parent">
                <option v-for="u in units" :value="u.code" :key="u.code">
                  {{ u.name }}
                </option>
              </select></label
            >
            <label
              >节点类型<select v-model="form.factory">
                <option :value="true">独立工厂</option>
                <option :value="false">组织</option>
              </select></label
            >
            <label
              >节点编码<input
                required
                v-model.trim="form.code"
                pattern="[A-Z][A-Z0-9\-]{1,23}"
                placeholder="例如 EAST"
            /></label>
            <label
              >节点名称<input required maxlength="60" v-model.trim="form.name"
            /></label>
            <p v-if="form.factory">
              创建独立的空白工厂，编码固定。需部署独立入口和 Worker，设置
              MES_FACTORY_CODE 为 {{ form.code || '工厂编码' }}。
            </p>
          </template>
          <label v-if="op === 'groupRoute'"
            >调出工厂<select v-model="form.origin">
              <option v-for="s in sites" :key="s.code" :value="s.code">
                {{ s.name }}
              </option>
            </select></label
          >
          <label v-if="form.destination"
            >目标工厂<select
              v-model="form.destination"
              :disabled="op === 'groupGrant' && !!chosen"
            >
              <option
                v-for="s in op === 'groupRoute' ? sites : branches"
                :key="s.code"
                :value="s.code"
                :disabled="form.origin === s.code"
              >
                {{ s.name }}
              </option>
            </select></label
          >
          <template v-if="op === 'groupGrant'">
            <label
              >总部账号<input
                v-model.trim="form.login"
                required
                :readonly="!!chosen"
            /></label>
            <p>
              {{
                form.enabled
                  ? '授予该工厂集团数据权限'
                  : '撤销该工厂集团数据权限'
              }}
            </p>
          </template>
          <template v-if="op === 'groupCatalog'">
            <label
              >标准类型<select v-model="form.recipe">
                <option :value="true">普通成品配方及物料</option>
                <option :value="false">单项物料</option>
              </select></label
            >
            <label>总部编码<input v-model.trim="form.code" required /></label>
            <p>
              接收厂核对后应用。相同编码定义冲突将整单拒绝，不覆盖已有档案。
            </p></template
          >
          <template v-if="op === 'groupPlan'">
            <label
              >成品编码<input required v-model.trim="form.product"
            /></label>
            <label
              >计划日期<input
                required
                type="date"
                :min="data?.today"
                v-model="form.day"
            /></label>
            <label
              >目标产线<select v-model="form.line">
                <option v-for="l in lines" :value="l.id" :key="l.id">
                  {{ l.name }}
                </option>
              </select></label
            >
            <label
              >计划箱数<input
                type="number"
                min="1"
                max="10000000"
                required
                v-model.number="form.boxes"
            /></label>
            <p v-if="form.day === day">
              目标产线剩余
              {{ fmt(targetLine?.remaining) }} 箱，待承接计划不预占产能。
            </p>
          </template>
          <template v-if="op === 'groupRoute'">
            <label
              >统一物料编码<input required v-model.trim="form.material"
            /></label>
            <label
              >调拨数量<input
                required
                type="number"
                step="0.001"
                min="0.001"
                max="10000000"
                v-model.number="form.amount"
            /></label>
            <p>
              由调出厂选择批号，收货厂按同一计量单位整单签收。申请不扣减库存。
            </p>
          </template>
          <template v-if="form.ticket">
            <b>{{ form.ticket }}</b>
            <p>
              {{ fac(chosen!.origin) }} → {{ fac(chosen!.destination) }} ·
              {{ chosen!.note }}
            </p>
            <label v-if="op === 'groupShip' && !form.reject"
              >出库物料批号<input
                required
                v-model.trim="form.sourceLot"
                maxlength="80"
            /></label>
            <p v-if="chosen?.kind === '调拨'">
              {{ chosen.payload.material.name }} ·
              {{ fmt(chosen.payload.amount) }}
              {{ chosen.payload.material.unit }}　{{ chosen.shipment?.lot }}
            </p>
            <p v-if="op === 'groupReceive' && !form.reject">
              签收后建立独立批号，继承原生产日期与效期，初始冻结。
            </p>
            <p v-if="op === 'groupBack'">确认实物已退回并恢复原厂库存。</p>
          </template>
          <label
            >操作说明<input required maxlength="200" v-model.trim="form.note"
          /></label>
        </fieldset>
        <p role="alert" class="warn" v-if="failure">{{ failure }}</p>
        <div class="inlineops use">
          <button class="primary" :disabled="busy || !can(op)">
            {{ retry ? '原单重试' : '确认提交' }}
          </button>
          <button class="btn" type="button" @click="close">取消</button>
        </div>
      </form>
    </dialog>
  </section>
</template>
<style scoped src="./desk.css"></style>
<style scoped>
.groupDesk {
  max-width: 1240px;
}
.summaryGrid {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 12px;
  margin-top: 16px;
}
.summaryGrid > div {
  background: #fff;
  border: 1px solid #dde6ed;
  border-radius: 12px;
  padding: 18px;
}
.summaryGrid > div:first-child {
  background: #0d534f;
  color: white;
  border-color: #0d534f;
}
small,
.energy {
  font-size: 13px;
  color: #64748b;
  font-weight: 400;
}
.summaryGrid > div:first-child small {
  color: #c7ece0;
}
.summaryGrid b {
  display: block;
  margin-top: 8px;
  font-size: 23px;
}
.site {
  display: flex;
  align-items: center;
  gap: 9px;
  flex-wrap: wrap;
}
.factoryBar {
  height: 6px;
  background: #edf3f5;
  border-radius: 6px;
  margin: 12px 0;
  overflow: hidden;
}
.factoryBar i {
  display: block;
  height: 100%;
  background: #0e9c85;
}
.energy b {
  color: #254d5e;
}
select,
input {
  max-width: 100%;
  min-width: 0;
}
fieldset input,
fieldset select {
  width: 100%;
}
@media (max-width: 760px) {
  .summaryGrid {
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 8px;
  }
  .summaryGrid > div {
    padding: 13px;
  }
  .summaryGrid b {
    font-size: 18px;
  }
  .inlineops {
    gap: 7px;
  }
  .inlineops input {
    width: 150px;
  }
}
</style>
