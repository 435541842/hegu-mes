<script setup lang="ts">
import { defineAsyncComponent, computed, onUnmounted, ref, watch } from 'vue';
import { request, date, type Row } from './api';
import { download } from './excel';
import TrialEvidence from './TrialEvidence.vue';
import ShiftEvaluation from './ShiftEvaluation.vue';
import RolloutBoard from './RolloutBoard.vue';
import PilotGate from './PilotGate.vue';
import { signedWorkbook } from './launchWorkbook';
const RolloutReview = defineAsyncComponent(() => import('./RolloutReview.vue'));
const reviewAlert = ref(0);
function openAlert(id: number) {
  changeTab('灰度预警');
  reviewAlert.value = id;
}
const AlertCenter = defineAsyncComponent(() => import('./AlertCenter.vue'));
const props = defineProps<{ session: Row; offline: boolean }>();
const emit = defineEmits(['go', 'check']);
const board = ref<Row>(),
  order = ref<Row>(),
  po = ref(''),
  note = ref(''),
  message = ref(''),
  pending = ref(false);
const line = ref(0);
const owner = ref(''),
  hours = ref(24),
  report = ref<Row>(),
  filter = ref(false);
const tab = ref('风险总览'),
  item = ref(''),
  decision = ref(''),
  history = ref<Row[]>([]);
const blocked = computed(
  () => props.offline || !props.session.onsite || pending.value,
);
const counters = [
  ['grants', '离线授权未结清', 'reports'],
  ['recalls', '召回与隔离', 'recalls'],
  ['issues', '质检待复验', 'qc'],
  ['labels', '打印待核实或恢复', 'print'],
  ['mismatches', 'ERP 差异与待处理', 'erp'],
  ['frozen', '未解除紧急冻结', 'launch-freezes'],
  ['paused', '停线未复产', 'launch-pauses'],
  ['downtime', '设备停机', 'launch-stops'],
  ['urgent', '严重告警持续中', 'launch-alerts'],
  ['syncing', 'ERP 回传在途', 'erp'],
  ['overdue', '审批超时', 'workflow'],
  ['inspections', '来料待检', 'incoming'],
  ['late', '采购逾期未收齐', 'purchase'],
  ['calls', '安灯未结', 'andon'],
  ['repairs', '维修待完成', 'launch-repairs'],
  ['firsts', '首件待处理', 'launch-firsts'],
  ['archives', '批档待审或退回', 'ebr'],
];
const latest = (key: string) =>
  board.value?.entries.find((e: Row) => e.item === key);
