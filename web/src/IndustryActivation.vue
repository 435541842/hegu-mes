<script setup lang="ts">
import { computed, ref } from "vue";
import { date, type Row } from "./api";
const props = defineProps<{
  info: Row;
  rights: Row;
  busy: boolean;
  actor: string;
}>();
const emit = defineEmits<{ save: [Row] }>();
const names: Row = { food: "食品", cosmetics: "化妆品", household: "日化" };
const last = computed(() => props.info.latest);
const pending = computed(() => last.value?.action === "提交");
const shown = computed(() => (pending.value ? last.value : props.info.live));
const choice = ref(last.value?.industry || "cosmetics");
const note = ref("");
function send(action: string) {
  emit("save", {
    action,
    note: note.value.trim(),
    industry: action === "提交" ? choice.value : undefined,
    revision: last.value?.revision || 0,
  });
}
</script>
<template>
  <section class="activation panel">
    <div class="strip">
      <h3>行业生产</h3>
      <b
        >生效中 · {{ names[info.live?.industry || "food"] }}
        {{ info.live ? "R" + info.live.revision : "（默认）" }}</b
      >
    </div>
    <p>
      只影响本线、本产品下次开批。需另一人审批。切回食品时请单独核对生效中的工艺路线。
    </p>
    <div v-if="pending" class="review">
      待审批 · {{ names[last.industry] }} · {{ last.actor }} · {{ last.note }}
    </div>
    <template v-if="shown && shown.industry !== 'food'">
      <p>
        {{ pending ? "待审" : "当前" }}方案 · 路线 V{{
          shown.plan.route_version
        }}　半成品标准 V{{ shown.plan.bulk_version }}　成品标准 V{{
          shown.plan.final_version
        }}
      </p>
      <span v-for="x in shown.plan.parts" :key="x.material" class="part"
        >{{ x.material }} · 每箱 {{ x.rate }} {{ x.unit }} × {{ x.kg }} kg</span
      >
    </template>
    <fieldset :disabled="busy">
      <template v-if="!pending && rights.edit">
        <label
          >目标行业<select v-model="choice">
            <option v-for="(v, k) in names" :key="k" :value="k">{{ v }}</option>
          </select></label
        >
        <p v-if="choice !== 'food'">
          先发布同产品编码的半成品和成品标准。工序依次包含
          {{ choice === "cosmetics" ? "配制 → 乳化 → 均质 → 静置" : "调配" }} →
          灌装。灌装前投料，从灌装起报工。
        </p>
      </template>
      <div
        class="strip"
        v-if="pending ? last.actor === actor || rights.publish : rights.edit"
      >
        <label
          >行业审批说明<input
            v-model.trim="note"
            maxlength="300"
            placeholder="至少 4 字"
        /></label>
        <button
          class="primary"
          :disabled="note.length < 4"
          v-if="!pending"
          @click="send('提交')"
        >
          提交行业方案
        </button>
        <button
          class="btn"
          :disabled="note.length < 4"
          v-else-if="actor === last.actor"
          @click="send('撤销')"
        >
          撤销行业方案
        </button>
        <template v-else>
          <button
            class="primary"
            :disabled="note.length < 4"
            @click="send('发布')"
          >
            批准启用{{ names[last.industry] }}
          </button>
          <button class="btn" :disabled="note.length < 4" @click="send('退回')">
            退回行业方案
          </button>
        </template>
      </div>
    </fieldset>
    <details v-if="info.history.length">
      <summary>行业审批履历</summary>
      <p v-for="r in info.history" :key="r.revision">
        {{ date(r.created) }} · R{{ r.revision }} · {{ names[r.industry] }} ·
        {{ r.action }} · {{ r.actor }} · {{ r.note }}
      </p>
    </details>
  </section>
</template>
<style scoped>
.activation {
  overflow-wrap: anywhere;
  border-left: 4px solid #08796c;
  margin-bottom: 14px;
}
.strip,
.part {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 12px;
}
.part {
  display: inline-flex;
  background: #eef5f4;
  padding: 6px;
  margin: 3px;
}
.review {
  color: #914a09;
  background: #fff4df;
  padding: 10px;
}
fieldset {
  min-width: 0;
  padding: 10px 0;
  border: none;
}
input,
select {
  margin: 4px 0;
  display: block;
  max-width: 100%;
  min-height: 38px;
}
summary {
  cursor: pointer;
}
</style>
