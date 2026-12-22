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
const op = props.op,
  r = props.row;
const nutrients: Row = {
  energy: '能量 kJ',
  protein: '蛋白质 g',
  fat: '脂肪 g',
  carbs: '碳水化合物 g',
  sodium: '钠 mg',
};
const base = r.bom || r.previous?.bom || [];
const part = () => ({ material: '', rate: null, replaces: '' });
const f = ref<Row>({
  product: r.product || '',
  name: r.product ? r.name : '',
  life: r.life,
  process: r.process,
  packaging: r.packaging,
  packs: r.packs,
  grams: r.grams,
  processing: r.estimate?.processing,
  parts: r.components?.map((l: Row) => ({
    material: l.material.code,
    rate: l.rate,
    replaces: '',
  })) ||
    r.bom?.map((code: string) => ({
      material: code,
      rate: r.rules.rates?.[code],
      replaces: '',
    })) || [part()],
  ...r.nutrients,
  evidence: r.evidence,
  allergens: r.allergens?.join('、') || '',
  none: r.allergens?.length === 0,
  decision: '',
  trial: '',
  inputKg: null,
  outputKg: null,
  note: '',
});
const dlg = ref<HTMLDialogElement>(),
  error = ref(''),
  busy = ref(false),
  retry = ref<Row>(),
  impact = ref<Row>();