const tasks = computed<Row[]>(
  () =>
    board.value?.entries.filter((e: Row) =>
      ['整改', '提交复验', '复验退回'].includes(e.decision),
    ) || [],
);
const shown = computed<Row | undefined>(
  () => report.value || board.value?.report,
);
const active = computed(() =>
  counters.filter(([k]) => board.value?.facts[k] > 0),
);
function actions(key: string) {
  if (key === '试运行异常') return decisions(key);
  const choices = decisions(key);
  return board.value?.pilotSigned
    ? choices.filter((d) => d !== '整改')
    : choices;
}
function decisions(key: string) {
  const e = latest(key);
  if (e?.decision === '提交复验')
    return e.actor === props.session.user ? [] : ['通过', '复验退回'];
  if (['整改', '复验退回'].includes(e?.decision))
    return e.owner === props.session.user ? ['提交复验', '整改'] : ['整改'];
  return ['通过', '整改'];
}
function changeTab(t: string) {
  reviewAlert.value = 0;
  item.value = note.value = '';
  report.value = undefined;
  tab.value = t;
}
function viewReport(h: Row) {
  changeTab('验收报告');
  report.value = h;
}
function trialRows(s: Row) {
  const t = s.trial;
  return [
    ...(s.assessment
      ? [
          [
            '整班核账',
            '试点线',
            s.assessment.line,
            '全厂签核流水',
            s.fullSeq || '',
          ],
          [
            '生产日',
            '班次',
            '投料 / 补传',
            '交班确认 / 当前确认',
            '待确认量',
            '成品批次',
            '交班 / 接班',
            '待处理',
          ],
          ...s.assessment.shifts.map((r: Row) => [
            r.day,
            r.shift,
            r.feeds + ' / ' + r.synced,
            (r.captured ?? '—') + ' / ' + r.confirmed,
            r.pending,
            r.batches,
            (r.submitted_by || '—') + ' / ' + (r.accepted_by || '—'),
            r.gaps.join('、') || '核账通过',
          ]),
          ['班次凭据', s.assessment.token],
        ]
      : []),
    ['节点试点限制', s.limit ? s.limit + ' 号线' : '未启用'],
    ...(t
      ? [
          [
            '试运行起点',
            t.since,
            '试运行核对',
            t.eligible ? '批次核对通过' : t.gaps.join('、'),
          ],
          [
            '工单',
            t.batch?.wo || '',
            '成品批次',
            t.batch?.code || '',
            '产品',
            t.batch?.product || '',
          ],
          [
            '投料笔数',
            t.feeds,
            '物料批号数',
            t.lots,
            '已确认产量',
            t.confirmed,
            '待确认笔数',
            t.pending,
          ],
          [
            '终检',
            t.inspected ? '通过' : '待核对',
            '放行时间',
            t.batch?.released || '',
            '已贴标',
            t.batch?.labeled || 0,
          ],
        ]
      : []),
  ];
}
function exportReport(h: Row) {
  const s = h.snapshot;
  signedWorkbook(
    '上线验收报告-' + s.factory + '-' + board.value!.release + '-' + h.seq,
    [
      [
        '禾谷 MES 联合验收报告',
        board.value!.demo ? '演练 · 不可用于正式切换' : '签核时点存档',
        '报告编号',
        h.seq,
      ],
      ...trialRows(s),
      ['工厂', s.factory, '版本', board.value!.release, '迁移', s.migration],
      [
        '阶段',
        s.stage,
        '试点产线',
        s.scope.name,
        '产线编号',
        s.pilotLine,
        '试点签核流水',
        s.pilotSeq || h.seq,
      ],
      [
        '已配对',
        s.scope.paired,
        '故障设备',
        s.scope.faults,
        '可用打印机',
        s.scope.printers,
      ],
      [
        '管理员绑定',
        s.security.enrolled + '/' + s.security.admins,
        '管理员强制',
        s.security.admin_required ? '是' : '否',
        '远程强制',
        s.security.remote_required ? '是' : '否',
      ],
      [
        'RPO 分钟',
        s.recovery.rpo,
        'RTO 分钟',
        s.recovery.rto,
        '容灾监测',
        s.recovery.ok ? '达标' : s.recovery.enabled ? '异常' : '待人工验证',
      ],
      ['签核人', h.actor, '签核时间', h.created, '签核结论', h.evidence],
      [
        '检查时间',
        s.checked,
        '主库可写',
        s.writable ? '是' : '否',
        'Worker',
        s.worker ? '在线' : '异常',
        '一主两备',
        s.replicas ? '已满足' : '待核对',
      ],
      [
        '项目',
        '结论',
        '登记人',
        '时间',
        '证据',
        '整改负责人',
        '整改期限',
        '流水号',
      ],
      ...s.proofs.map((e: Row) => [
        e.item,
        e.decision,
        e.actor,
        e.created,
        e.evidence,
        e.owner,
        e.due || '',
        e.seq,
      ]),
      [
        '末次整改与复验',
        '动作',
        '经办账号',
        '时间',
        '说明',
        '责任人',
        '原期限',
        '流水号',
      ],
      ...s.corrections.map((e: Row) => [
        e.item,
        e.decision,
        e.actor,
        e.created,
        e.evidence,
        e.owner,
        e.due,
        e.seq,
      ]),
      ['跨模块核查', '分类', '数量', '参考单据（每类最多 5 条）'],
      ...counters.map(([k, label], i) => [
        label,
        i < 9 ? '阻断' : '交接',
        s[k],
        s.refs[k].join(' / '),
      ]),
      ['本报告保留签核时的证据，请回系统确认最新撤回、有效期与实时阻断项。'],
    ],
  );
}
const stale = ref(false);
let submitted: { signature: string; id: string } | undefined;
let expiry: number | undefined;
onUnmounted(() => {
  ++token;
  window.clearTimeout(expiry);
});
const status = computed(() =>
  stale.value
    ? '快照已过期，请刷新'
    : board.value?.ready
      ? board.value.expansion.admitted
        ? '已批准扩线'
        : '全厂签核有效，尚未批准扩线'
      : board.value?.demo
        ? '仅供演练'
        : board.value?.blockers.length
          ? '存在阻断项'
          : board.value?.pilotReady
            ? '仅试点就绪'
            : board.value?.complete
              ? '等待独立签核'
              : '等待验收',
);
let token = 0;
async function run(mode = 'refresh', rollout?: Row) {
  const n = ++token;
  message.value = '';
  if (props.offline) {
    board.value = order.value = undefined;
    history.value = [];
    report.value = undefined;
    item.value = po.value = note.value = '';
    pending.value = false;
    return;
  }
  pending.value = true;
  try {
    if (mode === 'trace') {
      order.value = undefined;
      const r = await request(
        'launch/purchase?po=' + encodeURIComponent(po.value.trim()),
      );
      if (n === token) order.value = r;
      return;
    }
    if (mode === 'save') {
      if (!props.session.onsite || !board.value) return;
      if (decision.value === '签核' && stale.value)
        throw new Error('签核前请先刷新检查结果');
      const requestBody = rollout
        ? { ...rollout, revision: board.value.revision }
        : {
            revision: board.value.revision,
            item: item.value,
            ...(item.value === '试点运行复盘'
              ? { batch: board.value.facts.trial?.batch?.code || '' }
              : {}),
            ...(item.value === '扩线准入' && decision.value !== '撤回'
              ? { assessment: board.value.facts.assessment.token }
              : {}),
            ...(item.value === '试点产线' ? { line: line.value } : {}),
            decision: decision.value,
            evidence: note.value.trim(),
            ...(decision.value === '整改'
              ? { owner: owner.value, hours: hours.value }
              : {}),
          };
      const signature = JSON.stringify(requestBody);
      if (submitted?.signature !== signature)
        submitted = { signature, id: crypto.randomUUID() };
      await request('launch', { ...requestBody, id: submitted.id });
      if (n !== token) return;
      submitted = undefined;
      item.value = note.value = '';
      board.value = undefined;
      message.value = '已保存，验收记录已更新';
    }
    const more = mode === 'more';
    const data = await request(
      'launch' + (more ? '?before=' + history.value.at(-1)?.seq : ''),
    );
    if (n !== token) return;
    if (more && board.value?.revision !== data.revision)
      throw new Error('验收记录已变化，请刷新');
    if (board.value && board.value.revision !== data.revision) {
      item.value = note.value = '';
      report.value = undefined;
    }
    board.value = data;
    stale.value = false;
    window.clearTimeout(expiry);
    expiry = window.setTimeout(() => {
      stale.value = true;
      if (
        tab.value === '验收登记' &&
        !item.value &&
        board.value?.pilotSigned &&
        !pending.value &&
        !props.offline &&
        !document.hidden
      )
        void run();
    }, 60000);
    history.value = more ? [...history.value, ...data.history] : data.history;
    item.value = note.value = '';
    if (mode === 'refresh') order.value = undefined;
  } catch (e: any) {
    if (n === token) {
      message.value = (e.message || '请求失败') + '。请刷新核对后再操作';
      if (mode === 'refresh') board.value = undefined;
    }
  } finally {
    if (n === token) pending.value = false;
  }
}
watch(
  () => props.offline,
  () => run(),
  { immediate: true },
);
function choose(key: string, result: string, target = 0) {
  line.value = target;
  item.value = key;
  decision.value = result;
  owner.value = latest(key)?.owner || props.session.user;
  hours.value = 24;
  note.value = '';
}
function exportSheet() {
  const b = board.value!;
  download('上线验收-' + b.facts.factory, [
    [
      '工厂',
      b.facts.factory,
      '版本',
      b.release,
      b.demo ? '演练' : '正式',
      status.value,
    ],
    [
      '试点产线',
      b.facts.scope?.name || '未选',
      '试点签核',
      b.pilotSigned ? '已签核' : '未签核',
      '运行复盘',
      b.reviewed ? '已登记' : '待登记',
    ],
    ['检查时间', b.facts.checked],
    ...trialRows(b.facts),
    ['阻断项', b.blockers.join('、') || '无'],
    ['Worker 最近心跳', b.facts.pulse ? date(b.facts.pulse) : '未收到心跳'],
    ...counters.map(([k, label], i) => [
      label,
      b.facts[k],
      i < 9 ? '阻断' : '交接',
      b.facts.refs[k].join(' / '),
    ]),
    ['整改项目', '责任人', '期限', '状态', '时效', '最新说明'],
    ...tasks.value.map((e) => [
      e.item,
      e.owner,
      date(e.due),
      e.decision,
      e.late ? '逾期' : '期限内',
      e.evidence,
    ]),
    ['验收项', '结论', '经办账号', '时间', '证据或说明', '有效期'],
    ...b.items.map((k: string) => {
      const e = latest(k);
      return [
        k,
        e?.decision || '未登记',
        e?.actor || '',
        e ? date(e.created) : '',
        e?.evidence || '',
        e?.fresh ? '24 小时内' : '待核对',
      ];
    }),
    ['已加载历史', '动作', '经办账号', '时间', '证据或说明', '序号'],
    ...history.value.map((r) => [
      r.item,
      r.decision,
      r.actor,
      date(r.created),
      r.evidence,
      r.seq,
    ]),
  ]);
}
</script>
<template>
  <section class="launch card padded">
    <div class="spread">
      <h2>上线验收</h2>
      <div class="tools">
        <button class="btn" :disabled="offline || pending" @click="run()">
          刷新验收</button
        ><button
          v-if="board"
          class="btn"
          :disabled="pending"
          @click="exportSheet"
        >
          导出当前验收表
        </button>
      </div>
    </div>
    <p v-if="offline">断网期间暂停查看和办理验收</p>
    <p role="status" v-if="pending || message">
      {{ pending ? '正在核对…' : message }}
    </p>
    <template v-if="board">
      <div class="banner">
        <div>
          <small
            >{{ board.facts.factory }} · v{{ board.release }} · 迁移
            {{ board.facts.migration }} · 检查于
            {{ date(board.facts.checked) }}</small
          >
          <h2>{{ status }}</h2>
          <span
            >{{ board.blockers.length }} 项阻断 ·
            {{
              board.items.filter(
                (k: string) =>
                  latest(k)?.fresh && latest(k)?.decision === '通过',
              ).length
            }}
            / {{ board.items.length }} 项验收通过 ·
            {{
              board.signed
                ? '全厂已签核'
                : board.pilotSigned
                  ? '已签核试点 · ' + board.facts.scope?.name
                  : '未签核'
            }}</span
          >
        </div>
        <div>
          Worker {{ board.facts.worker ? '在线' : '心跳异常' }} ·
          {{ board.facts.pulse ? date(board.facts.pulse) : '未收到心跳'
          }}<br />一主两备 {{ board.facts.replicas ? '已满足' : '待核对' }} ·
          {{ session.onsite ? '厂内入口' : '远程只读' }}
        </div>
      </div>
      <p v-if="board.demo">
        演练数据独立保存，不作为正式上线依据。演练允许单机数据库。
      </p>
      <p v-if="board.blockers.length" class="dangertext">
        {{ board.blockers.join(' · ') }}
      </p>
      <div class="tools">
        <button
          v-for="t in [
            '风险总览',
            '采购联查',
            '验收登记',
            '灰度投产',
            '灰度预警',
            '灰度复盘',
            '整改跟踪',
            '签核历史',
            '验收报告',
          ]"
          :class="tab === t ? 'primary' : 'btn'"
          @click="changeTab(t)"
          :disabled="pending"
        >
          {{ t }}
        </button>
      </div>
      <RolloutReview v-if="tab === '灰度复盘'" :offline="offline" :factory="session.factoryCode || 'MAIN'" @open="openAlert" />
      <AlertCenter v-if="tab === '灰度预警'" :initial="reviewAlert" :offline="offline" :session="session" rollout />
      <RolloutBoard
        v-if="tab === '灰度投产'"
        :key="board.revision"
        :board="board"
        :blocked="blocked"
        :user="session.user"
        :stale="stale"
        @save="run('save', $event)"
      />
      <div v-if="tab === '风险总览'">
        <div class="spread">
          <h3>切换前必须清零</h3>
          <button class="link" @click="changeTab('整改跟踪')">
            整改中 {{ tasks.length }} · 逾期
            {{ tasks.filter((e) => e.late).length }} ↗
          </button>
        </div>
        <div class="metrics">
          <button
            v-for="[k, label, to] in counters.slice(0, 9)"
            :key="k"
            @click="emit('go', to)"
            :class="{ warn: board.facts[k] }"
          >
            {{ label }} ↗<b>{{ board.facts[k] }}</b>
          </button>
        </div>
        <h3>交接时核对</h3>
        <div class="metrics">
          <button
            v-for="[k, label, to] in counters.slice(9)"
            :key="k"
            @click="emit('go', to)"
          >
            {{ label }} ↗<b>{{ board.facts[k] }}</b>
          </button>
        </div>
        <div v-if="active.length" class="refs">
          <h3>待核对单据 · 每类最多列出 5 条</h3>
          <p v-for="[k, label] in active" :key="k">
            <b>{{ label }}</b
            >　{{ board.facts.refs[k].join(' ／ ') }}
          </p>
        </div>
        <p>点击数量进入对应业务模块。处理后返回刷新，复核当前全厂数据。</p>
        <button class="btn" @click="emit('check')">检查各线设备与账号</button>
      </div>
      <template v-if="tab === '采购联查'">
        <h3>从采购到付款</h3>
        <form class="tools" @submit.prevent="run('trace')">
          <input
            v-model="po"
            aria-label="采购单号"
            placeholder="输入完整采购单号"
            maxlength="80"
            @input="order = undefined"
            :disabled="pending"
          /><button class="primary" :disabled="!po.trim() || pending">
            联查单据
          </button>
        </form>
        <article v-if="order">
          <h3>{{ order.code }} · {{ order.status }}</h3>
          <p>
            {{ order.supplier }} · {{ order.material }} · 到货
            {{ order.received }} / {{ order.qty }} · 交期 {{ order.due }}
          </p>
          <p>
            已确认应付 {{ order.posted ?? '—' }} 元 · 净付款 {{ order.paid }} 元
            · 账面余额 {{ order.balance ?? '—' }} 元 ·
            {{ order.current_bill ? '账单有效' : '待核对账单版本' }}
          </p>
          <p>每组最多显示 20 条。ERP 仅列采购历史直接关联的消息。</p>
          <div class="links">
            <div
              v-for="[key, label, to] in [
                ['approvals', '审批流程', 'workflow'],
                ['receipts', '来料检验', 'incoming'],
                ['ledger', '应付台账', 'finance'],
                ['erp', 'ERP 回传', 'erp'],
              ]"
            >
              <button class="link" @click="emit('go', to)">
                {{ label }} ↗
              </button>
              <p v-if="!order[key].length">无关联记录</p>
              <p v-for="r in order[key]">
                {{
                  key === 'approvals'
                    ? r.kind + ' · ' + r.status + ' · ' + r.ticket
                    : key === 'ledger'
                      ? r.booked +
                        ' · ' +
                        r.kind +
                        ' ' +
                        r.amount +
                        ' 元 · ' +
                        r.reference
                      : key === 'receipts'
                        ? r.lot + ' · ' + r.verdict
                        : r.client + ' · ' + r.topic + ' · ' + r.status
                }}
              </p>
            </div>
          </div>
        </article>
      </template>
      <template v-if="tab === '验收登记' || tab === '整改跟踪'">
        <template v-if="tab === '整改跟踪'">
          <div class="spread">
            <h3>
              待整改
              {{ tasks.filter((e) => e.decision !== '提交复验').length }} ·
              待复验 {{ tasks.filter((e) => e.decision === '提交复验').length }}
            </h3>
            <label
              ><input type="checkbox" v-model="filter" />
              只看我负责的项目</label
            >
          </div>
          <p>
            责任人提交整改结果后，由另一位管理员复验。退回沿用原期限，重新指派会记录新责任人和新期限。
          </p>
          <p v-if="!tasks.some((e) => !filter || e.owner === session.user)">
            当前没有匹配的待办。
          </p>
        </template>
        <p>
          各项通过后 24
          小时内有效。由另一名未登记本轮项目的管理员签核。签核仅记录验收结论，实际切换仍需运维执行。
        </p>
        <PilotGate
          v-if="tab === '验收登记' && !item"
          :key="board.revision"
          :board="board"
          :blocked="blocked"
          :stale="stale"
          :open="tasks.length"
          @choose="choose"
        />
        <ShiftEvaluation
          v-if="tab === '验收登记' && !item && board.facts.assessment"
          :result="board.facts.assessment"
          :board="board"
          :user="session.user"
          :blocked="blocked || stale"
          @choose="choose"
        />
        <form v-if="item" class="entry" @submit.prevent="run('save')">
          <h3>
            {{ item }} · {{ decision }} ·
            {{
              item === '试点产线'
                ? board.facts.lines.find((l: Row) => l.id === line)?.name
                : board.facts.scope?.name
            }}
          </h3>
          <TrialEvidence
            v-if="item === '试点运行复盘' && board.facts.trial"
            :trial="board.facts.trial"
            :demo="board.demo"
          />
          <p v-if="item === '试点运行复盘'">
            登记试点班次、批次、产量与库存核对、异常处置和扩线建议的证据编号。
          </p>
          <ShiftEvaluation
            v-if="item === '扩线准入' && board.facts.assessment"
            :result="board.facts.assessment"
          />
          <p v-if="item === '扩线准入'">
            请登记现场核账依据和扩线变更单号。批准不会自动开放其他产线。
          </p>
          <div class="assign" v-if="decision === '整改'">
            <label
              >整改责任人<select
                aria-label="整改责任人"
                v-model="owner"
                required
                :disabled="blocked"
              >
                <option v-for="u in board.admins" :value="u" :key="u">
                  {{ u }}
                </option>
              </select></label
            >
            <label
              >整改期限（小时）<input
                aria-label="整改期限"
                v-model.number="hours"
                type="number"
                min="1"
                max="720"
                required
                :disabled="blocked"
            /></label>
          </div>
          <p v-if="latest(item)">
            {{ latest(item).decision }} · {{ latest(item).evidence }}
          </p>
          <p v-if="decision === '签核'">
            本次将固化验收证据、{{ tasks.length }}
            项未结整改和检查结果。交接清单仍有
            {{ counters.slice(9).filter(([k]) => board?.facts[k]).length }}
            类待核对，请在签核说明中注明交接情况。
          </p>
          <input
            v-model="note"
            aria-label="验收证据"
            maxlength="300"
            placeholder="填写验收证据编号或说明，请勿填写密钥"
            :disabled="blocked"
          />
          <div class="tools">
            <button
              class="primary"
              :disabled="
                blocked ||
                (stale && decision === '签核') ||
                note.trim().length < 4
              "
            >
              确认{{ decision }}</button
            ><button
              class="btn"
              type="button"
              @click="item = ''"
              :disabled="pending"
            >
              取消
            </button>
          </div>
        </form>
        <template v-else>
          <article
            v-for="k in tab === '整改跟踪'
              ? tasks
                  .filter((e) => !filter || e.owner === session.user)
                  .map((e) => e.item)
              : board.line
                ? board.items
                : []"
            :key="k"
            class="spread"
          >
            <div>
              <b>{{ k }}</b>
              <small>{{
                k === '试运行异常'
                  ? '须复验关闭'
                  : board.deferrable.includes(k)
                    ? '试点可登记延期'
                    : '试点前必过'
              }}</small>
              <p v-if="latest(k)">
                {{ latest(k).decision }} · {{ latest(k).actor }} ·
                {{ date(latest(k).created) }}
                {{
                  latest(k).decision === '通过' && !latest(k).fresh
                    ? '已过期'
                    : ''
                }}
                <span
                  v-if="latest(k).owner && latest(k).decision !== '通过'"
                  :class="{ dangertext: latest(k).late }"
                  ><br />责任人 {{ latest(k).owner }} ·
                  {{ date(latest(k).due) }} 截止
                  {{
                    latest(k).late
                      ? ' · 逾期'
                      : !latest(k).assigned
                        ? ' · 责任账号失效'
                        : ''
                  }}</span
                ><br />{{ latest(k).evidence }}
              </p>
              <p v-else>未登记</p>
            </div>
            <div v-if="!board.signed || k === '试运行异常'" class="tools">
              <button
                v-for="d in actions(k)"
                class="btn"
                :disabled="blocked"
                @click="choose(k, d)"
              >
                {{
                  d === '整改' &&
                  latest(k)?.owner &&
                  latest(k)?.decision !== '通过'
                    ? '重新指派'
                    : d
                }}
              </button>
            </div>
          </article>
          <button
            v-if="tab === '验收登记' && board.pilotSigned"
            class="primary"
            :disabled="
              blocked ||
              stale ||
              (!board.signed &&
                (!board.complete ||
                  !board.reviewed ||
                  !!board.blockers.length ||
                  board.expansion.unresolved))
            "
            @click="choose('整体验收', board.signed ? '撤回' : '签核')"
          >
            {{ board.signed ? '撤回全厂签核' : '签核全厂验收' }}
          </button>
        </template></template
      >
      <template v-if="tab === '验收报告'">
        <div class="spread">
          <h3>联合验收报告 {{ shown ? ' · #' + shown.seq : '' }}</h3>
          <div class="tools">
            <button class="btn" @click="changeTab('签核历史')">历史签核</button>
            <button class="primary" v-if="shown" @click="exportReport(shown)">
              导出签核报告
            </button>
          </div>
        </div>
        <p v-if="!shown">
          尚未签核。请先在验收登记中选择试点产线并完成独立签核，系统将保存当时的核查结果。
        </p>
        <div v-else class="paper">
          <small
            >{{ shown.snapshot.factory }}　/　v{{ board.release }}　/　{{
              board.demo ? '演练存档' : '正式存档'
            }}</small
          >
          <h2>
            {{ shown.snapshot.stage }} · {{ shown.snapshot.scope.name }} ·
            {{ latest(shown.item)?.seq === shown.seq ? '已签核' : '历史记录' }}
          </h2>
          <p>
            签核人 {{ shown.actor }} · {{ date(shown.created) }}<br />{{
              shown.evidence
            }}
          </p>
          <p class="callout">
            此页仅反映签核时点。当前结论请查看风险总览，演练、已撤回或已过期记录不能作为切换依据。
          </p>
          <TrialEvidence
            v-if="shown.snapshot.trial"
            :trial="shown.snapshot.trial"
            :demo="board.demo"
          />
          <ShiftEvaluation
            v-if="shown.snapshot.assessment"
            :result="shown.snapshot.assessment"
          />
          <h3>验收证据 · {{ shown.snapshot.proofs.length }} 项</h3>
          <div class="proof" v-for="e in shown.snapshot.proofs" :key="e.seq">
            <div>
              <b>{{ e.item }} · {{ e.decision }}</b
              ><br /><small
                >#{{ e.seq }} · {{ e.actor }} · {{ date(e.created) }}</small
              >
            </div>
            <div>
              {{ e.evidence
              }}<small v-if="e.owner"
                ><br />整改责任人 {{ e.owner }} · 截止 {{ date(e.due) }}</small
              >
            </div>
          </div>
          <template v-if="shown.snapshot.corrections.length">
            <h3>末次整改与复验</h3>
            <div
              class="proof"
              v-for="e in shown.snapshot.corrections"
              :key="e.seq"
            >
              <div>
                <b>{{ e.item }} · {{ e.decision }}</b
                ><br /><small
                  >#{{ e.seq }} · {{ e.actor }} · {{ date(e.created) }}</small
                >
              </div>
              <div>{{ e.evidence }}</div>
            </div>
          </template>
          <h3>签核时的系统与业务状态</h3>
          <p>
            迁移 {{ shown.snapshot.migration }} · Worker
            {{ shown.snapshot.worker ? '在线' : '异常' }} · 一主两备
            {{ shown.snapshot.replicas ? '已满足' : '待核对' }}
          </p>
          <div class="proof" v-for="([k, label], i) in counters" :key="k">
            <span>{{ i < 9 ? '阻断' : '交接' }} · {{ label }}</span
            ><b
              >{{ shown.snapshot[k] }}　{{
                shown.snapshot.refs[k].join(' ／ ')
              }}</b
            >
          </div>
        </div>
      </template>
      <template v-if="tab === '签核历史'">
        <p v-if="!history.length">尚无验收记录</p>
        <article v-for="h in history" :key="h.seq">
          <b
            >#{{ h.seq }} {{ h.item }} ·
            {{ h.snapshot.command?.action || h.decision }} ·
            {{ h.snapshot.scope?.name }}</b
          >
          <p>{{ h.actor }} · {{ date(h.created) }} · {{ h.evidence }}</p>
          <p v-if="h.snapshot.command">
            第 {{ h.snapshot.command.wave || h.snapshot.rollout.number }} 批 ·
            涉及 {{ h.snapshot.command.lines.join('、') }} 号线 · 操作后新增授权
            {{ h.snapshot.allowed.join('、') || '无' }}
            {{ h.snapshot.command.batch || '' }}
          </p>
          <p v-if="h.owner">责任人 {{ h.owner }} · 截止 {{ date(h.due) }}</p>
          <button v-if="h.snapshot.proofs" class="link" @click="viewReport(h)">
            查看签核报告 ↗
          </button>
          <details>
            <summary>查看当时的业务状态</summary>
            <p>
              迁移 {{ h.snapshot.migration }} · Worker
              {{ h.snapshot.worker ? '在线' : '心跳异常' }} · 主备
              {{ h.snapshot.replicas ? '正常' : '待核对' }}
            </p>
            <span v-for="[k, label] in counters"
              >{{ label }} {{ h.snapshot[k] }}　</span
            >
          </details>
        </article>
        <button
          v-if="board.more"
          class="btn"
          :disabled="pending"
          @click="run('more')"
        >
          加载更早记录
        </button>
      </template>
    </template>
  </section>
