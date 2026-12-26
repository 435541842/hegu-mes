<script setup lang="ts">
import { computed, ref } from 'vue';
import {
  Clock3,
  CircleCheck,
  AlertTriangle,
  ClipboardCheck,
} from 'lucide-vue-next';
import { date, type Row } from './api';
import InspectionHistory from './InspectionHistory.vue';
const props = defineProps<{
  batches: Row[];
  checks: Row[];
  user: string;
  clock: Date;
  offline: boolean;
}>();
const emit = defineEmits(['action', 'lookup']);
const filter = ref('当前批次');
const kinds = ['清场', '首袋喷码', '巡检', '终检'];
const canCheck = computed(() => ['admin', 'qc'].includes(props.user));
const cards = computed(() =>
  props.batches
    .map((b) => {
      const intermediate = !!b.rules?.wipMaterial;
      const stages = b.state==='料体完工' ? ['清场', '料体验收']
        : b.industry ? ['清场', '料体验收', '灌装首件', '成品终审'] : intermediate
        ? kinds.filter((k) => k !== '首袋喷码')
        : kinds;
      const checks = props.checks.filter((c) => c.batch === b.code);
      const issues = checks.filter((c) => !c.passed && !c.recheck);
      const passed = b.industry ? stages.filter((_,i)=>[b.industry.cleared,b.industry.bulkPhase==='终审通过',b.industry.first,b.industry.finalPhase==='终审通过'][i]) : stages.filter(
        (k) =>
          checks.some(
            (c) =>
              c.kind === k && c.passed && (k !== '巡检' || c.details.grams),
          ) && !issues.some((c) => c.kind === k),
      );
      const due =
        Date.parse(
          checks.find((c) => c.kind === '巡检' && c.passed && c.details.grams)
            ?.at || b.started,
        ) + 7200000;
      const late = !b.industry && b.state === '生产中' && props.clock.getTime() >= due;
      const next = stages.find((k) => !passed.includes(k)) || '巡检';
      const ready =
        b.state === '待放行' &&
        !b.recall &&
        !issues.length &&
        passed.length === stages.length &&
        (intermediate ? !!b.wip_lot : b.labeled === b.qty);
      return {
        b,
        checks,
        issues,
        passed,
        due,
        late,
        next,
        ready,
        stages,
        intermediate,
      };
    })
    .sort(
      (a, b) =>
        b.issues.length - a.issues.length ||
        Number(b.late) - Number(a.late) ||
        a.b.line - b.b.line,
    ),
);
const groups = computed(() => [
  { name: '当前批次', icon: ClipboardCheck, list: cards.value },
  {
    name: '待处理异常',
    icon: AlertTriangle,
    list: cards.value.filter((x) => x.issues.length),
  },
  { name: '巡检已到期', icon: Clock3, list: cards.value.filter((x) => x.late) },
  {
    name: '待放行',
    icon: CircleCheck,
    list: cards.value.filter((x) => x.b.state === '待放行'),
  },
]);
const shown = computed(
  () => groups.value.find((g) => g.name === filter.value)!.list,
);
</script>
<template>
  <div class="quality">
    <div class="q-tabs">
      <button
        v-for="g in groups"
        :key="g.name"
        class="card"
        :class="{ chosen: filter === g.name }"
        @click="filter = g.name"
      >
        <component :is="g.icon" :size="18" />{{ g.name
        }}<strong>{{ g.list.length }}</strong>
      </button>
    </div>
    <div class="q-grid">
      <article
        class="card q-batch"
        v-for="{
          b,
          checks,
          issues,
          passed,
          due,
          late,
          next,
          ready,
          stages,
          intermediate,
        } in shown"
        :key="b.code"
        :data-batch="b.code"
      >
        <div class="spread">
          <h2>{{ b.line }} 号线 · {{ b.name }}</h2>
          <span
            class="pill"
            :class="{
              danger: issues.length || b.recall,
              warn: !issues.length && b.state === '待放行',
            }"
            >{{ b.recall || (issues.length ? '质量暂停' : b.state) }}</span
          >
        </div>
        <div class="q-meta">
          <button class="link" @click="emit('lookup', b.code)">
            {{ b.code }}
          </button>
          · V{{ b.version }}
          <span v-if="intermediate">
            · 半成品 {{ b.wip_lot || '未入库' }} ·
            {{ b.qty * b.rules.unitsPerCase }} {{ b.rules.outputUnit }}</span
          >
          <span v-else> · 已贴标 {{ b.labeled }} / {{ b.qty }} 箱</span>
        </div>
        <p v-if="b.industry" :class="{ dangertext: [b.industry.bulkPhase,b.industry.finalPhase].some(s=>['隔离','已拒绝'].includes(s)) }">
          {{ b.industry.code==='cosmetics'?'化妆品':'日化' }} · {{ b.industry.bulk }}
          · 料体 {{ b.industry.bulkPhase || '未送检' }} <span v-if="b.state!=='料体完工'">· 成品 {{ b.industry.finalPhase || '未送检' }}</span>
        </p>
        <div class="q-stages">
          <span
            v-for="k in stages"
            :key="k"
            :class="
              passed.includes(k)
                ? 'ok'
                : issues.some((c) => c.kind === k)
                  ? 'bad'
                  : ''
            "
            >{{ passed.includes(k) ? '✓ ' : '' }}{{ k }}</span
          >
        </div>
        <div v-for="c in issues" :key="c.id" class="issue">
          <strong>{{ c.status }} · {{ c.note }}</strong>
          <p v-if="c.measure">{{ c.corrected_by }} 已整改 · {{ c.measure }}</p>
          <button
            v-if="!c.remedy && ['admin', 'leader'].includes(user)"
            class="btn"
            :disabled="offline"
            @click="
              emit('action', 'remedy', {
                batch: b.code,
                issue: c.id,
                context: c.note,
              })
            "
          >
            登记整改
          </button>
          <button
            v-if="c.remedy && canCheck"
            class="btn"
            :disabled="offline"
            @click="
              emit('action', 'recheck', {
                batch: b.code,
                issue: c.id,
                kind: c.kind,
                context: c.measure,
              })
            "
          >
            登记复验
          </button>
        </div>
        <div class="q-actions">
          <small v-if="b.industry">工艺路线清场与首件 · 质量作业专项质检</small>
          <small v-else-if="b.state === '生产中'" :class="{ dangertext: late }"
            ><Clock3 :size="14" />{{ late ? '巡检已到期' : '下次巡检' }} ·
            {{ date(new Date(due).toISOString()) }}</small
          >
          <small v-else-if="b.state === '已放行'"
            >留样 {{ b.sample }} {{ intermediate ? '份' : '袋' }} ·
            {{ date(b.released) }}</small
          >
          <small v-else>{{ passed.length }} / {{ stages.length }} 项合格</small>
          <div class="tools" v-if="b.state !== '已放行' && canCheck">
            <button v-if="!b.industry"
              class="btn"
              :disabled="offline"
              @click="
                emit('action', 'inspect', {
                  batch: b.code,
                  kind:
                    late &&
                    passed.includes('清场') &&
                    passed.includes('首袋喷码')
                      ? '巡检'
                      : next,
                })
              "
            >
              登记检查
            </button>
            <button
              class="primary"
              v-if="b.state === '待放行'"
              :disabled="offline || !ready"
              @click="
                emit('action', intermediate ? 'releaseWip' : 'release', {
                  batch: b.code,
                  qty: 2,
                })
              "
            >
              {{ intermediate ? '核码放行' : '放行' }}
            </button>
          </div>
        </div>
        <InspectionHistory :checks="checks" />
      </article>
    </div>
    <div v-if="!shown.length" class="empty card">暂无符合条件的批次</div>
  </div>
