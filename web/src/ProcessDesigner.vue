<script setup lang="ts">
import { computed, ref } from "vue";
import type { Row } from "./api";
const props = defineProps<{
  info: Row;
  rights: Row;
  busy: boolean;
  actor: string;
  stations: string;
}>();
const emit = defineEmits<{ save: [Row] }>();
const last = props.info.latest;
const pending = last?.action === "提交";
const live = props.info.live;
const devices = computed(() =>
  props.stations.split("|").flatMap(
    (s) =>
      s
        .split("=")[1]
        ?.split(",")
        .map((x) => x.trim()) || [],
  ),
);
const note = ref("");
const presets: Record<string, string> = {
  温度: "℃",
  转速: "rpm",
  压力: "kPa",
  时长: "min",
  酸碱度: "pH",
  自定义: "",
};
function parameter(name = "温度") {
  return {
    name: name === "自定义" ? "" : name,
    unit: presets[name],
    min: "",
    target: "",
    max: "",
  };
}
function step() {
  return {
    name: "",
    device: "",
    mode: "投料与报工",
    minimumSeconds: 0,
    limits: [parameter()],
  };
}
const draft = ref<Row>(
  JSON.parse(JSON.stringify(last?.route || { name: "", steps: [step()] })),
);
const locked = computed(() => pending || !props.rights.edit);
function move(index: number, delta: number) {
  const steps = draft.value.steps;
  steps.splice(index + delta, 0, ...steps.splice(index, 1));
}
function submit(action: string, retire = false) {
  const body: Row = {
    revision: last?.revision || 0,
    action,
    note: note.value.trim(),
    retire,
  };
  if (action === "提交" && !retire) {
    body.name = draft.value.name.trim();
    body.steps = draft.value.steps.map((s: Row) => ({
      name: s.name.trim(),
      device: s.device,
      mode: s.mode,
      minimumSeconds: s.minimumSeconds,
      limits: s.limits.map((l: Row) => ({
        name: l.name.trim(),
        unit: l.unit.trim(),
        min: String(l.min),
        target: String(l.target),
        max: String(l.max),
      })),
    }));
  }
  emit("save", body);
}
</script>
<template>
  <section class="panel">
    <h3>
      {{
        live && !live.retire
          ? "生效中 · " + live.route.name + " V" + live.version
          : "暂无生效路线"
      }}
    </h3>
    <p>
      按顺序执行，至少包含投料及同道或后续报工工序。离线授权仅可在参数已合格的「投料与报工」工序申请。
    </p>
    <p v-if="pending" class="notice">
      待审批 · V{{ last.version }} {{ last.retire ? "停用" : "发布" }} ·
      {{ last.actor }} · {{ last.note }}
    </p>
    <p v-else>编制新版本 · 提交后须另一人审批。发布和停用仅影响新批次。</p>
    <p v-if="last?.recipe">该版本配方物料 · {{ last.recipe.bom.join("、") }}</p>
    <fieldset :disabled="locked || busy">
      <label
        >路线名称<input
          v-model="draft.name"
          maxlength="64"
          placeholder="填写路线名称"
      /></label>
      <article v-for="(s, i) in draft.steps" :key="i">
        <div class="strip">
          <strong>工序 {{ Number(i) + 1 }}</strong>
          <label>工序名称<input v-model="s.name" maxlength="40" /></label>
          <label
            >类型<select v-model="s.mode">
              <option
                v-for="m in ['投料与报工', '投料', '加工', '报工']"
                :key="m"
              >
                {{ m }}
              </option>
            </select></label
          >
          <label
            >采集设备<select v-model="s.device">
              <option value="">本线任意设备</option>
              <option
                v-if="s.device && !devices.includes(s.device)"
                :value="s.device"
              >
                {{ s.device }}（已移除）
              </option>
              <option v-for="d in devices" :key="d">{{ d }}</option>
            </select></label
          >
          <label
            >最短秒数<input
              type="number"
              min="0"
              max="604800"
              v-model.number="s.minimumSeconds"
          /></label>
          <template v-if="!locked">
            <button class="btn" :disabled="!i" @click="move(Number(i), -1)">
              上移
            </button>
            <button
              class="btn"
              :disabled="Number(i) + 1 === draft.steps.length"
              @click="move(Number(i), 1)"
            >
              下移
            </button>
            <button
              class="btn"
              :disabled="draft.steps.length === 1"
              @click="draft.steps.splice(i, 1)"
            >
              移除工序
            </button>
          </template>
        </div>
        <div class="limits" v-for="(x, j) in s.limits" :key="j">
          <label>参数名称<input v-model="x.name" maxlength="40" /></label>
          <label>单位<input v-model="x.unit" maxlength="12" /></label>
          <label>下限<input v-model="x.min" inputmode="decimal" /></label>
          <label>目标<input v-model="x.target" inputmode="decimal" /></label>
          <label>上限<input v-model="x.max" inputmode="decimal" /></label>
          <button
            class="btn"
            v-if="!locked"
            :disabled="s.limits.length === 1"
            @click="s.limits.splice(j, 1)"
          >
            删除参数
          </button>
        </div>
        <div v-if="!locked" class="strip">
          添加参数
          <button
            v-for="(_, name) in presets"
            :key="name"
            class="btn"
            :disabled="s.limits.length >= 12"
            @click="s.limits.push(parameter(String(name)))"
          >
            + {{ name }}
          </button>
        </div>
      </article>
      <button
        v-if="!locked"
        class="btn"
        :disabled="draft.steps.length >= 32"
        @click="draft.steps.push(step())"
      >
        + 添加工序
      </button>
    </fieldset>
    <label
      >变更或审批说明<input
        v-model="note"
        :disabled="busy"
        maxlength="300"
        placeholder="至少 4 字"
    /></label>
    <fieldset class="strip" :disabled="busy || note.trim().length < 4">
      <template v-if="!pending && rights.edit">
        <button class="primary" @click="submit('提交')">提交新版本</button>
        <button
          class="btn"
          v-if="live && !live.retire"
          @click="submit('提交', true)"
        >
          申请停用生效版本
        </button>
      </template>
      <button
        v-else-if="pending && last.actor === actor && rights.edit"
        class="btn"
        @click="submit('撤销')"
      >
        撤销申请
      </button>
      <template v-else-if="pending && last.actor !== actor && rights.publish">
        <button class="primary" @click="submit('发布')">
          {{ last.retire ? "批准停用" : "批准发布" }}
        </button>
        <button class="btn" @click="submit('退回')">退回修改</button>
      </template>
    </fieldset>
    <h3 v-if="info.history.length">最近变更</h3>
    <p v-for="h in info.history" :key="h.revision">
      V{{ h.version }} · {{ h.name }} · {{ h.action
      }}{{ h.retire ? "（停用）" : "" }} · {{ h.actor }} ·
      {{ new Date(h.created).toLocaleString() }} · {{ h.note }}
    </p>
  </section>
</template>
<style scoped>
article,
.notice {
  margin: 12px 0;
  background: #f3f7fa;
  border-radius: 10px;
  padding: 14px;
}
.notice {
  color: #845100;
  background: #fff4dd;
}
.limits {
  display: grid;
  grid-template-columns: 1.5fr repeat(4, 1fr) auto;
  align-items: end;
  gap: 10px;
  margin: 12px 0;
}
.strip label {
  flex: 1 1 110px;
}
fieldset {
  padding: 12px 0;
}
@media (max-width: 900px) {
  .limits {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}
</style>
