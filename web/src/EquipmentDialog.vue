<script setup lang="ts">
import { ref, onMounted, watch } from 'vue';
import { X } from 'lucide-vue-next';
import { actions, terminal, request, type Row } from './api';
const props = defineProps<{
  op: string;
  row: Row;
  model: Row;
  device: string;
  disabled: boolean;
}>();
const emit = defineEmits(['close', 'saved']);
const r = props.row,
  op = props.op;
const machine = r.machine || r.code;
const revision = r.revision || 0;
const tasks: string[] = r.checklist ? r.checklist.split('|') : [];
const repair = { machine, ticket: r.ticket, revision };
function shanghai(v: string) {
  if (!v) return '';
  return new Date(Date.parse(v) + 28800000).toISOString().slice(0, 16);
}
const initial: Row = {
  machineSave: {
    machine,
    name: r.name,
    line: r.line || props.model.lines?.[0]?.id,
    model: r.model,
    owner: r.owner_name,
    unit: r.unit || '箱',
    ideal: r.ideal,
    serialNo: r.serial_no,
    commissioned: r.commissioned,
    warranty: r.warranty,
    retired: !!r.retired,
    lossRate: r.loss_rate,
    checklist: r.checklist || '',
    inspectDays: r.inspect_days || 1,
    maintainDays: r.maintain_days || 30,
    instructions: r.instructions,
    protocol: r.protocol || '手工',
    point: r.point,
    enabled: r.enabled ?? true,
    revision,
  },
  serviceLog: {
    machine,
    revision,
    kind: r.kind,
    result: '正常',
    findings: tasks.map(() => ''),
  },
  repairOpen: {
    machine,
    stopped: false,
    priority: r.call ? '紧急' : '普通',
    andon: r.call?.id,
    andonRevision: r.call?.revision,
    note: r.call?.summary?.slice(0, 200).trim() || '',
  },
  repairAssign: { ...repair, assignee: r.assignee },
  repairFinish: { ...repair },
  repairAccept: { ...repair, decision: '通过' },
  stopLog: { machine, reason: '设备故障' },
  stopEnd: { machine, stop: r.stopped || r.code },
  spareSave: {
    part: r.code,
    name: r.name,
    unit: r.unit || '件',
    unitCost: r.unit_cost,
    minimum: r.minimum ?? 1,
    revision,
  },
  sparePost: { part: r.code, kind: r.kind, qty: 1 },
  oeeSave: {
    machine,
    day: r.day || props.model.previous,
    shift: r.shift || '白班',
    starts: shanghai(r.starts),
    ends: shanghai(r.ends),
    source: r.source || '设备计数',
    ideal: r.ideal,
    total: r.total,
    rejects: r.rejects ?? 0,
    revision,
  },
};
const f = ref<Row>({
  id: crypto.randomUUID(),
  terminal,
  device: props.device,
  note: '',
  ...initial[op],
});
const dlg = ref<HTMLDialogElement>(),
  busy = ref(false),
  error = ref(''),
  retry = ref<Row>(),
  preview = ref<Row>(),
  fetching = ref(false);
