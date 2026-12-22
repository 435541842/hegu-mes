<script setup lang="ts">
import { shellFailed, shellWaiting } from './offlineShell';
import { ref, computed, watch } from 'vue';
import { request, date, type Row } from './api';
import { download } from './excel';
const props = defineProps<{
  mode: string;
  s: Row;
  session: Row;
  offline: boolean;
}>();
const emit = defineEmits(['reload']);
const line = ref(1),
  log = ref<Row[]>([]),
  onlyFailures = ref(false),
  ops = ref<Row>(),
  message = ref(''),
  busy = ref(false);
const filtered = computed(() =>
  log.value.filter((r) => !onlyFailures.value || r.outcome === '登录失败'),
);
let generation = 0;
async function load() {
  const n = ++generation;
  message.value = '';
  ops.value = undefined;
  log.value = [];
  if (props.offline) {
    busy.value = false;
    return;
  }
  busy.value = true;
  try {
    const result = await request(
      props.mode === 'access' ? 'access-log' : 'operations',
    );
    if (n !== generation) return;
    if (props.mode === 'access') log.value = result;
    else ops.value = result;
  } catch {
    if (n === generation) message.value = '读取失败，请刷新确认登录状态。';
  } finally {
    if (n === generation) busy.value = false;
  }
}
watch(() => props.offline, load, { immediate: true });
const checks = computed(() => {
  const s = props.s;
  const cfg = s.lines?.find((l: Row) => l.id === line.value)?.config || {};
  const devices = (cfg.stations || '投料岗=D01|包装岗=D02')
    .split('|')
    .flatMap((group: string) => group.split('=')[1]?.split(',') || [])
    .map((d: string) => d.trim());
  const result: { title: string; ok: boolean; detail: string }[] = [];
  function add(title: string, ok: boolean, detail: string) {
    result.push({ title, ok, detail });
  }
  add(
    '现场正式入口',
    !props.session.demo &&
      props.session.onsite &&
      location.protocol === 'https:',
    props.session.demo
      ? '开发演示环境'
      : props.session.onsite
        ? '厂内'
        : '远程管理入口',
  );
  const replicas =
    ops.value?.replicas?.filter((r: Row) => r.state === 'streaming') || [];
  add(
    '数据库主备',
    !!ops.value?.writable &&
      replicas.length >= 2 &&
      replicas.some((r: Row) => ['sync', 'quorum'].includes(r.sync)),
    replicas.length + ' 台流复制 · 需可写主库和同步备库',
  );
  add(
    '浏览器离线能力',
    !!navigator.serviceWorker?.controller && !!window.indexedDB && !shellFailed.value && !shellWaiting.value,
    shellFailed.value ? '离线资源更新未完成，请联网重试' : shellWaiting.value ? '新版待启用，请完成当班操作后关闭全部 MES 页签重开' :
      '需已接管页面的 Service Worker 和 IndexedDB，首次访问后可刷新复核',
  );
  add(
    '浏览器相机接口',
    !!navigator.mediaDevices?.getUserMedia,
    '打开扫码页验证相机授权和现场识读',
  );
  const staff = (s.people || []).filter((p: Row) => p.enabled);
  const roles = [
    ['warehouse', '仓管'],
    ['qc', '质检'],
    ['operator', '线长'],
    ['worker', '操作员'],
  ];
  const missing = roles
    .filter(([k]) => !staff.some((p: Row) => p.role_key === k))
    .map(([, label]) => label);
  add(
    '岗位账号',
    !missing.length,
    missing.length
      ? '待配置 ' + missing.join('、')
      : '已启用仓管、质检、线长、操作员账号',
  );
  const reviewers = staff.filter((p: Row) =>
    ['qc', 'admin'].includes(p.role_key),
  );
  add(
    '召回复核账号',
    reviewers.length >= 2,
    '已启用质检或管理员 ' + reviewers.length + ' 人，须由不同人员操作',
  );
  for (const d of devices) {
    const test = s.scanners?.find(
      (t: Row) => t.line === line.value && t.device === d,
    );
    add(
      '扫码联调 ' + d,
      !!test?.passed,
      test?.passed
        ? test.mode + '通过 ' + date(test.finished)
        : test?.note || '当前设备尚未回扫通过',
    );
    const terminal = s.terminals?.find(
      (t: Row) => t.line === line.value && t.device === d && t.active,
    );
    const fault = s.faults?.find(
      (f: Row) => f.line === line.value && f.device === d,
    );
    add(
      '工位设备 ' + d,
      !!terminal && !fault,
      fault ? '故障未恢复' : terminal ? '已配对' : '尚未配对',
    );
  }
  for (const [label, name] of [
    ['主打印机', cfg.printer || '包装区 01'],
    ['备用机', cfg.backup || '包装区 02'],
  ]) {
    const p = s.printers?.find((r: Row) => r.name === name);
    const trial = s.trials?.find(
      (r: Row) => r.printer === name && r.revision === p?.revision,
    );
    add(
      label + ' · ' + name,
      !!(p?.available && trial?.passed),
      !p?.available
        ? '不可用'
        : trial?.passed
          ? '试打通过 ' + date(trial.finished)
          : '当前配置尚未试打通过',
    );
  }
  const batches = new Set(
    s.orders?.filter((o: Row) => o.line === line.value).map((o: Row) => o.code),
  );
  const codes = new Set(
    s.batches?.filter((b: Row) => batches.has(b.wo)).map((b: Row) => b.code),
  );
  const issues =
    (s.batches || []).filter(
      (b: Row) => codes.has(b.code) && ['召回中', '隔离中'].includes(b.recall),
    ).length +
    (s.checks || []).filter(
      (c: Row) => codes.has(c.batch) && !c.passed && !c.recheck,
    ).length;
  add('质量异常', !issues, issues + ' 项未完成的质检或召回');
  const grants = (s.grants || []).filter((g: Row) =>
    s.allocations?.some(
      (a: Row) => a.id === g.allocation && codes.has(a.batch),
    ),
  );
  add('离线交账', !grants.length, grants.length + ' 笔未结授权');
  const interrupted = (s.jobs || []).filter(
    (j: Row) =>
      codes.has(j.batch) && ['待恢复', '待核实', '发送中'].includes(j.state),
  );
  add('打印任务', !interrupted.length, interrupted.length + ' 项中断或发送中');
  return result;
});
function save() {
  download('试点自检-' + line.value + '号线', [
    ['产线', '设备快照时间', '运行状态时间', '检查人'],
    [line.value, props.s.now, ops.value?.at, props.session.user],
    ['检查项', '结果', '说明'],
    ...checks.value.map((c) => [c.title, c.ok ? '通过' : '待核对', c.detail]),
    ['本表仅记录系统自检，现场实测与签字另行确认'],
  ]);
}
</script>
<template>
  <section class="card padded readiness">
    <div class="spread">
      <h2>{{ mode === 'access' ? '登录审计' : '单线试点自检' }}</h2>
      <div class="tools">
        <select
          v-if="mode === 'readiness'"
          v-model="line"
          aria-label="试点产线"
        >
          <option v-for="l in s.lines" :value="l.id">{{ l.name }}</option>
        </select>
        <label v-else
          ><input type="checkbox" v-model="onlyFailures" />只看登录失败</label
        >
        <button
          class="btn"
          :disabled="offline || busy"
          @click="
            emit('reload');
            load();
          "
        >
          重新检查
        </button>
        <button v-if="ops && !offline" class="primary" @click="save">
          导出自检表
        </button>
      </div>
    </div>
    <p v-if="offline || message || busy" role="status">
      {{ offline ? '已断网，请联网后复核' : message || '读取中…' }}
    </p>
    <template v-else-if="mode === 'access'">
      <p>
        最近 100 条访问记录 · 失败
        {{ log.filter((r) => r.outcome === '登录失败').length }} 次
      </p>
      <div class="scroll">
        <table>
          <thead>
            <tr>
              <th>时间</th>
              <th>账号</th>
              <th>入口</th>
              <th>结果</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="r in filtered" :key="r.id">
              <td>{{ date(r.at) }}</td>
              <td>{{ r.login }}</td>
              <td>{{ r.onsite ? '厂内' : '远程' }}</td>
              <td :class="{ dangertext: r.outcome === '登录失败' }">
                {{ r.outcome }}
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </template>
    <template v-else-if="ops">
      <p>
        运行状态采集于 {{ date(ops.at) }} ·
        {{ checks.filter((c) => !c.ok).length }}
        项待核对。按当前产线配置检查，实际批次可能使用旧配置。
      </p>
      <div v-for="c in checks" class="check" :key="c.title">
        <span :class="['pill', c.ok ? '' : 'warn']">{{
          c.ok ? '通过' : '待核对'
        }}</span>
        <b>{{ c.title }}</b
        ><span>{{ c.detail }}</span>
      </div>
      <p>
        仍需现场验收扫码、打印、网络断开与恢复、备份还原及实物数量。结果仅用于试点准备。
      </p>
    </template>
  </section>
</template>
<style scoped>
.readiness {
  font-size: 14px;
}
.tools,
.spread {
  flex-wrap: wrap;
  gap: 10px;
}
input,
select {
  width: auto;
}
p {
  color: #54687b;
  line-height: 1.6;
}
.check {
  display: grid;
  grid-template-columns: 75px 200px 1fr;
  gap: 10px;
  border-top: 1px solid #e2eaf2;
  padding: 14px 0;
  align-items: center;
}
.pill {
  justify-self: start;
}
@media (max-width: 680px) {
  .check {
    grid-template-columns: 70px 1fr;
  }
  .check span:last-child {
    grid-column: 2;
  }
}
</style>
