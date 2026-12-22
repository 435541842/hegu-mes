<script setup lang="ts">
import TrialEvidence from './TrialEvidence.vue';
import { computed, ref } from 'vue';
import type { Row } from './api';
const props = defineProps<{
  board: Row;
  blocked: boolean;
  stale: boolean;
  open: number;
}>();
const emit = defineEmits<{
  choose: [item: string, action: string, line?: number];
}>();
const line = ref(props.board.line || 0);
const selection = computed(() =>
  props.board.facts.lines.find((x: Row) => x.id === line.value),
);
const security = computed(() => props.board.facts.security);
const recovery = computed(() => props.board.facts.recovery);
</script>

<template>
  <section class="gate">
    <div class="phase">
      <div>
        <small>01　试点范围</small
        ><b>{{ board.facts.scope?.name || '待选产线' }}</b>
      </div>
      <div>
        <small>02　单线试点</small
        ><b>{{
          board.pilotSigned
            ? board.demo
              ? '已演练'
              : board.pilotReady
                ? '签核有效'
                : '须重新核查'
            : board.missing.length
              ? board.missing.length + ' 项待核对'
              : '待签核'
        }}</b>
      </div>
      <div>
        <small>03　运行复盘</small
        ><b>{{
          board.reviewed ? '已登记' : board.pilotSigned ? '待登记' : '等待试点'
        }}</b>
      </div>
      <div>
        <small>04　全厂验收</small
        ><b>{{
          board.signed
            ? board.demo
              ? '已演练'
              : board.ready
                ? '签核有效'
                : '须重新核查'
            : open
              ? open + ' 项整改中'
              : '未签核'
        }}</b>
      </div>
    </div>
    <div class="tools" v-if="!board.pilotSigned">
      <select
        aria-label="选择试点产线"
        v-model="line"
        :disabled="blocked || !!open"
      >
        <option :value="0" disabled>选择一条试点产线</option>
        <option
          :disabled="!!board.facts.limit && board.facts.limit !== l.id"
          v-for="l in board.facts.lines"
          :key="l.id"
          :value="l.id"
        >
          {{ l.name }}
        </option>
      </select>
      <button
        class="btn"
        :disabled="blocked || !selection || line === board.line || !!open"
        @click="emit('choose', '试点产线', '通过', line)"
      >
        {{ board.line ? '变更试点产线' : '登记试点产线' }}
      </button>
      <span v-if="board.line && line !== board.line"
        >变更后须重新验收，原记录保留。</span
      >
    </div>
    <p v-if="board.facts.limit">
      服务器基线为 {{ board.facts.limit }} 号线。灰度授权产线
      {{
        board.rollout.allowed.join('、') || '暂无'
      }}，以实时停线与业务校验为准。
    </p>
    <p v-else>服务端未设置单线限制。登记试点范围不会自动限制其余产线。</p>
    <TrialEvidence
      v-if="board.facts.trial"
      :trial="board.facts.trial"
      :demo="board.demo"
    />
    <p v-if="board.pilotSigned && !board.signed">
      复盘核对签核后本线最新开工的成品批次。刷新可查看最新记录，复盘后保留已选批次。
    </p>
    <p v-if="selection">
      {{ selection.name }} · 已配对 {{ selection.paired }} 台 · 故障
      {{ selection.faults }} 台 · 已配置且可用的打印机
      {{ selection.printers }} 台。须现场验证扫码与打印。
    </p>
    <p>
      多因素认证 ·
      {{ security.admin_required ? '管理员强制' : '管理员自愿绑定' }} ·
      {{ security.remote_required ? '远程强制' : '远程自愿绑定' }} ·
      管理员已绑定 {{ security.enrolled }} / {{ security.admins }}
    </p>
    <p>
      容灾目标 · RPO {{ recovery.rpo }} 分钟 · RTO {{ recovery.rto }} 分钟 ·
      {{
        recovery.ok
          ? '监测达标'
          : recovery.enabled
            ? '监测异常'
            : '待提供现场恢复记录'
      }}　业务导入 {{ board.facts.imports }} 项 · 无授权预留
      {{ board.facts.orphaned }} 笔
    </p>
    <template v-if="board.line && !board.signed">
      <p v-if="board.missing.length">
        试点待核对 · {{ board.missing.join('、') }}
      </p>
      <p>
        可延期项目须登记整改责任人和期限。逾期、账号失效或现场阻断会使试点不再就绪。改派或新增整改前请先撤回试点签核。
      </p>
      <div class="tools">
        <button
          :class="board.pilotSigned ? 'btn' : 'primary'"
          :disabled="
            blocked ||
            (!board.pilotSigned &&
              (stale || !!board.missing.length || !!board.blockers.length))
          "
          @click="
            emit('choose', '单线试点', board.pilotSigned ? '撤回' : '签核')
          "
        >
          {{ board.pilotSigned ? '撤回试点签核' : '签核单线试点' }}
        </button>
        <button
          v-if="board.pilotSigned"
          class="btn"
          :disabled="
            blocked ||
            stale ||
            (!board.demo &&
              (!board.facts.trial?.eligible ||
                !!board.blockers.length ||
                !!board.missing.length))
          "
          @click="emit('choose', '试点运行复盘', '通过')"
        >
          登记试点复盘
        </button>
      </div>
    </template>
  </section>
</template>

<style scoped>
.gate {
  border: 1px solid #cbdde1;
  border-radius: 12px;
  padding: 16px;
  margin: 14px 0;
  overflow-wrap: anywhere;
}
.phase {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: 8px;
  margin-bottom: 14px;
}
.phase > div {
  padding: 12px;
  background: #edf6f5;
  color: #155952;
  border-radius: 8px;
}
.phase b {
  display: block;
  margin-top: 6px;
}
select {
  max-width: 100%;
}
@media (max-width: 780px) {
  .phase {
    grid-template-columns: repeat(2, 1fr);
  }
}
</style>