let token = 0;
async function windowForShift(reset = true) {
  const id = ++token;
  const { machine, day, shift } = f.value;
  preview.value = undefined;
  error.value = '';
  if (!day) {
    fetching.value = false;
    return;
  }
  fetching.value = true;
  try {
    const x = await request(
      'oee?' + new URLSearchParams({ section: 'preview', machine, day, shift }),
    );
    if (id !== token) return;
    preview.value = x;
    if (reset || f.value.source !== '设备计数') {
      f.value.starts = x.starts;
      f.value.ends = x.ends;
    }
    if (f.value.source === '产线报工') f.value.total = x.total;
    if (f.value.source === '联网采集') {
      f.value.total = x.signal?.issue ? null : x.signal?.total;
      f.value.rejects = x.signal?.issue ? null : x.signal?.rejects;
    }
  } catch (e: any) {
    if (id === token) error.value = e.message;
  } finally {
    if (id === token) fetching.value = false;
  }
}
watch(
  () => [f.value.day, f.value.shift, f.value.source],
  () => {
    if (op === 'oeeSave') windowForShift();
  },
);
onMounted(() => {
  dlg.value?.showModal();
  if (op === 'oeeSave') windowForShift(!revision);
});
function close() {
  if (!busy.value) {
    dlg.value?.close();
    emit('close');
  }
}
async function submit() {
  if (props.disabled || busy.value || fetching.value) return;
  const payload = retry.value || { ...f.value };
  if (op === 'machineSave' && payload.protocol === '手工') payload.point = '';
  for (const key of [
    'commissioned',
    'warranty',
    'unitCost',
    'lossRate',
    'hourly',
    'external',
    'minutes',
  ])
    if (payload[key] === '') delete payload[key];
  if (op === 'serviceLog' && tasks.length)
    payload.result = payload.findings.includes('异常') ? '异常' : '正常';
  busy.value = true;
  error.value = '';
  try {
    const res = await request('actions/' + op, payload);
    if (!res.ok || res.id !== payload.id) throw Error('回执不符');
    dlg.value?.close();
    emit('saved', res, payload);
  } catch (e: any) {
    if (!e.status || e.status >= 500) {
      retry.value = payload;
      error.value = '回执未确认，请使用原操作号重试。';
    } else {
      error.value = e.message;
      retry.value = undefined;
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
        <h2>{{ actions[op] }} {{ r.kind }}</h2>
        <button
          type="button"
          class="link"
          @click="close"
          :disabled="busy"
          aria-label="关闭"
        >
          <X :size="18" />
        </button>
      </div>
      <p v-if="!['machineSave', 'spareSave'].includes(op)">
        {{ f.machine || f.part }} · {{ r.name }} {{ r.ticket }}
      </p>
      <fieldset :disabled="busy || !!retry">
        <template v-if="op === 'machineSave'">
          <label
            >设备编码<input
              required
              maxlength="48"
              :disabled="!!revision"
              v-model.trim="f.machine"
          /></label>
          <label
            >设备名称<input required maxlength="80" v-model.trim="f.name"
          /></label>
          <label
            >所属产线<select required :disabled="!!revision" v-model="f.line">
              <option v-for="l in model.lines" :key="l.id" :value="l.id">
                {{ l.name }}
              </option>
            </select></label
          >
          <label
            >型号<input required maxlength="80" v-model.trim="f.model"
          /></label>
          <label
            >出厂编号<input maxlength="64" v-model.trim="f.serialNo"
          /></label>
          <div class="pair">
            <label
              >投用日期<input
                type="date"
                v-model="f.commissioned"
                :required="!!r.commissioned"
                :max="model.today"
            /></label>
            <label
              >保修截止<input
                type="date"
                v-model="f.warranty"
                :required="!!r.warranty"
                :min="f.commissioned"
            /></label>
          </div>
          <label
            >负责人<input required maxlength="80" v-model.trim="f.owner"
          /></label>
          <div class="pair">
            <label
              >计量单位<input
                required
                maxlength="12"
                :disabled="!!revision"
                v-model.trim="f.unit"
            /></label>
            <label
              >理想节拍（秒/单位）<input
                type="number"
                required
                min="0.001"
                max="10000000"
                step="0.001"
                v-model.number="f.ideal"
            /></label>
            <label
              >点检周期（天）<input
                type="number"
                min="1"
                max="3650"
                required
                v-model.number="f.inspectDays"
            /></label>
            <label
              >保养周期（天）<input
                type="number"
                min="1"
                max="3650"
                required
                v-model.number="f.maintainDays"
            /></label>
          </div>
          <label
            >点检及保养要求<input
              required
              maxlength="200"
              v-model.trim="f.instructions"
          /></label>
          <label
            >采集方式<select v-model="f.protocol">
              <option
                v-for="k in [
                  '手工',
                  'PLC',
                  'Modbus TCP',
                  'OPC UA',
                  '电子秤 TCP',
                ]"
                :key="k"
              >
                {{ k }}
              </option>
            </select></label
          >
          <label v-if="f.protocol !== '手工'"
            >采集点位标识（不填密码）<input
              required
              v-model.trim="f.point"
              maxlength="120"
          /></label>
          <label
            >检查清单（点检和保养共用）<input
              maxlength="491"
              placeholder="清洁|张紧度|急停检查"
              v-model.trim="f.checklist"
          /></label>
          <small>以 | 分隔，最多 12 项。留空时只登记整体结果。</small>
          <label
            >停机损失标准（元/小时）<input
              type="number"
              min="0"
              max="10000000"
              step="0.01"
              v-model.number="f.lossRate"
              :required="r.loss_rate != null"
              placeholder="留空表示尚未定价"
          /></label>
          <label
            >状态<select v-model="f.enabled" @change="f.retired = false">
              <option :value="true">启用</option>
              <option :value="false">停用</option>
            </select></label
          >
          <label v-if="revision && !f.enabled"
            >停用类型<select v-model="f.retired">
              <option :value="false">暂时停用</option>
              <option :value="true">退役归档</option>
            </select></label
          >
        </template>
        <template v-if="op === 'serviceLog'">
          <p>{{ r.instructions }}</p>
          <label v-for="(task, index) in tasks" :key="task"
            >{{ index + 1 }} · {{ task }}
            <select required v-model="f.findings[index]">
              <option value="" disabled>请选择</option>
              <option>正常</option>
              <option>异常</option>
            </select>
          </label>
          <label v-if="!tasks.length"
            >执行结果<select v-model="f.result">
              <option>正常</option>
              <option>异常</option>
            </select></label
          >
          <p v-if="f.result === '异常' || f.findings.includes('异常')">
            提交后自动生成报修单，若设备停机请另行登记。
          </p>
        </template>
        <template v-if="op === 'repairOpen'">
          <p v-if="r.call">
            来自 {{ r.call.name }} 安灯 #{{ r.call.id }}，请确认实际生产设备。
          </p>
          <label
            >报修优先级<select v-model="f.priority">
              <option>普通</option>
              <option>紧急</option>
            </select></label
          >
        </template>
        <label v-if="op === 'repairOpen' && !r.stopped"
          >是否同时停机<select v-model="f.stopped">
            <option :value="false">仅报修</option>
            <option :value="true">从现在起记录故障停机</option>
          </select></label
        >
        <label v-if="op === 'repairAssign'"
          >维修人员登录账号<input
            required
            v-model.trim="f.assignee"
            maxlength="80"
            placeholder="须有该产线的维修完工权限"
        /></label>
        <template v-if="op === 'repairFinish'">
          <p>仅填本次投入。返工会累加。全留空标记为待核，无费用请明确填 0。</p>
          <div class="pair">
            <label
              >本次人工（分钟）<input
                type="number"
                min="0"
                max="60000"
                v-model.number="f.minutes"
            /></label>
            <label
              >标准工费（元/小时）<input
                type="number"
                min="0"
                max="10000000"
                step="0.01"
                v-model.number="f.hourly"
            /></label>
          </div>
          <label
            >本次外协（元）<input
              type="number"
              min="0"
              max="10000000"
              step="0.01"
              v-model.number="f.external"
          /></label>
        </template>
        <p v-if="op === 'repairFinish'">
          请核实备件领退和实际复机。随本单开启的停机将在完工时结束。
        </p>
        <label v-if="op === 'repairAccept'"
          >验收结果<select v-model="f.decision">
            <option>通过</option>
            <option>返工</option>
          </select></label
        >
        <template v-if="op === 'stopLog' || op === 'stopEnd'">
          <template v-if="op === 'stopLog'">
            <label
              >停机原因<select v-model="f.reason">
                <option
                  v-for="k in [
                    '设备故障',
                    '换型清洗',
                    '缺料',
                    '保养',
                    '质量等待',
                    '其他',
                  ]"
                  :key="k"
                >
                  {{ k }}
                </option>
              </select></label
            >
            <label
              >停机时间（留空为现在）<input
                type="datetime-local"
                v-model="f.started"
            /></label>
          </template>
          <label
            >复机时间（{{
              op === 'stopLog' ? '留空为持续停机' : '留空为现在'
            }}）<input type="datetime-local" v-model="f.ended"
          /></label>
          <p>按上海时间登记，仅记录时长，不控制设备启停。</p>
        </template>
        <template v-if="op === 'spareSave'">
          <label
            >备件标准单价（元）<input
              type="number"
              min="0"
              max="10000000"
              step="0.01"
              v-model.number="f.unitCost"
              :required="r.unit_cost != null"
              placeholder="每单首次领用锁价"
          /></label>
          <label
            >备件编码<input
              required
              :disabled="!!revision"
              maxlength="48"
              v-model.trim="f.part"
          /></label>
          <label
            >备件名称<input required maxlength="80" v-model.trim="f.name"
          /></label>
          <label
            >计量单位<input
              required
              :disabled="!!revision"
              maxlength="12"
              v-model.trim="f.unit"
          /></label>
          <label
            >安全库存<input
              required
              type="number"
              min="0"
              max="10000000"
              v-model.number="f.minimum"
          /></label>
        </template>
        <template v-if="op === 'sparePost'">
          <label v-if="f.kind !== '入库'"
            >维修单号<input required maxlength="80" v-model.trim="f.ticket"
          /></label>
          <label
            >数量（{{ r.unit }}）<input
              required
              type="number"
              min="1"
              max="10000000"
              v-model.number="f.qty"
          /></label>
          <label
            >凭证号<input required maxlength="80" v-model.trim="f.voucher"
          /></label>
        </template>
        <template v-if="op === 'oeeSave'">
          <div class="pair">
            <label
              >生产日期<input
                type="date"
                required
                :disabled="!!revision"
                v-model="f.day"
                :max="model.today"
            /></label>
            <label
              >班次<select v-model="f.shift" :disabled="!!revision">
                <option>白班</option>
                <option>夜班</option>
              </select></label
            >
          </div>
          <label
            >数据来源<select v-model="f.source">
              <option>设备计数</option>
              <option v-if="preview?.signal || f.source === '联网采集'">
                联网采集
              </option>
              <option v-if="r.unit === '箱'">产线报工</option>
            </select></label
          >
          <p
            v-if="f.source === '联网采集' && preview"
            :class="{ warning: preview.signal?.issue }"
          >
            {{
              preview.signal?.issue ||
              (preview.signal
                ? '已校验 ' +
                  preview.signal.samples +
                  ' 个样本，累计计数 ' +
                  preview.signal.first +
                  ' 至 ' +
                  preview.signal.last
                : '缺少设备联网权限')
            }}
          </p>
          <p v-if="preview">
            本班已确认报工
            {{ preview.total }} 箱。仅当整线报工代表该设备总产量时引用。
          </p>
          <label
            >计划开始（上海时间）<input
              type="datetime-local"
              required
              :readonly="f.source !== '设备计数'"
              v-model="f.starts"
          /></label>
          <label
            >计划结束（上海时间）<input
              type="datetime-local"
              required
              :readonly="f.source !== '设备计数'"
              v-model="f.ends"
          /></label>
          <label
            >理想节拍（秒/{{ r.unit }}）<input
              type="number"
              step="0.001"
              min="0.001"
              max="10000000"
              required
              v-model.number="f.ideal"
          /></label>
          <div class="pair">
            <label
              >总产量（{{ r.unit }}）<input
                required
                :readonly="f.source !== '设备计数'"
                type="number"
                min="0"
                max="10000000"
                v-model.number="f.total"
            /></label>
            <label
              >不良数量（{{ r.unit }}）<input
                required
                type="number"
                min="0"
                :readonly="f.source === '联网采集'"
                :max="f.total"
                v-model.number="f.rejects"
            /></label>
          </div>
        </template>
        <label
          >操作说明<input
            required
            maxlength="200"
            v-model.trim="f.note"
            placeholder="记录实际情况或修订原因"
        /></label>
      </fieldset>
      <p class="warning" v-if="error || disabled">
        {{ disabled ? '请检查网络和授权' : error }}
      </p>
      <button
        type="submit"
        class="primary"
        :disabled="
          disabled ||
          busy ||
          fetching ||
          (op === 'oeeSave' &&
            (!preview ||
              (f.source === '联网采集' &&
                (!preview.signal || preview.signal.issue))))
        "
      >
        {{ retry ? '原单重试' : '确认提交' }}
      </button>
    </form>
  </dialog>
</template>
<style scoped src="./desk.css"></style>
<style scoped>
.pair {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px;
}
fieldset input,
fieldset select {
  min-width: 0;
  width: 100%;
}
.primary {
  width: 100%;
  min-height: 44px;
  margin-top: 16px;
}
</style>