</template>
<style scoped>
.q-tabs,
.q-stages,
.q-grid {
  display: grid;
  gap: 12px;
  grid-template-columns: repeat(4, minmax(0, 1fr));
}
.q-tabs {
  margin-bottom: 16px;
}
.q-tabs button {
  padding: 14px 17px;
  gap: 8px;
  color: #536884;
}
.q-tabs strong {
  font-size: 21px;
  margin-left: auto;
}
.q-tabs .chosen {
  color: #007766;
  border-color: #42af9f;
  background: #ecfaf7;
}
.q-grid {
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 420px), 1fr));
  align-items: start;
  gap: 16px;
}
.q-batch {
  padding: 20px;
  overflow-wrap: anywhere;
}
.q-meta button {
  display: inline-flex;
}
.q-meta {
  color: #667b90;
  font-size: 13px;
  margin-top: 8px;
}
.q-stages {
  margin: 18px 0;
  gap: 5px;
}
.q-stages span {
  padding: 9px 0;
  font-size: 13px;
  text-align: center;
  background: #f1f5f9;
  color: #718397;
  border-radius: 6px;
}
.q-stages .ok {
  background: #e2f7ef;
  color: #04725d;
}
.q-stages .bad,
.issue {
  color: #a73733;
  background: #fff0ef;
}
.issue {
  padding: 13px;
  border-radius: 8px;
  margin-bottom: 10px;
}
.issue .btn {
  display: block;
  margin-top: 10px;
}
.q-actions {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  flex-wrap: wrap;
}
.q-actions small {
  display: flex;
  align-items: center;
  gap: 5px;
}
@media (max-width: 930px) {
  .q-tabs {
    grid-template-columns: 1fr 1fr;
    gap: 8px;
  }
  .q-tabs button {
    padding: 10px;
    font-size: 13px;
  }
  .q-batch {
    padding: 15px;
  }
  .q-stages span {
    font-size: 12px;
  }
}
</style>
