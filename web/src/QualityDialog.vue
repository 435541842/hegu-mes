<script setup lang="ts">
import { ref, onMounted, computed } from 'vue';
import { X, Plus } from 'lucide-vue-next';
import { terminal, actions, request, type Row } from './api';
const props = defineProps<{
  op: string;
  row: Row;
  device: string;
  disabled: boolean;
}>();
const emit = defineEmits(['close', 'saved']);
const r = props.row,
  op = props.op;
const empty = () => ({ name: '', unit: '', low: null, high: null });
const planChoices: Row = {
  IQC: ['退货'],
  IPQC: ['返工'],
  FQC: ['返工', '报废'],
};
const f = ref<Row>({
  stage: r.stage || 'IQC',
  item: r.item || '',
  version: r.version || 0,
  enabled: r.enabled ?? true,
  samples: r.samples || 1,
  accept: r.accept ?? 0,
  retention: r.retention || 1,
  tests: r.tests?.map((x: Row) => ({ ...x })) || [empty()],
  readings: Array.from({ length: r.samples || 0 }, () =>
    Array(r.tests.length).fill(null),
  ),
  note: '',
  plan: planChoices[r.stage]?.[0],
  decision: '',
  cause: '',
  prevention: '',
  owner: '',
  due: '',
  cost: null,
});
const defects = computed(
  () =>
    f.value.readings.filter((sample: number[]) =>
      sample.some(
        (v, i) =>
          v != null &&
          String(v) !== '' &&
          (v < r.tests[i].low || v > r.tests[i].high),
      ),
    ).length,
);
const dlg = ref<HTMLDialogElement>(),
  busy = ref(false),
  error = ref(''),
  retry = ref<Row>();
