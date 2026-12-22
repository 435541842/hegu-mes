<script setup lang="ts">
import { computed } from 'vue';
import { date, type Row } from './api';
const props = defineProps<{
  result: Row;
  board?: Row;
  user?: string;
  blocked?: boolean;
}>();
const emit = defineEmits<{ choose: [item: string, action: string] }>();
const gate = computed(() => props.board?.expansion);
const latest = (key: string) =>
  props.board?.entries.find((e: Row) => e.item === key);
const issue = computed(() => latest('试运行异常'));
const request = computed(() => latest('扩线准入'));
const stage = computed(() => {
  const g = gate.value;
  if (!g) return '签核快照';
  if (g.unresolved) return '整改中';
  if (g.admitted) return '已批准扩线';
  if (g.status === '签核')
    return props.board?.demo ? '演练已签核' : '批准已失效';
  if (g.status === '通过')
    return g.unchanged && g.fresh ? '待独立审批' : '需重新核账';
  return g.qualified ? '待提交核账' : '暂不具备扩线条件';
});
</script>

<template>
  <section class="assessment" aria-label="整班核账与扩线准入">
    <header>
      <h3>整班核账与扩线准入</h3>
      <strong :class="{ pass: gate?.admitted }">{{ stage }}</strong>
    </header>
    <p>
      {{ result.line }} 号线 · 试点签核 #{{ result.pilot }} · 最多展示最近 6
      个完整班次
    </p>
    <p v-if="!result.shifts.length" class="empty">
      尚无签核后完整结束的班次。跨日夜班按开班生产日归属。
    </p>
    <article v-for="(s, i) in result.shifts" :key="s.starts">
      <header>
        <b>{{ s.day }}　{{ s.shift }} {{ i === 0 ? '· 最近完班' : '' }}</b>
        <span :class="{ pass: !s.gaps.length }">{{
          s.gaps.length ? s.gaps.length + ' 项待核对' : '核账通过'
        }}</span>
      </header>
      <small>{{ date(s.starts) }} 至 {{ date(s.ends) }}</small>
      <dl>
        <div>
          <dt>投料 / 补传笔数</dt>
          <dd>{{ s.feeds }} / {{ s.synced }}</dd>
        </div>
        <div>
          <dt>成品批次 / 未放行或召回</dt>
          <dd>{{ s.batches }} / {{ s.unreleased }}</dd>
        </div>
        <div>
          <dt>交班确认量 / 当前确认量</dt>
          <dd>{{ s.captured ?? '—' }} / {{ s.confirmed }}</dd>
        </div>
        <div>
          <dt>成品确认量 / 全部待确认量</dt>
          <dd>{{ s.finished }} / {{ s.pending }}</dd>
        </div>
      </dl>
      <small
        >交班 {{ s.submitted_by || '待提交' }} → 接班
        {{ s.accepted_by || '待接班' }}　交班时离线授权
        {{ s.grants ?? '—' }} 笔</small
      >
      <p v-if="s.gaps.length" class="problem">{{ s.gaps.join(' · ') }}</p>
    </article>
    <template v-if="board">
      <p>
        正式扩线须完成全厂签核，核对最近班次，办结试运行异常并由另一人审批。批准后请到灰度投产逐线办理。
      </p>
      <p v-if="board.demo" class="problem">
        演练允许模拟核账，不产生正式扩线资格。
      </p>
      <p v-else-if="board.facts.limit !== result.line" class="problem">
        节点未限制为当前试点线。
      </p>
      <p v-if="issue">
        试运行异常 · {{ issue.decision }} · {{ issue.evidence }} ·
        {{ issue.owner }}
        <span
          v-if="gate.unresolved"
          :class="{ problem: issue.late || !issue.assigned }"
          >{{ date(issue.due) }} 截止
          {{
            issue.late ? '已逾期' : !issue.assigned ? '责任人失效' : ''
          }}</span
        >
      </p>
      <p v-if="gate.status">
        扩线记录 #{{ request.seq }} · {{ request.actor }} ·
        {{ request.evidence }}
      </p>
      <div class="actions">
        <button
          v-if="issue?.decision !== '提交复验'"
          class="btn"
          :disabled="blocked"
          @click="emit('choose', '试运行异常', '整改')"
        >
          {{ gate.unresolved ? '改派异常' : '登记试运行异常' }}
        </button>
        <button
          v-if="
            ['整改', '复验退回'].includes(issue?.decision) &&
            user === issue.owner
          "
          class="btn"
          :disabled="blocked"
          @click="emit('choose', '试运行异常', '提交复验')"
        >
          提交异常复验
        </button>
        <template v-if="issue?.decision === '提交复验' && user !== issue.actor">
          <button
            class="btn"
            :disabled="blocked"
            @click="emit('choose', '试运行异常', '通过')"
          >
            复验通过
          </button>
          <button
            class="btn"
            :disabled="blocked"
            @click="emit('choose', '试运行异常', '复验退回')"
          >
            退回整改
          </button>
        </template>
        <button
          v-if="gate.status !== '签核'"
          class="btn"
          :disabled="blocked || !gate.qualified"
          @click="emit('choose', '扩线准入', '通过')"
        >
          提交整班核账
        </button>
        <button
          v-if="gate.status === '通过'"
          class="primary"
          :disabled="
            blocked ||
            !gate.qualified ||
            !gate.fresh ||
            !gate.unchanged ||
            request.actor === user ||
            issue?.owner === user
          "
          @click="emit('choose', '扩线准入', '签核')"
        >
          批准扩线
        </button>
        <button
          v-if="['通过', '签核'].includes(gate.status)"
          class="btn"
          :disabled="blocked"
          @click="emit('choose', '扩线准入', '撤回')"
        >
          撤回扩线{{ gate.status === '通过' ? '核账' : '批准' }}
        </button>
      </div>
    </template>
  </section>
</template>

<style scoped>
.assessment {
  margin: 14px 0;
  padding: 16px;
  color: #193749;
  background: #f3f7fa;
  border-radius: 12px;
  border: 1px solid #cbdce5;
  overflow-wrap: anywhere;
}
header,
.actions {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  align-items: center;
  justify-content: space-between;
}
.actions {
  justify-content: flex-start;
  margin-top: 12px;
}
h3,
p,
dl,
dd {
  margin: 0;
}
p,
small,
dt {
  font-size: 13px;
  color: #456278;
  line-height: 1.6;
}
p {
  margin-top: 8px;
}
strong,
span,
.problem {
  color: #984910;
}
.pass {
  color: #076847;
}
article {
  margin-top: 10px;
  padding: 14px;
  background: white;
  border-radius: 9px;
  border: 1px solid #dde6ec;
}
dl {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(150px, 100%), 1fr));
  gap: 12px;
  margin: 12px 0;
}
dd {
  font-size: 18px;
  font-weight: 650;
  font-variant-numeric: tabular-nums;
}
.empty {
  padding: 12px;
  background: white;
  border-radius: 8px;
}
</style>
