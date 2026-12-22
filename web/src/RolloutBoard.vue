<script setup lang="ts">
import { computed, ref } from 'vue';
import { download } from './excel';
import { date, type Row } from './api';

const props = defineProps<{
  board: Row;
  user: string;
  blocked: boolean;
  stale: boolean;
}>();
const emit = defineEmits<{ save: [payload: Row] }>();
const lines = computed<Row[]>(() => props.board.facts.lines);
const rollout = computed(() => props.board.rollout);
const rows = computed<Row[]>(() => rollout.value.plan.rows);
const waves = computed(() =>
  [...new Set(rows.value.map((r) => Number(r.wave)))].sort((a, b) => b - a),
);
const group = (n: number) => rows.value.filter((r) => r.wave === n);
const current = (n: number) => group(n).filter((r) => r.status !== '已回退');
const detail = (n: number) => lines.value.find((x) => x.id === n);
const selectable = computed(() =>
  lines.value.filter(
    (l) =>
      l.id !== props.board.line &&
      !rows.value.some((r) => r.line === l.id && r.status !== '已回退'),
  ),
);
const selected = ref<number[]>([]);
const draft = ref<Row>();
const evidence = ref('');
const locked = computed(() => props.blocked || props.stale);
const canStart = computed(
  () => !!rollout.value.admission && !rows.value.some((r) => r.pending),
);
const proof = (r: Row) => rollout.value.proofs[r.line];
function choose(action: string, wave: number, ids: number[], batch = '') {
  evidence.value = '';
  draft.value = { action, wave, lines: [...ids], batch };
}
function save() {
  if (!draft.value || props.blocked || evidence.value.trim().length < 4) return;
  const action = draft.value.action;
  if (props.stale && !action.includes('回退')) return;
  emit('save', {
    item: '灰度投产',
    decision: action.includes('回退')
      ? '撤回'
      : ['审批', '验收', '恢复'].includes(action)
        ? '签核'
        : '通过',
    evidence: evidence.value.trim(),
    rollout: draft.value,
  });
}
function exportPlan() {
  const b = props.board;
  download('灰度投产-' + b.facts.factory + '-' + b.revision, [
    [
      '灰度投产清单',
      b.demo ? '演练 · 不可用于正式切换' : '现场快照',
      b.facts.factory,
      b.release,
      b.facts.checked,
    ],
    [
      '试点线',
      b.line,
      '当前扩线批准',
      b.rollout.admission || '未生效',
      '流水',
      b.revision,
    ],
    [
      '批次',
      '产线',
      '状态',
      '建批',
      '审批',
      '放线',
      '验收',
      '扩线批准',
      '成品批号',
      '恢复复核',
      '在产工单',
      '离线授权',
    ],
    ...rows.value.map((r) => [
      r.wave,
      r.line,
      r.status,
      r.planner,
      r.approver,
      r.operator,
      r.reviewer,
      r.admission,
      r.batch || proof(r)?.batch?.code || '',
      r.resumedBy,
      detail(r.line)?.running,
      detail(r.line)?.offline,
    ]),
  ]);
}
</script>
<template>
  <section class="rollout" aria-label="多产线灰度投产">
    <div class="rollout-heading">
      <div>
        <h3>多产线灰度投产</h3>
        <small
          >试点基线 {{ board.line ? board.line + ' 号线' : '待签核' }} · 检查于
          {{ date(board.facts.checked) }}</small
        >
      </div>
      <button class="btn" :disabled="!rows.length" @click="exportPlan">
        导出推广清单
      </button>
    </div>
    <div class="summary">
      <div>
        <small>已建批次</small><b>{{ rollout.plan.number }}</b>
      </div>
      <div>
        <small>待审批或放线</small
        ><b>{{
          rows.filter((r) => r.status === '待审批' || r.status === '待放线')
            .length
        }}</b>
      </div>
      <div>
        <small>观察中 / 暂停</small
        ><b
          >{{ rows.filter((r) => r.status === '观察中').length }} /
          {{ rows.filter((r) => r.status === '观察暂停').length }}</b
        >
      </div>
      <div>
        <small>验收通过</small
        ><b>{{ rows.filter((r) => r.status === '已验收').length }}</b>
      </div>
    </div>
    <p v-if="!rollout.enforced" class="notice">
      未配置试点基线，服务端不限制生产线范围。演练记录不会限制普通部署。
    </p>
    <p v-if="!rollout.admission" class="notice">
      暂停新增放线。请前往验收登记核对扩线批准、整班凭据和未结异常。回退仍可办理。
    </p>
    <p v-else>
      扩线批准 #{{ rollout.admission }} ·
      {{ board.demo ? '演练授权' : '有效' }}。审批后仍须逐线确认。
    </p>
    <p v-if="rows.some((r) => r.status === '观察暂停')" class="notice">
      换班、凭据过期或撤回后，观察线暂停，已验收线可继续。请通知离线工位停工并核账，取得新扩线批准后，由放线人以外的管理员逐线复核恢复。
    </p>
    <p v-if="stale" class="notice">
      快照已过期，请刷新后继续。回退仍须服务器核对最新流水。
    </p>
    <form v-if="draft" class="card" @submit.prevent="save">
      <h3>
        {{ draft.wave ? '第 ' + draft.wave + ' 批' : '新批次' }} ·
        {{ draft.action }}
      </h3>
      <p>
        本次涉及 {{ draft.lines.join('、') }} 号线
        {{ draft.batch ? ' · 成品 ' + draft.batch : '' }}
      </p>
      <p v-if="draft.action.includes('回退')" class="notice">
        立即撤销所选生产权限。请同步通知断网工位停工，保留原始数据并核对在途工单、离线授权和库存。不会自动撤销已完成业务。
      </p>
      <p v-if="['放线', '恢复'].includes(draft.action)">
        确认人员、设备、期初库存和现场隔离措施均已到位。放线后允许该线生产。
      </p>
      <label
        >变更单号或现场依据<input
          v-model="evidence"
          aria-label="推广依据"
          maxlength="300"
          placeholder="填写至少 4 个字符"
          :disabled="blocked"
          required
      /></label>
      <div class="actions">
        <button
          class="primary"
          :disabled="
            blocked ||
            (stale && !draft.action.includes('回退')) ||
            evidence.trim().length < 4
          "
        >
          确认{{ draft.action }}
        </button>
        <button
          type="button"
          class="btn"
          :disabled="blocked"
          @click="draft = undefined"
        >
          取消
        </button>
      </div>
    </form>
    <template v-else>
      <div class="card" v-if="!rows.some((r) => r.pending)">
        <div class="rollout-heading">
          <h3>选择下一批产线</h3>
          <button
            class="primary"
            :disabled="locked || !canStart || !selected.length"
            @click="choose('建批', 0, selected)"
          >
            提交批次
          </button>
        </div>
        <div class="options">
          <label v-for="l in selectable" :key="l.id">
            <input
              type="checkbox"
              :aria-label="'选择 ' + l.id + ' 号线'"
              v-model="selected"
              :value="l.id"
              :disabled="locked || !canStart"
            />
            {{ l.name }}
            <small>{{ l.usable ? '已配对' : '待配对' }}</small></label
          >
        </div>
      </div>
      <p v-else>请先验收或回退本批所有待处理产线，再提交下一批。</p>
      <article class="card" v-for="wave in waves" :key="wave">
        <div class="rollout-heading">
          <div>
            <h3>第 {{ wave }} 批</h3>
            <small>建批 {{ group(wave)[0].planner }}</small>
          </div>
          <div class="actions">
            <button
              v-if="current(wave).some((r) => r.status === '待审批')"
              class="primary"
              :disabled="
                locked ||
                group(wave)[0].planner === user ||
                group(wave)[0].admission !== rollout.admission
              "
              @click="
                choose(
                  '审批',
                  wave,
                  current(wave).map((r) => r.line),
                )
              "
            >
              审批批次
            </button>
            <button
              v-if="current(wave).length"
              class="btn danger"
              :disabled="blocked"
              @click="
                choose(
                  '整批回退',
                  wave,
                  current(wave).map((r) => r.line),
                )
              "
            >
              整批回退
            </button>
          </div>
        </div>
        <div class="lane" v-for="r in group(wave)" :key="r.line">
          <div>
            <b>{{ detail(r.line)?.name || r.line + ' 号线' }}</b>
            <span :class="{ enabled: r.enabled }">{{ r.status }}</span>
            <p>
              工单在产 {{ detail(r.line)?.running }} · 离线授权
              {{ detail(r.line)?.offline }} ·
              {{ detail(r.line)?.usable ? '终端已配对' : '终端待核查' }}
            </p>
            <small
              >审批 {{ r.approver || '—' }}　放线 {{ r.operator || '—' }}　验收
              {{ r.reviewer || '—' }}</small
            >
            <p>
              本线批准 #{{ r.admission
              }}<span v-if="r.resumedBy"> · 恢复复核 {{ r.resumedBy }}</span>
            </p>
            <p v-if="r.batch">已核对批号 {{ r.batch }}</p>
            <p v-if="proof(r)">
              {{ proof(r).batch?.code || '尚无新成品批次' }} · 投料
              {{ proof(r).feeds }} 笔 · 确认产量 {{ proof(r).confirmed }} ·
              {{ proof(r).gaps.join('、') || '核对通过' }}
            </p>
            <p
              v-if="detail(r.line)?.paused || detail(r.line)?.calling"
              class="notice"
            >
              请先核对停线或安灯记录。
            </p>
            <p
              v-if="
                ['待审批', '待放线'].includes(r.status) &&
                rollout.admission &&
                r.admission !== rollout.admission
              "
              class="notice"
            >
              批准已变更，请回退未启用的产线并重新建批。
            </p>
          </div>
          <div class="actions">
            <button
              class="primary"
              v-if="r.status === '待放线'"
              :disabled="locked || r.admission !== rollout.admission"
              @click="choose('放线', wave, [r.line])"
            >
              放线
            </button>
            <button
              class="primary"
              v-if="r.status === '观察暂停'"
              :disabled="
                locked ||
                !rollout.admission ||
                r.admission === rollout.admission ||
                user === r.operator
              "
              @click="choose('恢复', wave, [r.line])"
            >
              复核恢复
            </button>
            <button
              class="primary"
              v-if="r.status === '观察中'"
              :disabled="
                locked ||
                rollout.admission !== r.admission ||
                user === r.operator ||
                !proof(r)?.eligible
              "
              @click="choose('验收', wave, [r.line], proof(r).batch.code)"
            >
              逐线验收
            </button>
            <button
              class="btn danger"
              v-if="r.status !== '已回退'"
              :disabled="blocked"
              @click="choose('回退', wave, [r.line])"
            >
              回退此线
            </button>
          </div>
        </div>
      </article>
    </template>
  </section>