const reviewing = ['impact', 'plmRelease', 'plmRetire', 'plmReview'].includes(
  op,
);
const target = { product: r.product, version: r.version, revision: r.revision };
const locked = computed(() => props.disabled || busy.value || !!retry.value);
onMounted(async () => {
  dlg.value?.showModal();
  if (reviewing)
    try {
      const data = await request(
        'plm?' +
          new URLSearchParams({
            section: 'impact',
            product: r.product,
            version: String(r.version),
          }),
      );
      if (data.revision !== r.revision) throw Error('版本状态已变化，请刷新');
      impact.value = data;
    } catch (e: any) {
      error.value = e.message;
    }
});
function close() {
  if (!busy.value) {
    dlg.value?.close();
    emit('close');
  }
}
function payload() {
  const {
    product,
    name,
    packs,
    grams,
    packaging,
    life,
    process,
    processing,
    parts,
    decision,
    trial,
    inputKg,
    outputKg,
    energy,
    protein,
    fat,
    carbs,
    sodium,
    evidence,
    allergens,
    none,
    note,
  } = f.value;
  const extra: Row = {
    plmCreate: {
      product,
      name,
      packs,
      grams,
      packaging,
      life,
      process,
      processing,
      parts,
    },
    plmFacts: {
      material: r.code,
      version: r.version || 0,
      energy,
      protein,
      fat,
      carbs,
      sodium,
      evidence,
      confirmedNone: none,
      allergens: none
        ? []
        : allergens
            .split(/[,，、]/)
            .map((v: string) => v.trim())
            .filter(Boolean),
    },
    plmTrial: { ...target, trial, decision, inputKg, outputKg },
    plmReview: { ...target, decision },
    plmRelease: { ...target, token: impact.value?.token },
    plmRetire: { ...target, token: impact.value?.token },
  };
  return {
    id: crypto.randomUUID(),
    device: props.device,
    terminal,
    note,
    ...(extra[op] || target),
  };
}
async function submit() {
  if (
    op === 'impact' ||
    busy.value ||
    props.disabled ||
    (reviewing && !impact.value)
  )
    return;
  const body = retry.value || payload();
  busy.value = true;
  error.value = '';
  try {
    const x = await request('actions/' + op, body);
    if (!x.ok || x.id !== body.id) throw Error('回执不匹配');
    dlg.value?.close();
    emit('saved', x, body);
  } catch (e: any) {
    if (!e.status || e.status >= 500) {
      retry.value = body;
      error.value = '回执未确认，原操作号已保留，请重试。';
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
        <h2>{{ actions[op] || '变更影响分析' }}</h2>
        <button class="link" type="button" aria-label="关闭" @click="close">
          <X :size="19" />
        </button>
      </div>
      <p v-if="r.product">
        {{ r.name }} · {{ r.product }} {{ r.version ? '· V' + r.version : '' }}
        {{ r.packaging ? '· 包装 ' + r.packaging : '' }}
      </p>
      <template v-if="reviewing">
        <p v-if="!impact && !error">正在核对当前工单、销售和检验标准…</p>
        <template v-if="impact">
          <div class="figures">
            <span
              >待开工<b>{{ impact.pending }} 单</b></span
            ><span
              >生产中<b>{{ impact.running }} 单</b></span
            >
            <span
              >未交及待换货<b>{{ impact.sales }} 箱</b></span
            ><span
              >已放行未发货<b>{{ impact.stock }} 箱</b></span
            >
          </div>
          <p v-if="impact.jobs.length">
            关联工单（前 20 张） {{ impact.jobs.join('、') }}
          </p>
          <p>
            现行质检　IPQC
            {{ impact.quality.IPQC ? 'V' + impact.quality.IPQC : '未配置' }} ·
            FQC {{ impact.quality.FQC ? 'V' + impact.quality.FQC : '未配置' }}
          </p>
          <p>
            包装版号　{{ impact.prior_pack || '未记录' }} → {{ r.packaging }}
          </p>
          <p>
            已知过敏原　{{
              impact.prior_allergens
                ? impact.prior_allergens.join('、') || '无申报项'
                : '资料未登记'
            }}
            → {{ r.estimate.allergens.join('、') || '无申报项' }}
          </p>
          <div class="changes">
            <div>
              <b>物料与单位</b><b>原用量</b><b>新用量</b><b>现价 / 元</b>
            </div>
            <div v-for="c in impact.changes" :key="c.code">
              <span
                >{{ c.code }} · {{ c.name }} / {{ c.unit }}
                <strong v-if="c.replaces">替代 {{ c.replaces }}</strong></span
              ><span>{{ c.old_rate ?? '—' }}</span
              ><strong>{{ c.new_rate ?? '—' }}</strong
              ><span>{{ c.price ?? '缺价' }}</span>
            </div>
          </div>
          <p v-if="impact.last_trial">
            最近试制　{{ impact.last_trial.trial }} ·
            {{ impact.last_trial.actor }} · {{ impact.last_trial.input }} kg
            投入 / {{ impact.last_trial.output }} kg 产出 ·
            {{ impact.last_trial.note }}
          </p>
          <p
            v-if="!impact.aligned && ['待转产', '待审批'].includes(r.status)"
            class="warn"
          >
            转产基准已变化，请撤回并按当前配方重新建版。
          </p>
          <p v-if="op === 'plmRelease'" class="warn">
            确认后待开工工单采用新配方。在制批次和同版分批沿用原配方。请复核标签、过敏原、检验标准及客户约定。
          </p>
          <p v-if="op === 'plmRetire'" class="warn">
            停用后不可新接单或开工。恢复生产需新建版本并重新审批。
          </p>
        </template></template
      >
      <fieldset v-if="op !== 'impact'" :disabled="locked">
        <template v-if="op === 'plmFacts'">
          <b>{{ r.code }} · {{ r.name }}　每 100 g 原料</b>
          <div class="pair">
            <label v-for="(label, k) in nutrients" :key="k"
              >{{ label
              }}<input
                type="number"
                min="0"
                step="0.0001"
                required
                v-model.number="f[k]"
            /></label>
          </div>
          <label
            >过敏原<input
              v-model.trim="f.allergens"
              :required="!f.none"
              :disabled="f.none"
              placeholder="多项用顿号分隔"
          /></label>
          <label class="check"
            ><input type="checkbox" v-model="f.none" />已核实无已知过敏原</label
          >
          <label
            >资料依据<input
              required
              maxlength="140"
              placeholder="检测报告或供应商文件编号"
              v-model.trim="f.evidence"
          /></label>
        </template>
        <template v-else-if="op === 'plmCreate'">
          <p>
            保存后生成独立版本。成本取保存时的物料标准价，修改方案须复制建版。
          </p>
          <div class="pair">
            <label
              >产品编码<input
                required
                maxlength="80"
                v-model.trim="f.product"
                :readonly="!!r.product"
            /></label>
            <label
              >产品名称<input
                required
                maxlength="80"
                v-model.trim="f.name"
                :readonly="!!r.product"
            /></label>
            <label
              >包装版号<input
                required
                maxlength="80"
                v-model.trim="f.packaging" /></label
            ><label
              >保质期（天）<input
                required
                type="number"
                min="1"
                max="3650"
                v-model.number="f.life"
            /></label>
            <label
              >每箱件数<input
                required
                type="number"
                min="1"
                max="100000"
                v-model.number="f.packs" /></label
            ><label
              >单件净重（g）<input
                required
                type="number"
                step="0.001"
                min="0.001"
                v-model.number="f.grams"
            /></label>
          </div>
          <label
            >每箱加工费（元）<input
              required
              type="number"
              min="0"
              step="0.01"
              v-model.number="f.processing"
          /></label>
          <label
            >工艺要求<input required maxlength="400" v-model.trim="f.process"
          /></label>
          <div class="spreadline">
            <b>每箱标准用量</b
            ><strong v-if="f.grams && f.packs"
              >每箱
              {{ Number(((f.grams * f.packs) / 1000).toFixed(6)) }} kg</strong
            >
          </div>
          <small
            >使用物料档案的计量单位。替换原料或包材时，填写新编码并选择被替换的原编码。</small
          >
          <div class="part" v-for="(l, i) in f.parts" :key="i">
            <div class="pair">
              <label
                >物料编码<input
                  v-model.trim="l.material"
                  required
                  maxlength="80"
              /></label>
              <label
                >每箱用量<input
                  required
                  type="number"
                  step="0.000001"
                  min="0.000001"
                  v-model.number="l.rate"
              /></label>
              <label v-if="base.length"
                >替代原编码<select v-model="l.replaces">
                  <option value="">不替代</option>
                  <option v-for="code in base" :key="code">{{ code }}</option>
                </select></label
              >
              <button
                v-if="f.parts.length > 1"
                type="button"
                class="link"
                @click="f.parts.splice(i, 1)"
              >
                移除本项
              </button>
            </div>
          </div>
          <button
            type="button"
            v-if="f.parts.length < 60"
            class="btn"
            @click="f.parts.push(part())"
          >
            <Plus :size="15" />添加物料
          </button>
        </template>
        <template v-else-if="op === 'plmTrial'">
          <p>记录独立试制样品，不计入正式库存和产量。</p>
          <label
            >试制批号<input required maxlength="80" v-model.trim="f.trial"
          /></label>
          <div class="pair">
            <label
              >投入（kg）<input
                type="number"
                required
                min="0.001"
                step="0.001"
                v-model.number="f.inputKg"
            /></label>
            <label
              >产出（kg）<input
                type="number"
                required
                min="0"
                step="0.001"
                v-model.number="f.outputKg"
            /></label>
          </div>
          <label
            >试制结果<select v-model="f.decision" required>
              <option disabled value="">请选择</option>
              <option>通过</option>
              <option>失败</option>
            </select></label
          >
        </template>
        <label v-else-if="op === 'plmReview'"
          >审批结论<select required v-model="f.decision">
            <option disabled value="">请选择</option>
            <option>通过</option>
            <option>驳回</option>
          </select></label
        >
        <label v-if="op === 'plmRelease' || op === 'plmRetire'" class="check"
          ><input type="checkbox" required />已核对以上影响并确认执行</label
        >
        <label
          >操作说明<input
            required
            maxlength="240"
            v-model.trim="f.note"
            placeholder="填写变更原因或试制、审批依据"
        /></label>
      </fieldset>
      <p class="warn" role="alert" v-if="error">{{ error }}</p>
      <div class="spreadline use">
        <button type="button" class="btn" @click="close" :disabled="busy">
          {{ op === 'impact' ? '关闭窗口' : '取消' }}
        </button>
        <button
          v-if="op !== 'impact'"
          class="primary"
          :disabled="
            busy ||
            disabled ||
            (reviewing && !impact) ||
            (op === 'plmRelease' && !impact?.aligned)
          "
        >
          {{ retry ? '重试原操作' : '确认提交' }}
        </button>
      </div>
    </form>
  </dialog>
</template>
<style scoped src="./desk.css"></style>
<style scoped>
dialog {
  width: min(640px, 95vw);
}
.pair {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 10px;
}
.part {
  background: #f4f7fa;
  padding: 12px;
  border-radius: 10px;
}
.check {
  display: flex;
  align-items: center;
}
input:not([type='checkbox']),
select {
  width: 100%;
  min-width: 0;
}
.check input {
  width: 16px;
  height: 16px;
}
.changes {
  margin: 16px 0;
  font-size: 13px;
}
.changes > div {
  display: grid;
  grid-template-columns: 2fr 1fr 1fr 1fr;
  gap: 8px;
  padding: 10px 0;
  border-bottom: 1px solid #e1e9ef;
}
.changes > div:first-child {
  color: #566c7e;
}
</style>
