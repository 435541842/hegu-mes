<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { ArrowLeft, RefreshCw, FlaskConical } from 'lucide-vue-next';
import { request, date, type Row } from './api';
import LabStandard from './LabStandard.vue';
import LabSample from './LabSample.vue';
const props = defineProps<{
  design: boolean;
  offline: boolean;
  onsite: boolean;
}>();
defineEmits(['back']);
const data = ref<Row>({}),
  busy = ref(false),
  error = ref(''),
  notice = ref('');
const path = props.design ? 'lab/standards' : 'lab/samples';
const q = ref(''),
  page = ref(0),
  filter = ref(''),
  standard = ref('');
const industry = ref('cosmetics'),
  item = ref(''),
  stage = ref('成品'),
  code = ref('');
const selected = ref<Row>({}),
  creating = ref(false),
  events = ref<Row[]>([]);
const current = computed(() => data.value.current);
const names: Row = { food: '食品', cosmetics: '化妆品', household: '日化' };
const keyOf = (r: Row) => [r.industry, r.item, r.stage].join('/');
const overdue = (d: string) =>
  d && Date.parse(d) <= Date.parse(data.value.stamp);
let seq = 0;
async function load(before = 0) {
  if (props.offline) return;
  const n = ++seq;
  busy.value = true;
  error.value = '';
  const params = new URLSearchParams({ q: q.value, page: String(page.value) });
  if (props.design) {
    if (selected.value.item)
      for (const k of ['industry', 'item', 'stage'])
        params.set(k, selected.value[k]);
  } else {
    params.set('code', code.value);
    params.set('filter', filter.value);
    params.set('standard', standard.value);
    params.set('before', String(before));
  }
  try {
    const result = await request(path + '?' + params);
    if (n !== seq) return;
    if (
      before &&
      result.current &&
      result.current.revision === current.value?.revision
    ) {
      events.value.push(...result.current.events);
      return;
    }
    data.value = result;
    events.value = result.current?.events || [];
    if (code.value && !result.current) error.value = '未找到授权范围内的样品';
  } catch (e: any) {
    if (n === seq) {
      data.value = {};
      error.value = e.message;
    }
  } finally {
    if (n === seq) busy.value = false;
  }
}
function open(r?: Row) {
  if (props.design) {
    industry.value = r?.industry || industry.value;
    stage.value = r?.stage || stage.value;
    item.value = (r?.item || item.value).trim();
    if (!item.value) {
      error.value = '请输入检验对象编码';
      return;
    }
    selected.value = {
      industry: industry.value,
      item: item.value,
      stage: stage.value,
    };
  } else {
    code.value = r?.code || '';
    creating.value = !code.value;
  }
  notice.value = '';
  load();
}
function search(p = 0) {
  page.value = p;
  notice.value = '';
  load();
}
async function save(body: Row) {
  if (busy.value || props.offline || (!props.design && !props.onsite)) return;
  const n = ++seq;
  busy.value = true;
  error.value = notice.value = '';
  try {
    const out = await request(path, {
      id: crypto.randomUUID(),
      factory: data.value.factory,
      ...body,
    });
    if (n !== seq) return;
    if (!props.design) {
      code.value = body.code;
      creating.value = false;
    }
    notice.value = '已保存 · ' + out.state;
    await load();
  } catch (e: any) {
    if (n === seq) error.value = e.message;
  } finally {
    if (n === seq) busy.value = false;
  }
}
watch(
  () => props.offline,
  (off) => {
    ++seq;
    busy.value = false;
    data.value = {};
    events.value = [];
    notice.value = error.value = '';
    if (!off) load();
  },
  { immediate: true },
);
</script>
<template>
  <section class="lab79" aria-label="行业质量管理">
    <div class="toolbar">
      <button class="btn" @click="$emit('back')">
        <ArrowLeft :size="15" />返回{{ design ? '检验标准' : '质量作业' }}
      </button>
      <h2><FlaskConical :size="20" />{{ design ? '行业标准' : '专项质检' }}</h2>
      <button
        class="btn"
        :disabled="busy || offline"
        @click="
          notice = '';
          load();
        "
      >
        <RefreshCw :size="15" />刷新
      </button>
    </div>
    <div class="info">
      <b>生产检验与模拟检验</b> · 绑定生产批次的样品参与灌装和出货控制。独立样品仅用于演练。{{
        !onsite && !design ? '远程入口只读。' : ''
      }}
    </div>
    <div v-if="offline" class="warn">质检须联网操作，请恢复连接后重试。</div>
    <div
      v-if="notice"
      role="status"
      :class="current?.phase === '隔离' ? 'warn' : 'info'"
    >
      {{ notice }}
    </div>
    <div v-if="error" role="alert" class="warn">{{ error }}</div>
    <template v-if="data.rows && !offline">
      <fieldset v-if="design" class="sheet toolbar" :disabled="busy">
        <label
          >行业<select v-model="industry">
            <option v-for="x in data.industries" :key="x.code" :value="x.code">
              {{ x.name }}
            </option>
          </select></label
        >
        <label
          >检验对象编码<input
            v-model.trim="item"
            maxlength="64"
            placeholder="输入产品或物料编码"
            @keyup.enter="open()"
        /></label>
        <label
          >检验阶段<select v-model="stage">
            <option v-for="s in data.stages" :key="s">{{ s }}</option>
          </select></label
        >
        <button class="primary" @click="open()">
          {{ data.edit ? '打开或新建标准' : '查看标准' }}
        </button>
      </fieldset>
      <div class="panes">
        <div class="sheet side">
          <fieldset :disabled="busy" class="row79">
            <input
              v-model="q"
              aria-label="搜索记录"
              :placeholder="
                design ? '对象编码或阶段' : '样品号、批号或对象编码'
              "
              @keyup.enter="search()"
            />
            <select
              v-if="!design"
              aria-label="检验状态"
              v-model="filter"
              @change="search()"
            >
              <option value="">全部状态</option>
              <option
                v-for="s in [
                  '到期检验',
                  '留样到期',
                  '待检',
                  '隔离',
                  '待复核',
                  '待终审',
                  '终审通过',
                  '模拟放行',
                  '已拒绝',
                  '已处置',
                ]"
                :key="s"
              >
                {{ s }}
              </option>
            </select>
            <button class="btn" @click="search()">查询</button>
            <button
              v-if="!design && onsite && data.rights.inspect"
              class="primary"
              @click="open()"
            >
              登记样品
            </button>
          </fieldset>
          <p v-if="!data.rows.length">暂无匹配记录</p>
          <button
            v-for="r in data.rows.slice(0, 20)"
            class="result"
            :key="design ? keyOf(r) : r.code"
            :disabled="busy"
            :aria-pressed="
              design ? keyOf(r) === keyOf(selected) : code === r.code
            "
            @click="open(r)"
          >
            <strong
              >{{ design ? r.item : r.code }}
              <span class="badge" :class="{ bad: r.phase === '隔离' }">{{
                design
                  ? r.action === '提交'
                    ? '待审批'
                    : r.action
                  : r.disposed
                    ? '已处置'
                    : r.phase
              }}</span></strong
            >
            <span
              >{{ names[r.industry] }} · {{ r.stage }} ·
              {{
                design
                  ? r.live
                    ? '生效 V' + r.live
                    : '未生效'
                  : r.item + ' V' + r.version
              }}</span
            >
            <small v-if="design"
              >V{{ r.version }} {{ r.retire ? '停用' : '' }} · {{ r.actor }} ·
              {{ date(r.created) }}</small
            >
            <small v-else>{{ r.batch ? "生产" : "模拟" }} · {{ r.line }} 号线 · {{ r.lot }}</small>
            <b class="bad" v-if="overdue(r.due)">有到期检验项目</b>
            <b class="bad" v-if="!r.disposed && overdue(r.expires)">留样到期</b>
          </button>
          <div class="row79" v-if="page || data.rows.length > 20">
            <button
              class="btn"
              :disabled="busy || !page"
              @click="search(page - 1)"
            >
              上一页</button
            >第 {{ page + 1 }} 页<button
              class="btn"
              :disabled="busy || data.rows.length <= 20"
              @click="search(page + 1)"
            >
              下一页
            </button>
          </div>
        </div>
        <LabStandard
          v-if="design && data.detail"
          :key="keyOf(selected) + ':' + (data.detail.latest?.revision || 0)"
          :pair="selected"
          :data="data"
          :busy="busy"
          @save="save"
        />
        <div v-else-if="!design && creating" class="sheet">
          <h3>登记样品与留样</h3>
          <div class="row79">
            <input
              aria-label="筛选生效标准"
              v-model="standard"
              placeholder="产品编码、批号或阶段"
              @keyup.enter="load()"
            /><button class="btn" @click="load()" :disabled="busy">
              筛选生效标准
            </button>
          </div>
          <LabSample
            :data="data"
            :events="events"
            :busy="busy"
            :onsite="onsite"
            @save="save"
          />
        </div>
        <LabSample
          v-else-if="!design && current"
          :key="current.operation + ':' + current.revision"
          :data="data"
          :events="events"
          :busy="busy"
          :onsite="onsite"
          @save="save"
          @more="load"
        />
        <div class="sheet intro" v-else>
          <h3>
            {{ design ? '编制并审批行业检验标准' : '留样登记、独立复核与终审' }}
          </h3>
          <p>
            {{
              design
                ? '选择行业、对象编码和阶段，设置理化范围、报告结论和稳定性考察时间点。提交后须由另一人发布。'
                : '选择样品查看结果。新增样品前，请在「检验标准 → 行业标准」中发布适用标准。'
            }}
          </p>
        </div>
      </div>
    </template>
  </section>