</template>
<style scoped>
.rollout {
  color: #173549;
  overflow-wrap: anywhere;
}
.rollout-heading,
.lane,
.actions {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  align-items: center;
  justify-content: space-between;
}
.actions {
  justify-content: flex-start;
}
h3,
p {
  margin: 0;
}
p,
small {
  font-size: 13px;
  color: #4b6576;
  line-height: 1.7;
}
.summary,
.options {
  display: grid;
  gap: 10px;
  grid-template-columns: repeat(auto-fit, minmax(min(160px, 100%), 1fr));
  margin: 14px 0;
}
.summary div,
.options label {
  padding: 12px;
  background: #f1f6fa;
  border-radius: 9px;
}
.summary b {
  display: block;
  font-size: 23px;
}
.options label {
  display: flex;
  gap: 8px;
  align-items: center;
}
.options input {
  min-width: 17px;
  width: 17px;
  height: 17px;
  margin: 0;
}
.notice,
.danger {
  color: #993b22;
  background: #fff4ed;
  padding: 9px;
  border-radius: 8px;
}
.card {
  padding: 16px;
  border-radius: 12px;
  border: 1px solid #c9dce6;
  margin: 14px 0;
}
form input {
  width: 100%;
  margin: 9px 0 14px;
  box-sizing: border-box;
}
.lane {
  padding: 13px 0 3px;
  border-top: 1px solid #dbe7ee;
  margin-top: 12px;
}
.lane span {
  font-size: 13px;
  background: #fff2dc;
  color: #89510e;
  border-radius: 6px;
  padding: 3px 7px;
}
.lane .enabled {
  background: #dff6ef;
  color: #086550;
}
</style>