onMounted(() => dlg.value?.showModal());
function close() {
  if (!busy.value) {
    dlg.value?.close();
    emit('close');
  }
}
async function submit() {
  if (props.disabled || busy.value) return;
  const {
    stage,
    item,
    version,
    enabled,
    samples,
    accept,
    tests,
    retention,
    readings,
    note,
    plan,
    cause,
    prevention,
    owner,
    due,
    decision,
    cost,
  } = f.value;
  const details: Row = {
    qSpec: {
      item,
      version,
      enabled,
      samples,
      accept,
      tests,
      retention: stage === 'FQC' ? retention : 0,
    },
    qInspect: { readings },
    qPlan: { plan, cause, prevention, owner, due },
    qApprove: { decision },
    qExecute: { cost },
  };
  const payload = retry.value || {
    id: crypto.randomUUID(),
    device: props.device,
    terminal,
    stage: r.stage || stage,
    target: r.target,
    revision: r.revision,
    issue: r.issue,
    note,
    ...details[op],
  };
  busy.value = true;
  error.value = '';
  try {
    const res = await request('actions/' + op, payload);
    if (!res.ok || res.id !== payload.id) throw Error('未收到对应回执');
    dlg.value?.close();
    emit('saved', res, payload);
  } catch (e: any) {
    if (!e.status || e.status >= 500) {
      retry.value = payload;
      error.value = '回执未确认，请用原操作号重试。';
    } else {
      retry.value = undefined;
      error.value = e.message;
    }
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <dialog ref="dlg" class="fin" @cancel.prevent="close">
    <form @submit.prevent="submit">
      <div class="spreadline">
        <h2>{{ actions[op] }}</h2>
        <button class="link" type="button" aria-label="关闭" @click="close">
          <X :size="18" />
        </button>
      </div>
      <p v-if="op === 'qSpec'">
        发布后适用于新收货或新开工的批次，已生成的任务沿用原版本。
      </p>
      <p v-else>
        {{ r.stage || 'FQC' }} · {{ r.target }} · {{ r.item }} {{ r.issue }}
        {{ r.plan }}
      </p>
      <fieldset :disabled="busy || disabled || !!retry">
        <template v-if="op === 'qSpec'">
          <div class="pair">
            <label
              >检验阶段<select v-model="f.stage" :disabled="!!r.version">
                <option value="IQC">IQC 来料</option>
                <option value="IPQC">IPQC 制程</option>
                <option value="FQC">FQC 成品</option>
              </select></label
            >
            <label
              >{{ f.stage === 'IQC' ? '物料' : '产品' }}编码<input
                v-model.trim="f.item"
                required
                maxlength="100"
                :readonly="!!r.version"
            /></label>
          </div>
          <div class="pair">
            <label
              >抽样件数<input
                required
                type="number"
                min="1"
                max="50"
                v-model.number="f.samples" /></label
            ><label
              >允许不合格件数<input
                required
                type="number"
                min="0"
                :max="f.samples - 1"
                v-model.number="f.accept"
            /></label>
          </div>
          <label v-if="f.stage === 'FQC'"
            >放行后留样天数<input
              required
              type="number"
              min="1"
              max="3650"
              v-model.number="f.retention"
          /></label>
          <div class="block" v-for="(t, i) in f.tests" :key="i">
            <div class="spreadline">
              <b>检验项目 {{ Number(i) + 1 }}</b
              ><button
                v-if="f.tests.length > 1"
                type="button"
                class="link"
                @click="f.tests.splice(i, 1)"
              >
                移除
              </button>
            </div>
            <div class="pair">
              <label
                >项目名称<input
                  required
                  maxlength="40"
                  v-model.trim="t.name" /></label
              ><label
                >单位<input required maxlength="12" v-model.trim="t.unit"
              /></label>
              <label
                >下限<input
                  required
                  type="number"
                  step="0.0001"
                  v-model.number="t.low" /></label
              ><label
                >上限<input
                  required
                  type="number"
                  step="0.0001"
                  :min="t.low"
                  v-model.number="t.high"
              /></label>
            </div>
          </div>
          <button
            type="button"
            class="btn"
            v-if="f.tests.length < 12"
            @click="f.tests.push(empty())"
          >
            <Plus :size="14" />添加项目
          </button>
          <label v-if="r.version"
            >新版本状态<select v-model="f.enabled">
              <option :value="true">启用</option>
              <option :value="false">停用</option>
            </select></label
          >
        </template>
        <template v-else-if="op === 'qInspect'">
          <div class="block" v-for="(sample, i) in f.readings" :key="i">
            <b>第 {{ Number(i) + 1 }} 件</b>
            <div class="pair">
              <label v-for="(t, j) in r.tests" :key="j"
                >{{ t.name }} · {{ t.low }} ~ {{ t.high }} {{ t.unit }}
                <input
                  required
                  type="number"
                  step="0.0001"
                  v-model.number="sample[j]"
                  :class="{
                    outside:
                      sample[j] != null &&
                      (sample[j] < t.low || sample[j] > t.high),
                  }"
              /></label>
            </div>
          </div>
          <b :class="{ warn: defects > r.accept }"
            >当前超限 {{ defects }} 件 · 允许 {{ r.accept }} 件</b
          >
        </template>
        <template v-else-if="op === 'qPlan'">
          <label
            >处置方式<select v-model="f.plan">
              <option v-for="plan in planChoices[r.stage]" :key="plan">
                {{ plan }}
              </option>
            </select></label
          >
          <label
            >原因分析<input required maxlength="240" v-model.trim="f.cause"
          /></label>
          <label
            >纠正及预防措施<input
              required
              maxlength="240"
              v-model.trim="f.prevention"
          /></label>
          <div class="pair">
            <label
              >责任人<input
                required
                maxlength="60"
                v-model.trim="f.owner" /></label
            ><label
              >完成期限<input required type="date" v-model="f.due"
            /></label>
          </div>
        </template>
        <template v-else-if="op === 'qApprove'"
          ><p>
            {{ r.cause }} · {{ r.prevention }} · {{ r.owner_name }} ·
            {{ r.due }}
          </p>
          <label
            >审批结果<select required v-model="f.decision">
              <option disabled value="">请选择</option>
              <option>通过</option>
              <option>驳回</option>
            </select></label
          ></template
        >
        <template v-else-if="op === 'qExecute'"
          ><p>
            {{ r.prevention }}。{{
              r.plan === '退货'
                ? '确认隔离后请在来料检验判为不合格，再办理采购退货。'
                : r.plan === '报废'
                  ? '确认后永久禁止放行，须另行核销实物与账务。'
                  : '执行后须重新抽样并验证措施。'
            }}
          </p>
          <label
            >实际质量损失（元）<input
              type="number"
              step="0.01"
              min="0"
              required
              v-model.number="f.cost" /></label
        ></template>
        <p v-else-if="op === 'qVerify'">
          核实措施效果并登记验证依据。执行人不得自行验证。{{ r.execution_note }}
        </p>
        <p v-else>
          到期日 {{ r.due }}，请确认已按厂内规程处理 {{ r.sample }} 份留样。
        </p>
        <label
          >操作说明<input
            v-model.trim="f.note"
            required
            maxlength="240"
            placeholder="填写依据或记录编号"
        /></label>
      </fieldset>
      <p class="warn" role="alert" v-if="error">{{ error }}</p>
      <div class="spreadline use">
        <button class="btn" type="button" @click="close" :disabled="busy">
          取消</button
        ><button class="primary" :disabled="busy || disabled">
          {{ retry ? '重试原操作' : '确认提交' }}
        </button>
      </div>
    </form>
  </dialog>
</template>
<style scoped src="./desk.css"></style>
<style scoped>
dialog {
  width: min(540px, 94vw);
}
.pair {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 10px;
}
.block {
  background: #f2f6fa;
  padding: 12px;
  border-radius: 10px;
  display: grid;
  gap: 10px;
}
input,
select {
  width: 100%;
  min-width: 0;
}
.outside {
  border-color: #d37835;
  background: #fff4e8;
}
</style>
