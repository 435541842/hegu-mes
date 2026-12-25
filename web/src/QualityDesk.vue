<script setup lang="ts">
import { computed, ref, watch, onBeforeUnmount } from 'vue';
import {
  RefreshCw,
  Plus,
  Search,
  ClipboardCheck,
  ShieldAlert,
  CalendarClock,
} from 'lucide-vue-next';
import { actions, request, date, fmt, type Row } from './api';
import QualityDialog from './QualityDialog.vue';
import QualityChart from './QualityChart.vue';
import { defineAsyncComponent } from 'vue';
const IndustryLab=defineAsyncComponent(()=>import('./IndustryLab.vue'));
const specialty=ref(false);
const props = defineProps<{
  menu: string;
  session: Row;
  device: string;
  onsite: boolean;
  offline: boolean;
}>();
const emit = defineEmits(['reload', 'toast']);
const sections: Row = {
  qms: {
    tasks: '检验任务',
    cases: '不合格与 CAPA',
    samples: '留样管理',
    records: '检验记录',
  },
  qstandards: { current: '现行标准', versions: '版本历史' },
  qanalysis: {
    loss: '异常与质量成本',
    spc: 'SPC 控制图',
    vendors: '供应商评分',
  },
};
const titles: Row = {
  qms: '质量作业',
  qstandards: '检验标准',
  qanalysis: '质量分析',
};
const descriptions: Row = {
  qms: '收货后检验来料，生产中巡检，结批后检验成品。抽检通过后仍需办理原有放行手续。',
  qstandards: '按编码和阶段发布抽样方案。每个批次使用收货或开工时的版本。',
  qanalysis: '按检验记录统计，全期汇总。质量损失按执行处置时登记的金额计算。',
};
const stats = [
  ['waiting', '待抽检', 'tasks', ClipboardCheck],
  ['held', '隔离处理中', 'cases', ShieldAlert],
  ['due', '7 天内到期及逾期', 'samples', CalendarClock],
] as const;
const tabs = sections[props.menu],
  tab = ref(Object.keys(tabs)[0]),
  page = ref(0),
  q = ref(''),
  model = ref<Row>({}),
  op = ref(''),
  row = ref<Row>({}),
  error = ref(''),
  loading = ref(false);
const rows = computed<Row[]>(() => model.value.rows || []);
const labels: Row = { IQC: '来料', IPQC: '制程', FQC: '成品' };
let seq = 0,
  timer = 0;
