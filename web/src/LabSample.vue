<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { date, type Row } from './api';
const props = defineProps<{
  data: Row;
  busy: boolean;
  onsite: boolean;
  events: Row[];
}>();
const emit = defineEmits<{ save: [Row]; more: [number] }>();
const form = ref<Row>({
  batch: '',
  code: '',
  publication: '',
  lot: '',
  line: 0,
  quantity: '',
  unit: '',
  location: '',
});
const c = computed(() => props.data.current),
  rights = computed(() => props.data.rights);
const names: Row = { food: '食品', cosmetics: '化妆品', household: '日化' };
const note = ref(''),
  value = ref(''),
  evidence = ref(''),
  point = ref(0);
const independent = computed(
  () => c.value.independent && props.data.actor !== c.value.progress.reviewer,
);
const due = (day: number) => Date.parse(c.value.created) + day * 86400000;
const reached = (day: number) => due(day) <= Date.parse(props.data.stamp);
const reading = (n: number) =>
  c.value.progress.readings.find((x: Row) => x.point === n);
const sourceKey=ref('');
watch(()=>props.data.ready,rows=>{
  if(sourceKey.value && !rows?.some((x:Row)=>x.batch+'-'+x.stage===sourceKey.value)){
    sourceKey.value=''
    bind()
  }
})
function bind() {
  const r = props.data.ready?.find((x:Row)=>x.batch+'-'+x.stage===sourceKey.value);
  Object.assign(form.value,{batch:r?.batch || "",retest:r?.retest===true,line:r?.line || 0,lot:r?.lot || '',publication:r?.publication || ''});
}
function send(action: string) {
  const body: Row = {
    action,
    note: note.value.trim(),
    revision: c.value?.revision || 0,
    code: c.value?.code,
  };
  if (!c.value) Object.assign(body, form.value);
  else if (point.value)
    Object.assign(body, {
      point: point.value,
      value: value.value.trim(),
      evidence: evidence.value.trim(),
    });
  emit('save', body);
}
function choose(n: number) {
  point.value = n;
  value.value = evidence.value = note.value = '';
}
</script>
<template>
  <fieldset v-if="!c" :disabled="busy || !onsite || !rights.inspect">
    <label>检验来源<select v-model="sourceKey" @change="bind">
      <option value="">独立模拟样品</option>
      <option v-for="s in data.ready" :key="s.batch+s.stage" :value="s.batch+'-'+s.stage">{{ s.line }} 号线 · {{ s.product }} · {{ s.stage }} · {{ s.lot }} · V{{ s.version }}</option>
    </select></label>
    <p v-if="form.batch">生产样品 · {{ form.lot }}，按开批时锁定的标准检验</p>
    <label v-else
      >适用标准<select v-model="form.publication">
        <option value="">请选择已发布的标准</option>
        <option
          v-for="s in data.standards"
          :key="s.operation"
          :value="s.operation"
        >
          {{ names[s.industry] }} · {{ s.item }} · {{ s.stage }} · V{{
            s.version
          }}
          · {{ s.basis }}
        </option>
      </select></label
    >
    <p v-if="!form.batch && !data.standards.length">
      暂无匹配标准，请在「检验标准 → 行业标准」提交并审批。
    </p>
    <div class="fields">
      <label>样品编号<input v-model.trim="form.code" maxlength="60" /></label>
      <label v-if="!form.batch">模拟批号<input v-model.trim="form.lot" maxlength="80" /></label>
      <label v-if="!form.batch"
        >所属产线<select v-model="form.line">
          <option :value="0">请选择</option>
          <option v-for="l in data.lines" :key="l.id" :value="l.id">
            {{ l.id }} · {{ l.name }}
          </option>
        </select></label
      >
      <label
        >留样位置<input v-model.trim="form.location" maxlength="80"
      /></label>
      <label
        >留样数量<input v-model.trim="form.quantity" inputmode="decimal"
      /></label>
      <label>数量单位<input v-model.trim="form.unit" maxlength="12" /></label>
    </div>
    <label
      >登记说明<input v-model="note" maxlength="300" placeholder="至少 4 字"
    /></label>
    <div class="row79">
      <button
        class="primary"
        :disabled="!form.publication || note.trim().length < 4"
        @click="send('登记')"
      >
        确认登记
      </button>
    </div>
  </fieldset>
  <div v-else class="sheet">
    <div class="row79">
      <h3>{{ c.code }} · {{ names[c.industry] }} · {{ c.retest ? '料体到期复检' : c.stage }}</h3>
      <b :class="['badge', { bad: c.phase === '隔离' }]">{{
        c.disposed ? '已处置' : c.phase
      }}</b>
    </div>
    <p>
      {{ c.line }} 号线 · {{ c.batch ? "生产批次 " + c.batch : "模拟批号" }} · {{ c.lot }} · {{ c.item }} V{{ c.version }} ·
      {{ c.protocol.basis }}
    </p>
    <div class="info">
      留样 {{ c.quantity }} {{ c.unit }} · {{ c.location }} ·
      {{ c.protocol.keepDays }} 天 · {{ date(c.expires) }} 到期<br />
      {{ c.actor }} 于 {{ date(c.created) }} 登记
      <span v-if="c.due"> · 下次检验 {{ date(c.due) }}</span>
    </div>
    <p class="warn" v-if="c.phase === '隔离'">
      有不合格结果，{{ c.batch ? "暂停后续流转与出货" : "已阻断模拟放行" }}。请核查原因，使用新报告复测或由独立人员拒绝。
    </p>
    <p v-if="c.phase === '待复核' || c.phase === '待终审'" class="subtle">
      {{
        c.phase === '待复核'
          ? '待未参与检验的人员复核'
          : '已由 ' + c.progress.reviewer + ' 复核，待第三人终审'
      }}
    </p>
    <div v-for="(x, k) in c.protocol.points" :key="k" class="chunk">
      <strong>{{ Number(k) + 1 }}. {{ x.name }} · {{ x.category }}</strong>
      <span class="badge"
        >{{ x.blocking ? '必检' : '跟踪' }} · 第 {{ x.day }} 天</span
      >
      <div>
        {{ x.method }} ·
        {{
          x.expected
            ? '期望 ' + x.expected
            : '范围 ' + x.low + ' ～ ' + x.high + ' ' + x.unit
        }}
      </div>
      <div
        v-if="reading(Number(k) + 1)"
        :class="{ bad: !reading(Number(k) + 1).passed }"
      >
        {{ reading(Number(k) + 1).passed ? '合格' : '不合格' }} ·
        {{ reading(Number(k) + 1).value }} {{ x.unit }} ·
        {{ reading(Number(k) + 1).evidence }} ·
        {{ reading(Number(k) + 1).actor }}
      </div>
      <div v-else class="subtle">
        {{ reached(x.day) ? '已到检验时间' : '未到检验时间' }} ·
        {{ date(new Date(due(x.day)).toISOString()) }}
      </div>
      <div
        v-if="
          onsite &&
          rights.inspect &&
          c.phase !== '已拒绝' &&
          !c.disposed &&
          c.progress.reviewer !== data.actor &&
          c.progress.decider !== data.actor &&
          reached(x.day) &&
          !reading(Number(k) + 1)?.passed
        "
      >
        <button
          class="btn"
          :disabled="busy"
          v-if="point !== Number(k) + 1"
          @click="choose(Number(k) + 1)"
        >
          {{ reading(Number(k) + 1) ? '复测' : '录入结果' }}
        </button>
        <fieldset :disabled="busy" v-else>
          <div class="fields">
            <label
              >{{ x.expected ? '报告结论' : '实测值'
              }}<input v-model="value" maxlength="80"
            /></label>
            <label
              >原始报告编号<input v-model="evidence" maxlength="120"
            /></label>
            <label
              >检验说明<input
                v-model="note"
                maxlength="300"
                placeholder="至少 4 字"
            /></label>
          </div>
          <div class="row79">
            <button
              class="primary"
              :disabled="
                !value.trim() || !evidence.trim() || note.trim().length < 4
              "
              @click="send(reading(point) ? '复测' : '检验')"
            >
              {{ reading(point) ? '提交复测' : '保存结果' }}
            </button>
            <button class="btn" @click="choose(0)">取消录入</button>
          </div>
        </fieldset>
      </div>
    </div>
    <template v-if="onsite && !point && !c.disposed">
      <template
        v-if="
          independent &&
          ((rights.review && c.phase === '待复核') ||
            (rights.decide && ['待复核', '待终审', '隔离'].includes(c.phase)))
        "
      >
        <label
          >复核或判定意见<input
            v-model="note"
            maxlength="300"
            :disabled="busy"
            placeholder="至少 4 字"
        /></label>
        <fieldset class="row79" :disabled="busy || note.trim().length < 4">
          <button
            class="primary"
            v-if="rights.review && c.phase === '待复核'"
            @click="send('复核')"
          >
            复核通过
          </button>
          <button
            class="primary"
            v-if="rights.decide && c.phase === '待终审'"
            @click="send(c.batch ? '终审通过' : '模拟放行')"
          >
            {{ c.batch ? "终审通过" : "模拟放行" }}
          </button>
          <button class="btn" v-if="rights.decide" @click="send('拒绝')">
            拒绝样品
          </button>
        </fieldset>
      </template>
      <template
        v-if="
          rights.dispose &&
          ['已拒绝', '模拟放行', '终审通过'].includes(c.phase) &&
          !c.due &&
          reached(c.protocol.keepDays)
        "
      >
        <label
          >留样处置记录<input
            v-model="note"
            maxlength="300"
            placeholder="填写处置方式及依据"
        /></label>
        <div class="row79">
          <button
            class="btn"
            :disabled="busy || note.trim().length < 4"
            @click="send('处置')"
          >
            登记留样处置
          </button>
        </div>
      </template>
    </template>
    <h3>检验与审批履历 · {{ c.revision }}</h3>
    <div class="history79" v-for="r in events" :key="r.operation">
      <b>#{{ r.revision }} {{ r.action }} · {{ r.phase }}</b
      >　{{ r.actor }} · {{ date(r.created) }}
      <div v-if="r.reading" :class="{ bad: !r.reading.passed }">
        {{ c.protocol.points[r.reading.point - 1].name }} ·
        {{ r.reading.value }}
        {{ c.protocol.points[r.reading.point - 1].unit }} ·
        {{ r.reading.passed ? '合格' : '不合格' }} · {{ r.reading.evidence }}
      </div>
      <div class="subtle">{{ r.note }}</div>
    </div>
    <button
      v-if="events.length && events[events.length - 1].revision > 1"
      class="btn"
      :disabled="busy"
      @click="$emit('more', events[events.length - 1].revision)"
    >
      更早记录
    </button>
  </div>
</template>
