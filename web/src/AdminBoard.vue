<script setup lang="ts">
import { defineAsyncComponent, ref, computed, watch } from 'vue';
import {
  Activity,
  Factory,
  BellRing,
  Send,
  CalendarClock,
  Users,
  Printer,
  SlidersHorizontal,
  MonitorSmartphone,
  Plus,
  X,
} from 'lucide-vue-next';
import { request, terminal, date, type Row } from './api';
import RequestHealth from './RequestHealth.vue';
import ScanCapacity from './ScanCapacity.vue';
const RecoveryPanel = defineAsyncComponent(() => import('./RecoveryPanel.vue'));
const OperationsMonitor = defineAsyncComponent(() => import('./OperationsMonitor.vue'));
import Readiness from './Readiness.vue';
import ShiftSettings from './ShiftSettings.vue';
import PrinterTrial from './PrinterTrial.vue';
const trial = ref<Row>();
const NotificationDesk=defineAsyncComponent(()=>import('./NotificationDesk.vue'));
const AlertCenter=defineAsyncComponent(()=>import('./AlertCenter.vue'));
const MeasurePolicy=defineAsyncComponent(()=>import('./MeasurePolicy.vue'));
const IndustryCenter=defineAsyncComponent(()=>import('./IndustryCenter.vue'));
const LaunchDesk=defineAsyncComponent(()=>import('./LaunchDesk.vue'));
const props = defineProps<{
  s: Row;
  session: Row;
  device: string;
  offline: boolean;
  query: string;
  shortcut?: Row;
}>();
const emit = defineEmits(['reload', 'go']);
const tab = defineModel<string>({ required: true });
const admin = computed(() => props.session.roleKey === 'admin');
const permit = (action: string) => admin.value || !!props.session.can?.(action);
const canFault = computed(
  () =>
    props.session.onsite &&
    (permit('deviceFault') ||
      permit('deviceRestore') ||
      (props.session.roleKey === 'leader' &&
        (props.session.simulation
          ? props.s.supervisor
          : props.session.emergency))),
);
function lastTrial(p: Row) {
  const row = props.s.trials?.find(
    (t: Row) => t.printer === p.name && t.revision === p.revision,
  );
  return row
    ? (row.finished ? (row.passed ? '通过' : '失败 · ' + row.note) : '未核验') +
        ' · ' +
        date(row.started)
    : '未试打';
}
const status = ref<Row>(),
  statusError = ref(''),
  loading = ref(false);
