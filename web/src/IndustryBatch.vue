<script setup lang="ts">
import { computed, ref } from "vue";
import { date, jpeg, terminal, type Row } from "./api";
const props = defineProps<{
  current: Row;
  allowed: boolean;
  busy: boolean;
  device: string;
}>();
const emit = defineEmits<{ save: [Row] }>();
const b = computed(() => props.current.industry);
const action = computed(() =>
  !b.value.vessel
    ? "清场"
    : !b.value.first_ok &&
        props.current.stage.name === "灌装" &&
        ["合格", "已复核"].includes(props.current.state)
      ? "首件"
      : "",
);
const units = ref<number>(),
  vessel = ref(""),
  note = ref(""),
  photo = ref(""),
  error = ref(""),
  working = ref(false);
const total = computed(() =>
  b.value.plan.parts.reduce((n: number, x: Row) => n + x.rate * x.kg, 0),
);
const round = (n: number) => Number(n.toFixed(6));
const doses = computed(
  () =>
    b.value.targets?.doses ||
    b.value.plan.parts.map((x: Row) => ({
      ...x,
      quantity: round(x.rate * (units.value || 0)),
      percent: round((100 * x.rate * x.kg) / total.value),
      massKg: round(x.kg * x.rate * (units.value || 0)),
    })),
);
async function capture(e: Event) {
  const file = (e.target as HTMLInputElement).files?.[0];
  photo.value = error.value = "";
  if (!file) return;
  working.value = true;
  try {
    photo.value = await jpeg(file);
  } catch {
    error.value = "照片读取失败，请重新拍照";
  } finally {
    working.value = false;
  }
}
function submit() {
  emit("save", {
    action: action.value,
    batch: props.current.batch,
    revision: props.current.revision,
    device: props.device,
    terminal,
    note: note.value,
    photo: photo.value,
    ...(action.value === "清场"
      ? { vessel: vessel.value, units: units.value }
      : {}),
  });
}
</script>
<template>
  <section class="panel bulk">
    <div class="line">
      <h3>
        {{ b.industry === "cosmetics" ? "化妆品" : "日化" }} · R{{ b.revision }}
      </h3>
      <b>{{ b.bulk }} · {{ b.vessel || "待分配容器" }}</b>
    </div>
    <div class="phases">
      <div
        v-for="x in [
          { name: '清洁消毒', state: b.vessel ? '已清场' : '待确认' },
          { name: '料体', state: b.bulk_phase, code: b.bulk_code },
          { name: '首件', state: b.first_ok ? '已确认' : '待确认' },
          { name: '成品', state: b.final_phase, code: b.final_code },
        ]"
        :key="x.name"
        :class="{ bad: ['隔离', '已拒绝'].includes(x.state) }"
      >
        <small>{{ x.name }}</small
        ><strong>{{ x.state || "未送检" }}</strong
        >{{ "code" in x ? x.code : "" }}
      </div>
    </div>
    <p>
      化妆品可在「料体库存」转入暂存，或清场后领用同配方料体。料体终审通过后才能灌装。结批后送检成品。在「质量作业
      → 专项质检」登记生产样品。
    </p>
    <fieldset v-if="action && allowed" :disabled="busy || working">
      <div class="line" v-if="action === '清场'">
        <label
          >料体容器<input
            v-model.trim="vessel"
            maxlength="60"
            placeholder="容器唯一编号"
        /></label>
        <label
          >计划产量（箱）<input
            type="number"
            min="1"
            step="1"
            v-model.number="units"
        /></label>
      </div>
      <label
        >{{ action === "清场" ? "换产清场、清洁消毒记录" : "首件灌装核验记录"
        }}<input
          v-model.trim="note"
          placeholder="填写记录号与确认结果"
          maxlength="300"
      /></label>
      <label
        >现场照片<input
          type="file"
          accept="image/*"
          capture="environment"
          @change="capture"
      /></label>
      <p v-if="error" class="bad">{{ error }}</p>
      <button
        class="primary"
        :disabled="
          !photo ||
          note.length < 4 ||
          (action === '清场' && (!vessel || !units || units < 1))
        "
        @click="submit"
      >
        确认{{ action }}
      </button>
    </fieldset>
    <p v-if="b.managed" :class="{ bad: b.managed.expired }">
      来源 {{ b.managed.source }} · 净领 {{ b.managed.issued }} kg · 已灌装
      {{ b.managed.used }} kg · 线边余量 {{ b.managed.remaining }} kg<br />
      暂存截止 {{ date(b.managed.deadline) }}
      {{ b.managed.expired ? " · 到期停用" : "" }}
    </p>
    <details
      v-if="!b.managed || b.managed.source === current.batch"
      :open="!b.vessel || current.stage.mode === '投料'"
    >
      <summary>
        配料目标 · {{ b.targets?.units || units || 0 }} 箱 ·
        {{ b.targets?.kg ?? round((units || 0) * total) }} kg
      </summary>
      <div class="dose" v-for="x in doses" :key="x.material">
        <b>{{ x.material }} · {{ x.percent }}%</b><span>{{ x.massKg }} kg</span
        ><span
          >净投 {{ b.actual?.[x.material] || 0 }} / {{ x.quantity }}
          {{ x.unit }}</span
        >
      </div>
    </details>
    <details v-if="b.logs?.length">
      <summary>现场与送检履历</summary>
      <p v-for="l in b.logs" :key="l.action">
        {{ date(l.created) }} · {{ l.action }} · {{ l.actor }} · {{ l.note
        }}<small v-if="l.evidence">
          · 照片 {{ l.evidence.sha256.slice(0, 12) }}</small
        >
      </p>
    </details>
  </section>
</template>
<style scoped>
.bulk {
  overflow-wrap: anywhere;
  min-width: 0;
  border-top: 3px solid #08796c;
}
.line,
.phases,
.dose {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  align-items: center;
  justify-content: space-between;
}
.phases div {
  flex: 1 1 100px;
  border-radius: 8px;
  background: #edf6f4;
  color: #205f59;
  padding: 10px;
}
.phases strong,
input {
  display: block;
  margin: 5px 0;
}
.bulk .bad {
  color: #982f1d;
  background: #ffede7;
}
fieldset {
  min-width: 0;
  border: 0;
  padding: 0;
}
label,
input {
  min-width: 0;
  max-width: 100%;
  width: 100%;
}
.line label {
  flex: 1 1 135px;
}
input {
  min-height: 38px;
}
summary {
  cursor: pointer;
  padding: 10px 0;
  color: #175d59;
}
.dose {
  border-top: 1px solid #dde6e6;
  padding: 8px 0;
}
</style>