async function read() {
  const id = ++seq;
  clearTimeout(timer);
  if (props.offline) {
    loading.value = false;
    model.value = {};
    return;
  }
  loading.value = true;
  try {
    const data = await request(
      props.menu +
        '?' +
        new URLSearchParams({
          section: tab.value,
          page: String(page.value),
          q: q.value,
        }),
    );
    if (id === seq) {
      model.value = data;
      error.value = '';
    }
  } catch (e: any) {
    if (id === seq) {
      error.value = e.message;
      model.value = {};
    }
  } finally {
    if (id === seq) loading.value = false;
  }
}
function go(k: string, filter = '') {
  tab.value = k;
  q.value = filter;
  page.value = 0;
  model.value = {};
  read();
}
watch(
  q,
  () => {
    seq++;
    clearTimeout(timer);
    page.value = 0;
    loading.value = true;
    timer = window.setTimeout(read, 240);
  },
  { flush: 'sync' },
);
watch(() => props.offline, read, { immediate: true });
onBeforeUnmount(() => {
  seq++;
  clearTimeout(timer);
});
function may(k: string) {
  if (!k || props.offline || (!props.onsite && k !== 'qSpec')) return false;
  if (props.session.can) return props.session.can(k);
  return (
    ['qc', 'admin'].includes(props.session.roleKey) ||
    (props.session.roleKey === 'leader' &&
      ['qPlan', 'qApprove', 'qExecute'].includes(k))
  );
}
function next(t: Row) {
  if (t.verification) return '';
  if (t.execution) return t.plan !== '返工' || t.retest ? 'qVerify' : '';
  const map: Row = { 隔离: 'qPlan', 待审批: 'qApprove', 待执行: 'qExecute' };
  return map[t.status] || '';
}
function open(k: string, r: Row = {}) {
  if (may(k) && !loading.value) {
    op.value = k;
    row.value = r;
  }
}
function saved(res: Row, p: Row) {
  const k = op.value;
  op.value = '';
  emit(
    'toast',
    res.issue
      ? '不合格 · 已隔离 ' + res.issue
      : actions[k] + '成功' + (res.passed ? ' · 合格' : ''),
  );
  if (res.issue) go('cases', res.issue);
  else if (k === 'qSpec') go('current', p.item);
  else if (k === 'qInspect' && row.value.status === '待复检')
    go('cases', p.target);
  else read();
  emit('reload');
}
function inspectable(t: Row) {
  return (
    (['待检', '待复检'].includes(t.status) ||
      (t.stage === 'IPQC' && t.status === '合格')) &&
    (t.stage === 'IQC'
      ? t.physical === '待检'
      : t.stage === 'IPQC'
        ? t.physical === '生产中'
        : ['已结批', '待放行'].includes(t.physical))
  );
}
</script>
<template>
  <IndustryLab v-if="specialty" :design="menu==='qstandards'" :offline="offline" :onsite="onsite"
    @back="specialty=false;read()" />
  <section v-else class="fin quality">
    <div class="spreadline">
      <div>
        <h1>{{ titles[menu] }}</h1>
        <p>{{ descriptions[menu] }}</p>
      </div>
      <div class="inlineops">
        <button v-if="menu!=='qanalysis'" class="btn" @click="specialty=true" :disabled="offline">
          {{ menu==='qstandards'?'行业标准':'专项质检' }}
        </button>
        <button class="btn" @click="read" :disabled="loading || offline">
          <RefreshCw :size="15" />刷新
        </button>
        <button
          v-if="menu === 'qstandards' && may('qSpec')"
          class="primary"
          @click="open('qSpec')"
          :disabled="loading"
        >
          <Plus :size="16" />新建标准
        </button>
      </div>
    </div>
    <div class="qstats" v-if="menu === 'qms'">
      <button v-for="[key, title, k, icon] in stats" :key="key" @click="go(k)">
        <component :is="icon" :size="20" /><span>{{ title }}</span
        ><b>{{ model.stats?.[key] ?? '—' }}</b>
      </button>
    </div>
    <div class="switcher">
      <button
        v-for="(v, k) in tabs"
        :key="k"
        :class="{ chosen: tab === k }"
        @click="go(String(k))"
      >
        {{ v }}
      </button>
    </div>
    <div class="spreadline">
      <label class="filterbox"
        ><Search :size="16" /><input
          type="search"
          v-model="q"
          aria-label="搜索质量记录"
          :placeholder="
            tab === 'vendors'
              ? '搜索供应商'
              : menu === 'qms'
                ? '批号、编码、异常单或状态'
                : '搜索阶段或编码'
          " /></label
      ><small v-if="loading">读取中…</small>
    </div>
    <p v-if="tab === 'spc'">
      按标准版本和项目分组。用前 5 至 29
      个均值的移动极差估计控制限，最新点单独判断。控制限与产品规格分别显示。
    </p>
    <p v-if="tab === 'vendors'">
      按来料终判合格批数占已判定批数的百分比评分，待检和历史未判定批次不计。
    </p>
    <p v-if="tab === 'cases'">
      处置申请与审批须由不同账号完成。返工后重新抽检，再由执行人以外的质检员验证措施。
    </p>
    <div v-if="offline || error" class="blank warn">
      {{ offline ? '质量管理需要联网，现场作业请使用厂内入口。' : error }}
    </div>
    <div v-else-if="!rows.length && !loading" class="blank">
      {{
        q
          ? '未找到匹配的记录'
          : tab === 'tasks'
            ? '暂无检验任务。启用标准后，新收货和新开工的批次会自动出现在这里。'
            : tab === 'current'
              ? '尚未发布标准。请先确认物料或产品编码、抽样数量与检验限值。'
              : '暂无记录'
      }}
    </div>
    <article v-for="(t, i) in rows" :key="tab + i">
      <QualityChart v-if="tab === 'spc'" :row="t" />
      <template v-else-if="tab === 'vendors'"
        ><div class="spreadline">
          <h2>{{ t.supplier }}</h2>
          <strong>{{ t.score }} 分</strong>
        </div>
        <progress :value="t.score" max="100" />
        <p>
          已判 {{ t.batches }} 批 · 合格 {{ t.passed }} 批 · 不合格
          {{ t.batches - t.passed }} 批
        </p></template
      >
      <template v-else-if="tab === 'loss'">
        <div class="spreadline">
          <h2>{{ t.stage }} · {{ t.item }}</h2>
          <strong>损失 ¥{{ fmt(t.loss) }}</strong>
        </div>
        <div class="figures">
          <span
            >检验次数<b>{{ t.inspections }}</b></span
          ><span
            >不合格次数<b>{{ t.failures }}</b></span
          ><span
            >待验证异常<b>{{ t.pending }}</b></span
          ><span
            v-for="(v, k) in { rework: '返工', scrap: '报废', returns: '退货' }"
            :key="k"
            >{{ v }}损失<b>¥{{ fmt(t[k]) }}</b></span
          >
        </div>
      </template>
      <template v-else-if="tab === 'samples'">
        <div class="spreadline">
          <h2>{{ t.target }}</h2>
          <strong :class="{ warn: !t.disposal && t.remaining <= 7 }">{{
            t.disposal
              ? '已处置'
              : t.remaining < 0
                ? '逾期 ' + -t.remaining + ' 天'
                : t.remaining === 0
                  ? '今日到期'
                  : '剩余 ' + t.remaining + ' 天'
          }}</strong>
        </div>
        <p>
          {{ t.item }} · {{ t.line }} 号线 · 留样 {{ t.sample }} 份 ·
          {{ date(t.released) }} 放行 · {{ t.due }} 到期
        </p>
        <p v-if="t.disposal">{{ t.actor }} · {{ t.note }}</p>
        <button
          class="btn"
          v-else-if="may('qDispose') && t.remaining <= 0"
          @click="open('qDispose', { ...t, stage: 'FQC' })"
        >
          留样处置
        </button>
      </template>
      <template v-else>
        <div class="spreadline">
          <h2>
            <span class="stage">{{ t.stage }} {{ labels[t.stage] }}</span>
            {{ t.issue || t.target || t.item }}
          </h2>
          <strong v-if="menu === 'qstandards'"
            >V{{ t.version }} · {{ t.enabled ? '启用' : '停用' }}</strong
          >
          <strong v-else-if="tab === 'records'" :class="{ warn: !t.passed }"
            >{{ t.passed ? '合格' : '不合格' }} · {{ t.defects }} 件超限</strong
          >
          <strong
            v-else
            :class="{ warn: t.status !== '合格' && !t.verification }"
            >{{ t.verification ? '已验证' : t.status }}</strong
          >
        </div>
        <p v-if="t.target">
          {{ t.issue ? t.target + ' · ' : '' }}{{ t.item }} · V{{ t.version }} ·
          {{ t.zone || t.line + ' 号线' }} · {{ t.supplier || t.wo }} ·
          {{ t.physical }}
        </p>
        <p v-if="t.at">{{ date(t.at) }} · {{ t.actor }} · {{ t.note }}</p>
        <p>
          抽 {{ t.samples }} 件 · 允许 {{ t.accept }} 件不合格
          {{ t.retention ? ' · 留样 ' + t.retention + ' 天' : '' }}
        </p>
        <div class="inlineops limits">
          <span v-for="m in t.tests" :key="m.name"
            >{{ m.name }} {{ m.low }} ~ {{ m.high }} {{ m.unit }}</span
          >
        </div>
        <details v-if="t.readings">
          <summary>实测明细 · {{ t.defects }} 件超限</summary>
          <p v-for="(values, n) in t.readings" :key="n">
            第 {{ Number(n) + 1 }} 件　<span
              v-for="(v, j) in values"
              :key="j"
              :class="{ warn: v < t.tests[j].low || v > t.tests[j].high }"
              >{{ t.tests[j].name }} {{ v }} {{ t.tests[j].unit }}　</span
            >
          </p>
        </details>
        <template v-if="tab === 'cases' && t.plan"
          ><div class="figures">
            <span
              >处置方案<b>{{ t.plan }}</b></span
            ><span
              >责任人<b>{{ t.owner_name }}</b></span
            ><span
              >完成期限<b :class="{ warn: t.overdue }">{{ t.due }}</b></span
            ><span
              >质量损失<b>{{
                t.cost == null ? '待登记' : '¥' + fmt(t.cost)
              }}</b></span
            >
          </div>
          <p>原因　{{ t.cause }}</p>
          <p>措施　{{ t.prevention }}</p>
          <p>
            申请 {{ t.proposer }} · 审批 {{ t.approver || '—' }} · 执行
            {{ t.executor || '—' }} · 验证 {{ t.verifier || '—' }}
          </p>
          <p v-if="t.approval_note">审批记录　{{ t.approval_note }}</p>
          <p v-if="t.execution_note">执行记录　{{ t.execution_note }}</p>
          <p v-if="t.verification_note">
            验证记录　{{ t.verification_note }}
          </p></template
        >
        <div
          class="inlineops use"
          v-if="!['versions', 'records'].includes(tab)"
        >
          <button
            v-if="tab === 'current' && may('qSpec')"
            class="btn"
            @click="open('qSpec', t)"
          >
            修订标准
          </button>
          <button
            v-if="tab === 'current'"
            class="link"
            @click="go('versions', t.item)"
          >
            查看版本
          </button>
          <button
            v-if="tab === 'tasks' && inspectable(t) && may('qInspect')"
            class="primary"
            @click="open('qInspect', t)"
          >
            {{ t.status === '待复检' ? '返工复检' : '抽样检验' }}
          </button>
          <button
            v-if="tab === 'tasks' && !['待检', '合格'].includes(t.status)"
            class="link"
            @click="go('cases', t.target)"
          >
            查看处置
          </button>
          <button
            v-if="tab === 'cases' && may(next(t))"
            class="primary"
            @click="open(next(t), t)"
          >
            {{ actions[next(t)] }}
          </button>
          <button
            v-if="tab === 'cases' && t.status === '待复检'"
            class="btn"
            @click="go('tasks', t.target)"
          >
            前往复检
          </button>
          <button
            v-if="menu === 'qms'"
            class="link"
            @click="go('records', t.target)"
          >
            检验记录
          </button>
        </div>
      </template>
    </article>
    <div class="inlineops" v-if="page || model.more">
      <button
        class="btn"
        :disabled="!page || loading"
        @click="
          page--;
          read();
        "
      >
        上一页</button
      >第 {{ page + 1 }} 页<button
        class="btn"
        :disabled="!model.more || loading"
        @click="
          page++;
          read();
        "
      >
        下一页
      </button>
    </div>
    <QualityDialog
      v-if="op"
      :op="op"
      :row="row"
      :device="device"
      :disabled="!may(op)"
      @saved="saved"
      @close="op = ''"
    />
  </section>