</template>
<style scoped>
.lab79 {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 14px;
  color: #233d50;
  overflow-wrap: anywhere;
}
.lab79 :deep(.sheet) {
  min-width: 0;
  background: white;
  border-radius: 12px;
  padding: 18px;
  border: 1px solid #dfe7ed;
}
.lab79 :deep(fieldset) {
  margin: 0;
  min-width: 0;
  border: 0;
  padding: 0;
}
.lab79 :deep(fieldset.sheet) {
  padding: 16px;
}
.lab79 :deep(.row79),
.lab79 :deep(.toolbar),
.lab79 :deep(h2) {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}
.lab79 :deep(h2),
.lab79 :deep(h3) {
  margin: 0;
  font-size: 18px;
}
.lab79 :deep(h3) {
  font-size: 16px;
}
.lab79 :deep(label) {
  display: grid;
  min-width: 0;
  gap: 5px;
  max-width: 100%;
}
.lab79 :deep(input),
.lab79 :deep(select) {
  width: 100%;
  min-width: 0;
  max-width: 100%;
}
.lab79 :deep(.row79 > input),
.lab79 :deep(.row79 > label),
.lab79 :deep(.toolbar > label) {
  flex: 1 1 140px;
}
.lab79 :deep(.info),
.lab79 :deep(.warn) {
  padding: 12px 16px;
  background: #e1f3ef;
  border-radius: 8px;
  color: #036555;
  line-height: 1.6;
}
.lab79 :deep(.warn) {
  background: #fff1de;
  color: #93470d;
}
.lab79 :deep(.bad) {
  color: #b1381b;
}
.panes {
  display: grid;
  grid-template-columns: minmax(246px, 28%) minmax(0, 1fr);
  gap: 14px;
  align-items: start;
}
.lab79 :deep(.badge) {
  background: #eef3f6;
  padding: 4px 8px;
  border-radius: 6px;
  font-size: 12px;
}
.result {
  display: grid;
  background: #fff;
  gap: 7px;
  border: 1px solid #e4ebed;
  border-radius: 9px;
  width: 100%;
  padding: 12px;
  text-align: left;
  color: #334f61;
  margin: 10px 0;
}
.result strong {
  display: flex;
  justify-content: space-between;
  gap: 6px;
}
.result[aria-pressed='true'] {
  background: #f0fbf9;
  border-color: #218677;
}
.result small,
.lab79 :deep(.subtle) {
  color: #567183;
}
.side {
  max-height: 73vh;
  overflow: auto;
}
.lab79 :deep(.chunk) {
  border: 1px solid #e1e9ee;
  border-radius: 10px;
  padding: 14px;
  margin: 12px 0;
  line-height: 1.65;
}
.lab79 :deep(.fields) {
  display: grid;
  gap: 12px;
  margin: 12px 0;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 154px), 1fr));
}
.lab79 :deep(.row79) {
  margin: 10px 0;
}
.lab79 :deep(.history79) {
  padding: 10px 0;
  border-top: 1px solid #e4ebed;
  line-height: 1.7;
}
@media (max-width: 840px) {
  .panes {
    grid-template-columns: minmax(0, 1fr);
  }
  .side {
    max-height: 276px;
  }
  .lab79 :deep(.sheet) {
    padding: 12px;
  }
  .lab79 :deep(.chunk) {
    padding: 10px;
  }
}
</style>