async function refresh() {
  if (loading.value || props.offline || document.hidden) return;
  loading.value = true;
  statusError.value = '';
  try {
    status.value = await request('operations');
  } catch (e: any) {
    status.value = undefined;
    statusError.value = e.message;
  } finally {
    loading.value = false;
  }
}
watch(
  [tab, () => props.offline],
  (_, __, onCleanup) => {
    if (tab.value !== 'status' || !admin.value || props.offline) return;
    refresh();
    const timer = window.setInterval(refresh, 15000);
    document.addEventListener('visibilitychange', refresh);
    onCleanup(() => {
      clearInterval(timer);
      document.removeEventListener('visibilitychange', refresh);
    });
  },
  { immediate: true },
);
function affected(label: string) {
  const s = props.s,
    at = Date.parse(status.value?.at);
  let ids: string[] = [];
  if (label === '待复验')
    ids = (s.checks || [])
      .filter((c: Row) => !c.passed && !c.recheck)
      .map((c: Row) => c.batch);
  else if (label === '打印中断')
    ids = (s.jobs || [])
      .filter((j: Row) => ['待恢复', '待核实'].includes(j.state))
      .map((j: Row) => j.batch);
  else if (label === '授权冻结' || label === '到期未交账') {
    const grants = new Set(
      (s.grants || [])
        .filter((g: Row) =>
          label === '授权冻结'
            ? g.blocked
            : !g.blocked && Date.parse(g.expires) <= at,
        )
        .map((g: Row) => g.allocation),
    );
    ids = (s.allocations || [])
      .filter((a: Row) => grants.has(a.id))
      .map((a: Row) => a.batch);
  }
  return [...new Set(ids)];
}
const serviceAlerts = computed(() => {
  const data = status.value;
  if (!data?.performance) return [];
  const report = data.performance;
  const total = report.total;
  return [
    !data.worker &&
      "后台任务心跳超过 60 秒、缺失或版本不符，请核查 Worker 服务。",
    total.errors > 0 &&
      "出现服务端错误，请在异常记录中按追踪号核对日志。",
    total.p95 >= report.threshold &&
      "接口 P95 已达慢请求阈值，请检查接口排行与数据库等待。",
    data.overdue > 0 &&
      data.overdue + " 项审批超期，请到流程审批核查。",
    data.mismatches > 0 &&
      data.mismatches + " 条 ERP 差异待处理，请核对回执。",
  ].filter((entry): entry is string => typeof entry === "string");
});
const alerts = computed(() => {
  const data = status.value;
  if (!data) return [];
  const links = data.replicas.filter((r: Row) => r.state === 'streaming');
  const warnings: { label: string; message: string; page?: string }[] = [];
  if (!data.writable)
    warnings.push({
      label: '主库只读',
      message: '请暂停业务写入并检查选主状态。',
    });
  if (!props.session.demo && links.length < 2)
    warnings.push({
      label: '备库不足',
      message:
        '当前仅有 ' +
        links.length +
        ' 台正在流复制。请检查复制连接和监控权限。',
    });
  if (
    !props.session.demo &&
    links.length &&
    !links.some((r: Row) => ['quorum', 'sync'].includes(r.sync))
  )
    warnings.push({
      label: '无同步备库',
      message: '请核对同步策略和回放进度。',
    });
  if (data.issues)
    warnings.push({
      label: '待复验',
      message: data.issues + ' 项质检异常尚未完成整改复验。',
      page: 'qc',
    });
  if (data.blocked)
    warnings.push({
      label: '授权冻结',
      message: data.blocked + ' 笔冻结额度需要现场核账。',
      page: 'reports',
    });
  if (data.expired)
    warnings.push({
      label: '到期未交账',
      message: data.expired + ' 笔离线预留已过期。请核对原机记录。',
      page: 'reports',
    });
  if (data.jobs)
    warnings.push({
      label: '打印中断',
      message: data.jobs + ' 项任务等待设备恢复或改派。',
      page: 'print',
    });
  return warnings;
});
const menus = [
  ['lines', '产线参数', SlidersHorizontal],
  ['shifts', '班次设置', CalendarClock],
  ['industry', '行业配置', Factory],
  ['measure', '计量规则', SlidersHorizontal],
  ['people', '人员账号', Users],
  ['devices', '工位设备', MonitorSmartphone],
  ['printers', '打印机', Printer],
  ['status', '运行状态', Activity],
  ['alerts', '告警工单', BellRing],
  ['notifications', '通知与升级', Send],
  ['launch', '上线验收', Activity],
  ['readiness', '试点自检', SlidersHorizontal],
  ['access', '登录审计', Users],
] as const;
const line = ref(1),
  mode = ref(''),
  f = ref<Row>({}),
  busy = ref(false),
  error = ref(''),
  code = ref('');