</template>
<style scoped src="./desk.css"></style>
<style scoped>
.qstats {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 12px;
  margin-top: 18px;
}
.qstats button {
  background: white;
  border: 1px solid #dde7ee;
  border-radius: 12px;
  display: grid;
  grid-template-columns: auto 1fr auto;
  align-items: center;
  gap: 10px;
  color: #476074;
  text-align: left;
  padding: 16px;
}
.qstats b {
  font-size: 23px;
  color: #123957;
}
.qstats svg {
  color: #087f74;
}
.qstats button:nth-child(2) svg {
  color: #b55523;
}
.limits {
  margin: 12px 0;
  gap: 6px;
}
.limits span,
.stage {
  font-size: 13px;
  color: #345671;
  border-radius: 6px;
  background: #eff4f9;
  padding: 5px 9px;
}
.stage {
  background: #e6f6f1;
  color: #057665;
  display: inline-block;
}
progress {
  width: 100%;
  height: 8px;
  accent-color: #087f74;
  margin-top: 14px;
}
@media (max-width: 650px) {
  .qstats {
    gap: 6px;
  }
  .qstats button {
    grid-template-columns: auto;
    gap: 6px;
    font-size: 12px;
    padding: 10px;
  }
  .qstats span {
    min-height: 34px;
  }
  .qstats svg {
    display: none;
  }
  h2 {
    font-size: 16px;
  }
}
</style>