</template>
<style scoped>
.launch {
  margin-top: 16px;
  overflow-wrap: anywhere;
}
.assign,
.proof {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(238px, 100%), 1fr));
  gap: 12px;
}
.proof {
  border-top: 1px solid #dfebee;
  padding: 12px 0;
  font-size: 14px;
  line-height: 1.55;
}
.assign select {
  display: block;
  width: 100%;
  margin-bottom: 12px;
}
.paper,
.refs {
  margin-top: 14px;
  border: 1px solid #dce5ed;
  border-top: 4px solid #12857b;
  padding: clamp(14px, 3vw, 34px);
  border-radius: 10px;
  background: white;
}
.paper small,
.proof small {
  color: #4c6678;
}
.paper h2 {
  margin: 8px 0;
}
.callout {
  padding: 12px;
  background: #edf7f7;
  color: #185760;
  border-radius: 7px;
}
.launch .tools,
.launch .spread,
.banner {
  flex-wrap: wrap;
}
.launch .tools {
  gap: 6px;
}
.launch .spread > div {
  min-width: 0;
}
.metrics button {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 6px;
}
.metrics button b {
  margin: 0;
}
.launch .tools button {
  white-space: normal;
  height: auto;
  min-height: 36px;
}
.launch h3 {
  font-size: 15px;
  margin: 22px 0 12px;
}
.launch p {
  line-height: 1.65;
  margin: 9px 0 15px;
}
.banner {
  background: #10394a;
  color: #fff;
  border-radius: 12px;
  padding: 21px;
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
  line-height: 1.75;
  font-size: 14px;
  margin: 16px 0;
}
.banner small {
  color: #c2e4ec;
}
.banner h2 {
  font-size: 24px;
  color: #8ef1db;
  margin: 3px 0;
}
.metrics,
.links {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(165px, 100%), 1fr));
  gap: 12px;
}
.metrics button,
.links div,
.entry {
  background: #f5fafb;
  border: 1px solid #d8e6ee;
  color: #28536b;
  padding: 16px;
  text-align: left;
  border-radius: 10px;
  height: auto;
  white-space: normal;
}
.metrics button:hover {
  border-color: teal;
}
.metrics b {
  display: block;
  font-size: 25px;
  margin-top: 12px;
  color: #087667;
}
.metrics .warn b {
  color: #bd4205;
}
article {
  margin: 16px 0;
  border-bottom: 1px solid #dce5ed;
  padding-bottom: 8px;
}
.entry {
  margin: 14px 0;
}
.entry input {
  width: 100%;
  margin-bottom: 12px;
}
.launch input {
  min-width: 0;
  max-width: 100%;
}
@media (max-width: 600px) {
  .metrics {
    grid-template-columns: 1fr 1fr;
  }
  .metrics button {
    padding: 12px 7px;
    font-size: 13px;
  }
  .links {
    display: block;
  }
  .links div {
    margin: 10px 0;
  }
}
</style>