const titles: Row = {
  accounts: '人员账号',
  printer: '打印机',
  enroll: '生成配对码',
  activate: '绑定本机',
  revoke: '解除设备',
  deviceFault: '故障停用',
  deviceRestore: '恢复设备',
};
const bindings = computed<Row[]>(() => props.s.terminals || []);
const here = computed(() => bindings.value.find((t) => t.local));
const devices = computed(() => {
  const stations: string =
    props.s.lines.find((l: Row) => l.id === line.value)?.config.stations || '';
  return stations
    .split('|')
    .filter(Boolean)
    .flatMap((group) => {
      const [station, ids = ''] = group.split('=');
      return ids.split(',').map((id) => {
        const device = id.trim();
        return {
          station,
          device,
          line: line.value,
          fault: props.s.faults?.find(
            (x: Row) => x.line === line.value && x.device === device,
          ),
          ...bindings.value.find(
            (t) => t.line === line.value && t.device === device,
          ),
        };
      });
    });
});
function match(rows: Row[] = []) {
  return (rows || []).filter((row) =>
    JSON.stringify(row)
      .toLowerCase()
      .includes(props.query.trim().toLowerCase()),
  );
}
function open(key: string, row: Row = {}) {
  error.value = '';
  code.value = '';
  mode.value = key;
  f.value = {
    login: row.login,
    fullName: row.full_name,
    roleKey: row.role_key || 'worker',
    enabled: row.enabled ?? true,
    emergency: row.emergency || false,
    name: row.name,
    exclusive: row.exclusive_line || 0,
    available: row.available ?? true,
    line: row.line,
    target: row.device,
    fault: row.fault?.id,
    revision: row.revision,
    note: '',
    password: '',
    id: crypto.randomUUID(),
  };
}
function close() {
  mode.value = '';
  f.value = {};
  code.value = '';
}
async function save() {
  if (busy.value || props.offline) return;
  busy.value = true;
  error.value = '';
  try {
    const {
      login,
      fullName,
      roleKey,
      enabled,
      emergency,
      name,
      exclusive,
      available,
      line,
      target,
      revision,
      note,
      password,
      id,
    } = f.value;
    if (mode.value === 'accounts')
      await request('accounts', {
        login,
        fullName,
        roleKey,
        enabled,
        emergency,
        revision,
        note,
        password,
      });
    else if (mode.value === 'deviceFault' || mode.value === 'deviceRestore') {
      const result = await request('actions/' + mode.value, {
        id,
        device: props.device,
        terminal,
        line,
        target,
        note,
        fault: f.value.fault,
      });
      if (!result.ok || result.id !== id)
        throw Error('操作回执缺失，请刷新核对');
    } else if (mode.value === 'printer')
      await request('actions/printer', {
        name,
        exclusive,
        available,
        revision,
        note,
        id,
        terminal,
        device: props.device,
      });
    else {
      const result = await request('terminal', {
        mode: mode.value,
        line,
        target,
        revision,
        note,
        code: f.value.code,
      });
      code.value = result.code || '';
    }
    emit('reload');
    if (!code.value) close();
  } catch (e: any) {
    error.value = e.message;
    if (e.status === 401) emit('reload');
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <div class="tools tabs">
    <template v-for="[key, label, icon] in menus" :key="key">
      <button
        v-if="
          !['people', 'status', 'alerts', 'notifications', 'shifts', 'industry', 'measure', 'launch', 'readiness', 'access'].includes(
            key,
          ) ||
          admin ||
          (key === 'shifts' && permit('schedule'))
        "
        :class="tab === key ? 'primary' : 'btn'"
        :aria-pressed="tab === key"
        @click="tab = key"
      >
        <component :is="icon" :size="16" />{{ label }}
      </button>
    </template>
  </div>
  <NotificationDesk v-if="admin && tab === 'notifications'" :key="session.user" :offline="offline"/>
  <AlertCenter v-if="admin && tab === 'alerts'" :key="session.user+(shortcut?.message||'')" :initial="shortcut?.alert" :offline="offline" :session="session" />
  <MeasurePolicy v-if="admin && tab === 'measure'" :key="session.user + session.factoryCode" :offline="offline"/>
  <IndustryCenter v-if="admin && tab === 'industry'" :key="session.user + session.factoryCode" :offline="offline" :session="session"/>
  <LaunchDesk v-if="admin && tab === 'launch'" :key="session.user" :offline="offline" :session="session" @go="(k:string)=>emit('go',k)" @check="tab='readiness'"/>
  <Readiness
    v-if="admin && (tab === 'readiness' || tab === 'access')"
    :key="tab"
    :mode="tab"
    :s="s"
    :session="session"
    :offline="offline"
    @reload="emit('reload')"
  />
  <ShiftSettings
    v-if="tab === 'shifts' && permit('schedule')"
    :s="s"
    :device="device"
    :offline="offline"
    @reload="emit('reload')"
  />
  <PrinterTrial
    v-if="trial && permit('trialStart') && session.onsite"
    :printer="trial"
    :device="device"
    :offline="offline"
    @close="trial = undefined"
    @reload="emit('reload')"
  />
  <section v-if="tab === 'status' && admin" class="card padded">
    <div class="spread">
      <h2>服务与数据库</h2>
      <div class="tools">
        <a
          v-if="session.apiDocs && session.onsite && !offline"
          class="btn"
          href="/docs/"
          target="_blank"
          rel="noopener noreferrer"
          >接口文档 ↗</a
        >
        <button class="btn" @click="tab='alerts'">查看告警工单</button>
        <button class="btn" :disabled="loading || offline" @click="refresh">
          {{ loading ? '查询中…' : '刷新状态' }}
        </button>
      </div>
    </div>
    <p v-if="offline || statusError" class="dangertext">
      {{ offline ? '连接已中断，运行状态未知' : statusError }}
    </p>
    <template v-else-if="status">
      <p>
        每 15 秒刷新 · 查询时间 {{ date(status.at) }} ·
        {{
          session.demo
            ? '本机演示'
            : session.onsite
              ? '厂内入口'
              : '远程管理入口'
        }}
      </p>
      <div class="stats">
        <div>
          <small>当前数据库</small>
          <h2>{{ status.writable ? '可读写' : '只读' }}</h2>
        </div>
        <div>
          <small>正在流复制的备库</small>
          <h2>
            {{
              status.replicas.filter((r: Row) => r.state === 'streaming').length
            }}
            / 2
          </h2>
        </div>
        <div>
          <small>离线授权 · 其中冻结</small>
          <h2>{{ status.grants }} · {{ status.blocked }}</h2>
        </div>
        <div>
          <small>待恢复或待核实打印任务</small>
          <h2>{{ status.jobs }}</h2>
        </div>
      </div>
      <OperationsMonitor v-if="status.telemetry" :status="status" />
      <RecoveryPanel v-if="status.recovery" :status="status" :site="session.factoryCode||'MAIN'" />
      <ScanCapacity v-if="status.scanCapacity && status.connections" :scan="status.scanCapacity" :db="status.connections" />
      <RequestHealth v-if="status.performance" :status="status" :alerts="serviceAlerts" />
      <details v-if="status.migrations?.length" class="migrations">
        <summary>
          数据库迁移 · {{ status.migrations[0].title }} · 共
          {{ status.migrations.length }} 条
        </summary>
        <div v-for="m in status.migrations" :key="m.version">
          <b>{{ String(m.version).padStart(4, '0') }}　{{ m.title }}</b>
          <span>{{ date(m.applied_at) }} · {{ m.duration_ms }} ms</span>
          <code>SHA-256　{{ m.checksum }}</code>
        </div>
      </details>
      <div class="alertlist" aria-live="polite">
        <h2>运行告警 · {{ alerts.length + serviceAlerts.length }}</h2>
        <p v-if="serviceAlerts.length" class="hint">其中 {{ serviceAlerts.length }} 项详见上方接口健康度。</p>
        <p v-if="session.demo" class="hint">
          本机演示使用单库，未启用备库数量告警。
        </p>
        <div
          class="alertitem spread"
          v-for="warning in alerts"
          :key="warning.label"
        >
          <span
            ><b>{{ warning.label }}</b
            >{{ warning.message }}</span
          >
          <div v-if="warning.page" class="tools alertbatch">
            <button
              v-for="code in affected(warning.label)"
              class="link"
              :key="code"
              @click="emit('go', warning.page, code)"
            >
              查看 {{ code }}
            </button>
            <button
              v-if="!affected(warning.label).length"
              class="link"
              @click="emit('go', warning.page)"
            >
              查看详情
            </button>
          </div>
        </div>
        <p v-if="!alerts.length && !serviceAlerts.length" class="ok">本次检查没有待处理告警</p>
      </div>
      <div v-if="status.replicas.length" class="scroll">
        <table>
          <thead>
            <tr>
              <th>复制连接</th>
              <th>运行状态</th>
              <th>同步方式</th>
              <th>回放差距（字节）</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="(replica, i) in status.replicas">
              <td>{{ replica.name || Number(i) + 1 }}</td>
              <td>
                {{
                  replica.state === 'streaming'
                    ? '流复制中'
                    : replica.state || '未知'
                }}
              </td>
              <td>
                {{
                  (
                    {
                      sync: '同步',
                      quorum: '仲裁同步',
                      async: '异步',
                      potential: '候选同步',
                    } as Row
                  )[replica.sync] ||
                  replica.sync ||
                  '未知'
                }}
              </td>
              <td>{{ replica.bytes ?? '未知' }}</td>
            </tr>
          </tbody>
        </table>
      </div>
      <p>复制状态只反映本次查询。独立备份与恢复能力请以恢复演练结果为准。</p>
    </template>
  </section>
  <section v-if="tab === 'people' && admin" class="card tablecard">
    <div class="cardhead spread">
      <h2>人员账号</h2>
      <button class="primary" :disabled="offline" @click="open('accounts')">
        <Plus :size="16" />新增账号
      </button>
    </div>
    <div class="scroll">
      <table>
        <thead>
          <tr>
            <th>姓名</th>
            <th>登录账号</th>
            <th>岗位</th>
            <th>应急权限</th>
            <th>状态</th>
            <th>操作</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="u in match(s.people)" :key="u.login">
            <td>{{ u.full_name }}</td>
            <td>{{ u.login }}</td>
            <td>{{ session.roles[u.role_key] || '自定义角色' }}</td>
            <td>
              {{
                u.role_key === 'admin' ? '管理员' : u.emergency ? '已授权' : '—'
              }}
            </td>
            <td>
              <span class="pill" :class="{ warn: !u.enabled }">{{
                u.enabled ? '启用' : '停用'
              }}</span>
            </td>
            <td>
              <button
                class="link"
                v-if="
                  u.role_key !== 'custom' &&
                  u.login !== session.user &&
                  !session.roles[u.login]
                "
                :disabled="offline"
                @click="open('accounts', u)"
              >
                编辑账号</button
              ><span v-else>{{
                u.role_key === 'custom'
                  ? '请到系统管理维护'
                  : u.login === session.user
                    ? '当前账号'
                    : '系统账号'
              }}</span>
            </td>
          </tr>
          <tr v-if="!match(s.people).length">
            <td class="empty" colspan="6">
              {{
                offline
                  ? '联网后查看人员账号'
                  : query
                    ? '没有匹配的人员'
                    : '暂无人员账号，点击右上角新增'
              }}
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </section>
  <section v-if="tab === 'devices'" class="card tablecard">
    <div class="cardhead spread deviceHead">
      <div class="tools">
        <select v-model="line" aria-label="设备所属产线">
          <option v-for="l in s.lines" :value="l.id">
            {{ l.name }}
          </option></select
        ><span v-if="here" class="pill"
          >本机 · {{ here.line }} 号线 / {{ here.device }}</span
        >
      </div>
      <button
        v-if="session.onsite && !here && !session.can"
        class="primary"
        :disabled="offline"
        @click="open('activate')"
      >
        绑定本机
      </button>
    </div>
    <div class="scroll">
      <table>
        <thead>
          <tr>
            <th>工位</th>
            <th>设备号</th>
            <th>配对状态</th>
            <th>最近变更</th>
            <th>设备状态</th>
            <th v-if="canFault">操作</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="d in match(devices)" :key="d.device">
            <td>{{ d.station }}</td>
            <td>{{ d.device }}</td>
            <td>
              <span class="pill" :class="{ warn: !d.active }">{{
                d.local
                  ? '本机已绑定'
                  : d.active
                    ? '已绑定'
                    : d.pairing
                      ? '待配对'
                      : '未绑定'
              }}</span>
            </td>
            <td>{{ date(d.updated) }}</td>
            <td>
              <span v-if="d.fault" class="dangertext"
                >故障停用 · {{ d.fault.reason }}</span
              ><span v-else>正常</span>
            </td>
            <td v-if="canFault">
              <div class="tools">
                <button
                  v-if="
                    !session.can ||
                    session.can(d.fault ? 'deviceRestore' : 'deviceFault')
                  "
                  :class="['link', { dangertext: !d.fault }]"
                  :disabled="offline"
                  @click="open(d.fault ? 'deviceRestore' : 'deviceFault', d)"
                >
                  {{ d.fault ? '恢复设备' : '故障停用' }}
                </button>
                <template v-if="admin">
                  <button
                    v-if="!d.active"
                    class="link"
                    :disabled="offline"
                    @click="open('enroll', d)"
                  >
                    {{ d.pairing ? '重新生成' : '生成配对码' }}</button
                  ><button
                    class="link dangertext"
                    v-if="d.active || d.pairing"
                    :disabled="offline"
                    @click="open('revoke', d)"
                  >
                    解除设备
                  </button></template
                >
              </div>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
    <p class="hint">
      请在对应工位的浏览器中绑定。更换浏览器或清除站点数据前，先完成离线交账并解除设备。
    </p>
  </section>
  <section v-if="tab === 'printers'" class="card tablecard">
    <div class="cardhead spread">
      <h2>打印机</h2>
      <button
        v-if="permit('printer') && session.onsite"
        class="primary"
        :disabled="offline"
        @click="open('printer')"
      >
        <Plus :size="16" />登记打印机
      </button>
    </div>
    <div class="scroll">
      <table>
        <thead>
          <tr>
            <th>设备名称</th>
            <th>使用范围</th>
            <th>登记状态</th>
            <th v-if="permit('trialStart')">最近试打</th>
            <th
              v-if="
                (permit('printer') || permit('trialStart')) && session.onsite
              "
            >
              操作
            </th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="p in match(s.printers)" :key="p.name">
            <td>{{ p.name }}</td>
            <td>
              {{
                p.exclusive_line ? p.exclusive_line + ' 号线独享' : '多线共用'
              }}
            </td>
            <td>
              <span class="pill" :class="{ warn: !p.available }">{{
                p.available ? '可用' : '停用'
              }}</span>
            </td>
            <td v-if="permit('trialStart')">{{ lastTrial(p) }}</td>
            <td
              v-if="
                (permit('printer') || permit('trialStart')) && session.onsite
              "
            >
              <div class="tools">
                <button
                  class="link"
                  :disabled="offline || !p.available"
                  v-if="permit('trialStart')"
                  @click="trial = p"
                >
                  试打核验
                </button>
                <button
                  class="link"
                  :disabled="offline"
                  v-if="permit('printer')"
                  @click="open('printer', p)"
                >
                  编辑设备
                </button>
              </div>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
    <p class="hint">
      设备状态由管理员登记。在产线参数中选择主机和备用机，已有批次沿用开批时的设置。
    </p>
  </section>
  <div v-if="mode" class="overlay">
    <form class="dialog card" @submit.prevent="code ? close() : save()">
      <div class="spread">
        <h2>{{ titles[mode] }}</h2>
        <button type="button" aria-label="关闭" :disabled="busy" @click="close">
          <X :size="18" />
        </button>
      </div>
      <template v-if="code"
        ><p>{{ f.line }} 号线 · {{ f.target }}，请在目标设备上输入</p>
        <output>{{ code }}</output>
        <p>仅显示一次，10 分钟内有效。请交给该工位操作员。</p></template
      >
      <template v-else>
        <template v-if="mode === 'accounts'">
          <label
            >登录账号<input
              v-model.trim="f.login"
              required
              :disabled="!!f.revision"
              placeholder="3 至 32 位英文字母、数字或 . _ -"
              autocomplete="off"
              maxlength="32"
          /></label>
          <label
            >姓名<input v-model.trim="f.fullName" required maxlength="40"
          /></label>
          <label
            >岗位<select v-model="f.roleKey">
              <option v-for="(v, k) in session.roles" :value="k">
                {{ v }}
              </option>
            </select></label
          >
          <label v-if="f.roleKey === 'leader'"
            >应急权限<select v-model="f.emergency">
              <option :value="false">未授权</option>
              <option :value="true">允许核账、交接、补扣与盘点复核</option>
            </select></label
          >
          <label
            >账号状态<select v-model="f.enabled">
              <option :value="true">启用</option>
              <option :value="false">停用</option>
            </select></label
          >
          <label
            >{{ f.revision ? '重置密码（留空保留原密码）' : '初始密码'
            }}<input
              type="password"
              v-model="f.password"
              :required="!f.revision"
              minlength="12"
              maxlength="200"
              placeholder="至少 12 位"
              autocomplete="new-password"
          /></label>
          <small v-if="f.revision"
            >保存后需重新登录。停用、换岗或重置密码会冻结未交账额度。</small
          >
        </template>
        <template v-else-if="mode === 'printer'">
          <label
            >设备名称<input
              v-model.trim="f.name"
              :disabled="!!f.revision"
              required
              maxlength="64"
          /></label>
          <label
            >使用范围<select v-model="f.exclusive">
              <option :value="0">多线共用</option>
              <option v-for="l in s.lines" :value="l.id">
                {{ l.name }}独享
              </option>
            </select></label
          >
          <label
            >设备状态<select v-model="f.available">
              <option :value="true">可用</option>
              <option :value="false">停用</option>
            </select></label
          >
        </template>
        <label v-else-if="mode === 'activate'"
          >一次性配对码<input
            v-model.trim="f.code"
            required
            autocomplete="off"
            placeholder="输入管理员提供的配对码"
        /></label>
        <template v-else
          ><p>{{ f.line }} 号线 · {{ f.target }}</p>
          <p class="warntext">
            {{
              mode === 'deviceFault'
                ? '请先现场通知并隔离故障设备，离线终端收不到即时指令。未交账授权将冻结，请在报工与退料中核账后交接。'
                : mode === 'deviceRestore'
                  ? '确认设备已恢复并核清原机记录。恢复后不会返还已交接的物料。'
                  : mode === 'revoke'
                    ? '请通知现场停用旧设备。未交账额度将被冻结，须核账后再绑定。'
                    : '重新生成会使旧码失效。登记后该产线的演示账号也需要配对才能操作。'
            }}
          </p></template
        >
        <label v-if="mode !== 'activate'"
          >操作原因<input v-model.trim="f.note" required maxlength="200"
        /></label>
        <p class="dangertext" v-if="error">{{ error }}</p>
      </template>
      <div class="tools end">
        <button
          type="button"
          v-if="!code"
          class="btn"
          :disabled="busy"
          @click="close"
        >
          取消</button
        ><button class="primary" :disabled="busy || (!code && offline)">
          {{ code ? '完成' : busy ? '正在提交…' : '确认' }}
        </button>
      </div>
    </form>
  </div>
</template>
<style scoped>
.alertbatch {
  flex-wrap: wrap;
  overflow-wrap: anywhere;
}
.alertlist {
  margin: 20px 0 14px;
  display: grid;
  gap: 10px;
}
.alertitem {
  border-left: 3px solid #da9025;
  background: #fff8eb;
  padding: 12px 16px;
  gap: 12px;
  flex-wrap: wrap;
  border-radius: 4px;
  color: #815514;
}
.alertitem b {
  margin-right: 14px;
}
.ok {
  color: var(--green);
}

.stats {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(145px, 1fr));
  gap: 12px;
  margin: 20px 0;
}
.stats > div {
  padding: 16px;
  background: #f4f8fa;
  border-radius: 8px;
}
.stats h2 {
  margin-top: 8px;
  color: #087d70;
}
.tabs {
  margin-bottom: 18px;
  flex-wrap: wrap;
  gap: 8px;
}
.tabs button {
  gap: 7px;
}
.deviceHead,
.deviceHead .tools {
  flex-wrap: wrap;
  gap: 10px;
  height: auto;
}
.hint {
  padding: 14px 20px;
  font-size: 13px;
  color: #587081;
  line-height: 1.65;
}
output {
  display: block;
  font-size: 22px;
  font-weight: 600;
  color: #007769;
  letter-spacing: 2px;
  padding: 12px 0;
  overflow-wrap: anywhere;
}
.dialog p {
  margin-top: 14px;
  line-height: 1.6;
}
.end {
  justify-content: flex-end;
}
</style>

<style scoped>
.migrations {
  margin: 16px 0;
  padding: 14px 16px;
  border: 1px solid #dbe6ee;
  border-radius: 10px;
  font-size: 14px;
}
.migrations summary {
  cursor: pointer;
  font-weight: 600;
}
.migrations div {
  display: grid;
  gap: 6px;
  margin-top: 12px;
  padding-top: 12px;
  border-top: 1px solid #e8eef3;
}
.migrations code,
.migrations span {
  color: #52677c;
}
.migrations code {
  overflow-wrap: anywhere;
  font-size: 12px;
}
</style>
