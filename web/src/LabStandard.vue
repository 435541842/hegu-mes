<script setup lang="ts">
import { computed, ref } from 'vue';
import { date, type Row } from './api';
const props = defineProps<{ data: Row; pair: Row; busy: boolean }>();
const emit = defineEmits<{ save: [Row] }>();
const { latest, live, history } = props.data.detail;
const pending = latest?.action === '提交',
  locked = pending || !props.data.edit;
const note = ref('');
const makePoint = (category: string) => ({
  category,
  name: '',
  method: '',
  unit: '',
  low: '',
  high: '',
  expected: '',
  day: 0,
  blocking: true,
  numeric: category === '理化',
});
const draft = ref<Row>(
  latest
    ? {
        basis: latest.protocol.basis,
        keepDays: latest.protocol.keepDays,
        points: latest.protocol.points.map((x: Row) => ({
          ...x,
          numeric: !x.expected,
          low: x.low ?? '',
          high: x.high ?? '',
        })),
      }
    : { basis: '', keepDays: 1, points: [makePoint('理化')] },
);
const title = computed(
  () =>
    props.data.industries.find((x: Row) => x.code === props.pair.industry)
      ?.name,
);
// Starter labels only. Acceptance criteria and report references come from the factory.
const suggestions = computed(() => {
  const stage = props.pair.stage;
  if (stage === '包材')
    return [
      ['包材相容性', '相容性报告结论'],
      ['感官', '印刷与外观'],
    ];
  if (props.pair.industry === 'food')
    return [
      ['感官', '色泽与气味'],
      ['理化', '净含量'],
      ['其他', '过敏原标识核对'],
    ];
  if (props.pair.industry === 'household')
    return [
      ['理化', '调配液 pH'],
      ['感官', '外观'],
      ['包材相容性', '容器密封性'],
    ];
  return [
    ...(stage === '原料'
      ? [['其他', '原料资料核对']]
      : [
          ['其他', '配方备案资料核对'],
          ['清洁消毒', '清场记录核对'],
        ]),
    ['理化', 'pH'],
    ['理化', '黏度'],
    ['微生物', '微生物报告结论'],
    ['感官', stage === '半成品' ? '料体外观' : '外观与气味'],
    ...(stage === '成品'
      ? [
          ['灌装核验', '首件灌装核对'],
          ['包材相容性', '包材相容性报告'],
          ['稳定性', '外观变化'],
        ]
      : []),
  ];
});
function addSuggested(category: string, name: string) {
  const rows = draft.value.points;
  const row = { ...makePoint(category), name };
  if (
    rows.length === 1 &&
    !rows[0].name &&
    !rows[0].method &&
    !rows[0].unit &&
    rows[0].low === '' &&
    rows[0].high === '' &&
    !rows[0].expected
  )
    rows.splice(0, 1, row);
  else rows.push(row);
}
function submit(action: string, retire = false) {
  const body: Row = {
    ...props.pair,
    action,
    revision: latest?.revision || 0,
    retire,
    note: note.value.trim(),
  };
  if (action === '提交' && !retire) {
    body.basis = draft.value.basis.trim();
    body.keepDays = draft.value.keepDays;
    body.points = draft.value.points.map((x: Row) => ({
      category: x.category,
      name: x.name.trim(),
      method: x.method.trim(),
      unit: x.numeric ? x.unit.trim() : '',
      low: x.numeric ? String(x.low) : '',
      high: x.numeric ? String(x.high) : '',
      expected: x.numeric ? '' : x.expected.trim(),
      day: x.day,
      blocking: x.blocking,
    }));
  }
  emit('save', body);
}
</script>
<template>
  <div class="sheet">
    <h3>{{ title }} · {{ pair.stage }} · {{ pair.item }}</h3>
    <p class="subtle">
      {{
        live && !live.retire
          ? '生效 V' + live.version + ' · ' + live.protocol.basis
          : '无生效版本'
      }}
      · 新发布仅影响后续登记
    </p>
    <p class="warn" v-if="pending">
      待审批 V{{ latest.version }} ·
      {{ latest.retire ? '申请停用' : '申请发布' }} · {{ latest.actor }} ·
      {{ latest.note }}
    </p>
    <p v-else-if="latest">
      最近变更 V{{ latest.version }} · {{ latest.action
      }}{{ latest.retire ? '（停用）' : '' }} · {{ latest.note }}
    </p>
    <details v-if="live && !live.retire">
      <summary>查看生效标准</summary>
      <p>留样 {{ live.protocol.keepDays }} 天</p>
      <p v-for="(x, j) in live.protocol.points" :key="j">
        第 {{ x.day }} 天 · {{ x.category }} · {{ x.name }} · {{ x.method }} ·
        {{ x.expected || x.low + ' ～ ' + x.high + ' ' + x.unit }} ·
        {{ x.blocking ? '必检' : '跟踪' }}
      </p>
    </details>
    <fieldset :disabled="busy || locked">
      <div class="fields">
        <label
          >标准依据<input
            v-model="draft.basis"
            maxlength="150"
            placeholder="受控文件编号及版本"
        /></label>
        <label
          >留样天数<input
            type="number"
            min="1"
            max="3650"
            v-model.number="draft.keepDays"
        /></label>
      </div>
      <div v-if="!locked" class="row79">
        <strong>常用项目</strong>
        <button
          class="btn"
          v-for="s in suggestions"
          :key="s[1]"
          :disabled="draft.points.length >= 40"
          @click="addSuggested(s[0], s[1])"
        >
          {{ s[1] }}
        </button>
      </div>
      <div class="chunk" v-for="(x, k) in draft.points" :key="k">
        <div class="row79">
          <strong>项目 {{ Number(k) + 1 }}</strong>
          <button
            v-if="!locked"
            class="btn"
            :disabled="draft.points.length === 1"
            @click="draft.points.splice(k, 1)"
          >
            移除项目
          </button>
        </div>
        <div class="fields">
          <label
            >类别<select
              v-model="x.category"
              @change="
                x.day = 0;
                x.blocking = true;
              "
            >
              <option v-for="name in data.categories" :key="name">
                {{ name }}
              </option>
            </select></label
          >
          <label>项目名称<input v-model="x.name" maxlength="40" /></label>
          <label
            >方法或报告依据<input v-model="x.method" maxlength="100"
          /></label>
          <label
            >判定方式<select v-model="x.numeric">
              <option :value="true">数值范围</option>
              <option :value="false">结论匹配</option>
            </select></label
          >
          <template v-if="x.numeric">
            <label>单位<input v-model="x.unit" maxlength="16" /></label>
            <label>下限<input v-model="x.low" inputmode="decimal" /></label>
            <label>上限<input v-model="x.high" inputmode="decimal" /></label>
          </template>
          <label v-else
            >期望结论<input
              v-model="x.expected"
              maxlength="80"
              placeholder="按报告原文精确匹配"
          /></label>
          <template v-if="x.category === '稳定性'">
            <label
              >登记后第几天<input
                v-model.number="x.day"
                type="number"
                min="0"
                :max="draft.keepDays"
            /></label>
            <label
              >放行要求<select v-model="x.blocking">
                <option :value="true">通过后才可放行</option>
                <option :value="false">持续跟踪</option>
              </select></label
            >
          </template>
        </div>
      </div>
      <div class="row79" v-if="!locked">
        <button
          class="btn"
          v-for="name in data.categories"
          :key="name"
          :disabled="draft.points.length >= 40"
          @click="draft.points.push(makePoint(name))"
        >
          + {{ name }}
        </button>
      </div>
    </fieldset>
    <p class="subtle">
      请依据工厂批准的标准填写。仅稳定性项目可延后，跟踪项若不合格也将隔离。
    </p>
    <template v-if="data.edit">
      <label
        >提交或审批意见<input
          v-model="note"
          :disabled="busy"
          maxlength="300"
          placeholder="至少 4 字"
      /></label>
      <fieldset class="row79" :disabled="busy || note.trim().length < 4">
        <template v-if="!pending">
          <button class="primary" @click="submit('提交')">提交标准</button>
          <button
            class="btn"
            v-if="live && !live.retire"
            @click="submit('提交', true)"
          >
            申请停用生效标准
          </button>
        </template>
        <button
          v-else-if="latest.actor === data.actor"
          class="btn"
          @click="submit('撤销')"
        >
          撤销提交
        </button>
        <template v-else>
          <button class="primary" @click="submit('发布')">
            {{ latest.retire ? '批准停用' : '批准发布' }}
          </button>
          <button class="btn" @click="submit('退回')">退回标准</button>
        </template>
      </fieldset>
    </template>
    <h3 v-if="history.length">最近变更</h3>
    <div class="history79" v-for="r in history" :key="r.revision">
      V{{ r.version }} · {{ r.action }}{{ r.retire ? '（停用）' : '' }} ·
      {{ r.basis }} · {{ r.actor }} · {{ date(r.created) }}<br />{{ r.note }}
    </div>
  </div>
</template>
