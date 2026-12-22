<script setup lang="ts">
import { computed, ref, watch, onBeforeUnmount } from 'vue';
import {
  RefreshCw,
  Plus,
  Search,
  FlaskConical,
  ClipboardCheck,
  Factory,
  Layers,
} from 'lucide-vue-next';
import { actions, request, date, fmt, type Row } from './api';
import DevelopmentDialog from './DevelopmentDialog.vue';
const props = defineProps<{
  session: Row;
  device: string;
  onsite: boolean;
  offline: boolean;
}>();
const emit = defineEmits(['reload', 'toast']);
const tabs: Row = {
  designs: '研发项目',
  current: '产品档案',
  materials: '原料与包材',
  versions: '配方版本',
  history: '试制与审批',
  batches: '生产批次',
  facts: '营养历史',
};
const stats = [
  ['trials', '研发试制', 'designs', FlaskConical, ''],
  ['reviews', '待审批', 'designs', ClipboardCheck, '待审批'],
  ['ready', '待转产', 'designs', Factory, '待转产'],
  ['active', '已生效', 'current', Layers, '生效'],
] as const;
const tab = ref('designs'),
  q = ref(''),
  page = ref(0),
  model = ref<Row>({}),
  op = ref(''),
  row = ref<Row>({}),
  error = ref(''),
  loading = ref(false);
const rows = computed<Row[]>(() => model.value.rows || []);
const fixed: Row = {
  leader: [
    'plmCreate',
    'plmTrial',
    'plmSubmit',
    'plmRelease',
    'plmRetire',
    'plmWithdraw',
  ],
  qc: ['plmFacts', 'plmTrial', 'plmReview'],
};
const filter = ref<Row>({});
function may(k: string) {
  if (!k || props.offline) return false;
  if (k === 'impact') return true;
  if (!props.onsite && ['plmTrial', 'plmRelease', 'plmRetire'].includes(k))
    return false;
  if (props.session.can) return props.session.can(k);
  return (
    props.session.roleKey === 'admin' ||
    fixed[props.session.roleKey]?.includes(k)
  );
}
let seq = 0,
  timer = 0;
async function read() {
  const id = ++seq;
  clearTimeout(timer);
  if (props.offline) {
    loading.value = false;
    model.value = {};
    return;
  }
  loading.value = true;
  try {
    const res = await request(
      'plm?' +
        new URLSearchParams({
          section: tab.value,
          page: String(page.value),
          q: q.value,
          ...filter.value,
        }),
    );
    if (id === seq) {
      model.value = res;
      error.value = '';
    }
  } catch (e: any) {
    if (id === seq) {
      error.value = e.message;
      model.value = {};
    }
  } finally {
    if (id === seq) loading.value = false;
  }
}
function go(k: string, search = '', r?: Row) {
  tab.value = k;
  q.value = search;
  page.value = 0;
  filter.value = r ? { product: r.product, version: String(r.version) } : {};
  model.value = {};
  read();
}
watch(
  q,
  () => {
    seq++;
    clearTimeout(timer);
    page.value = 0;
    loading.value = true;
    timer = window.setTimeout(read, 220);
  },
  { flush: 'sync' },
);
watch(() => props.offline, read, { immediate: true });
onBeforeUnmount(() => {
  seq++;
  clearTimeout(timer);
});
function open(k: string, t: Row = {}) {
  if (!loading.value && may(k)) {
    op.value = k;
    row.value = t;
  }
}
function saved(res: Row, f: Row) {
  const k = op.value;
  op.value = '';
  emit('toast', actions[k] + '成功 · ' + (res.status || 'V' + res.version));
  if (k === 'plmFacts') go('materials', f.material);
  else if (k === 'plmRelease' || k === 'plmRetire') go('current', f.product);
  else if (['已撤回', '已驳回'].includes(res.status)) go('versions', f.product);
  else go('designs', f.product);
  emit('reload');
}
const money = (v: number | null) =>
  v == null ? '待补价' : '¥' + Number(v.toFixed(4));
const nutrient = (n: Row) =>
  '能量 ' +
  n.energy +
  ' kJ · 蛋白质 ' +
  n.protein +
  ' g · 脂肪 ' +
  n.fat +
  ' g · 碳水化合物 ' +
  n.carbs +
  ' g · 钠 ' +
  n.sodium +
  ' mg';
const actionFor: Row = {
  待审批: 'plmReview',
  待转产: 'plmRelease',
  生效: 'plmRetire',
  试制通过: 'plmSubmit',
};
function choices(t: Row) {
  if (tab.value === 'versions') return [];
  return [
    actionFor[t.status],
    ...(['研发中', '试制通过', '试制失败'].includes(t.status)
      ? ['plmTrial']
      : []),
    ...(tab.value === 'designs' ? ['plmWithdraw'] : []),
  ].filter((k) => may(k));
}
</script>
<template>
  <section class="fin development">
    <div class="spreadline">
      <div>
        <h1>配方研发</h1>
        <p>从每箱用料到试制、审批和转产。生效后的配方用于新开工批次。</p>
      </div>
      <div class="inlineops">
        <button class="btn" @click="read" :disabled="loading || offline">
          <RefreshCw :size="15" />刷新
        </button>
        <button
          class="primary"
          v-if="may('plmCreate')"
          :disabled="loading"
          @click="open('plmCreate')"
        >
          <Plus :size="16" />新建配方
        </button>
      </div>
    </div>
    <div class="indicators">
      <button
        v-for="[key, title, k, icon, s] in stats"
        :key="key"
        @click="go(k, s)"
      >
        <component :is="icon" :size="20" /><span>{{ title }}</span
        ><b>{{ model.stats?.[key] ?? '—' }}</b>
      </button>
    </div>
    <div class="switcher">
      <button
        v-for="(title, k) in tabs"
        :key="k"
        :class="{ chosen: tab === k }"
        @click="go(String(k))"
      >
        {{ title }}
      </button>
    </div>
    <div class="spreadline">
      <label class="filterbox"
        ><Search :size="16" /><input
          v-model="q"
          type="search"
          aria-label="搜索研发记录"
          :placeholder="
            tab === 'materials'
              ? '物料编码、名称、类别、过敏原'
              : tab === 'history'
                ? '产品编码、试制批号、操作人'
                : '搜索编码或关键词'
          "
      /></label>
      <button class="link" v-if="filter.product" @click="go('history')">
        {{ filter.product }} V{{ filter.version }} · 查看全部记录</button
      ><small v-if="loading">正在读取…</small>
    </div>
    <p v-if="tab === 'materials'">
      营养数据按每 100 g
      登记。单位净重在物料档案维护，标准价从生产成本读取。包材只计成本。
    </p>
    <p v-if="tab === 'history'">
      试制批次只作研发记录，不计入正式库存或报工。出成率按试制产出与投入公斤数计算。
    </p>
    <p v-if="tab === 'batches'">
      这里显示已绑定研发版本的生产批次，工单版次和配方版本独立记录。
    </p>
    <div v-if="offline || error" class="blank warn">
      {{ offline ? '研发与审批需要联网，试制和转产请从厂内入口办理。' : error }}
    </div>
    <div v-else-if="!rows.length && !loading" class="blank">
      <template v-if="!q && tab === 'designs'"
        ><h2>暂无在研配方</h2>
        <p>
          先核对原料营养资料和标准价，再从产品档案复制配方，或新建产品。试制通过后可提交质量审批。
        </p>
        <div class="inlineops use">
          <button class="btn" @click="go('materials')">核对原料</button
          ><button class="btn" @click="go('current')">查看产品档案</button>
        </div></template
      >
      <template v-else>暂无匹配记录</template>
    </div>
    <article v-for="(t, i) in rows" :key="tab + i">
      <template v-if="tab === 'facts' || tab === 'materials'">
        <div class="spreadline">
          <h2>
            {{ t.code || t.material }} · {{ t.name || '营养资料' }}
            {{ t.version ? 'V' + t.version : '' }}
          </h2>
          <button
            v-if="tab === 'materials' && t.kind !== '包材' && may('plmFacts')"
            class="btn"
            @click="open('plmFacts', t)"
          >
            维护营养与过敏原
          </button>
        </div>
        <p v-if="t.code">
          {{ t.kind }} · {{ money(t.price) }} / {{ t.unit }}
          {{
            t.kind !== '包材'
              ? ' · 单位净重 ' + (t.kg == null ? '待补' : t.kg + ' kg')
              : ''
          }}
        </p>
        <template v-if="t.nutrients"
          ><p>{{ nutrient(t.nutrients) }}</p>
          <p>
            过敏原　<strong>{{
              t.allergens.join('、') || '已核实无已知项'
            }}</strong>
            · 依据 {{ t.evidence }}
          </p></template
        >
        <p class="warn" v-else-if="t.kind !== '包材'">营养与过敏原资料待补</p>
        <p v-if="t.at">{{ date(t.at) }} · {{ t.actor }} · {{ t.note }}</p>
        <button
          class="link"
          v-if="t.code && t.version"
          @click="go('facts', t.code)"
        >
          资料历史
        </button>
      </template>
      <template v-else-if="tab === 'history'">
        <div class="spreadline">
          <h2>{{ t.product }} · V{{ t.version }} · {{ actions[t.action] }}</h2>
          <strong>{{ t.status }}</strong>
        </div>
        <p>{{ date(t.at) }} · {{ t.actor }} · {{ t.note }}</p>
        <div class="figures" v-if="t.trial">
          <span
            >试制批号<b>{{ t.trial }}</b></span
          ><span
            >投入<b>{{ t.input_kg }} kg</b></span
          ><span
            >产出<b>{{ t.output_kg }} kg</b></span
          ><span
            >出成率<b>{{ fmt((t.output_kg / t.input_kg) * 100) }}%</b></span
          >
        </div>
        <p v-if="t.impact">
          确认时有 {{ t.impact.pending }} 张待开工、{{
            t.impact.running
          }}
          张在制工单，未交及待换货 {{ t.impact.sales }} 箱。
        </p>
      </template>
      <template v-else-if="tab === 'batches'">
        <div class="spreadline">
          <h2>{{ t.code }} · {{ t.product }} V{{ t.version }}</h2>
          <strong>{{ t.state }}</strong>
        </div>
        <p>
          {{ date(t.started) }} · {{ t.line }} 号线 · {{ t.wo }} ·
          {{ t.qty }} 箱 · 包装 {{ t.packaging }}
        </p>
        <p>
          用料 {{ t.bom.join('、') }} · 过敏原
          {{ t.allergens.join('、') || '未申报已知项' }}
        </p>
      </template>
      <template v-else>
        <div class="spreadline">
          <h2>
            {{ t.name }}
            <span class="sku"
              >{{ t.product }} {{ t.version ? '· V' + t.version : '' }}</span
            >
          </h2>
          <strong
            class="badge"
            :class="{
              amber: ['待审批', '待转产', '试制失败', '停用'].includes(
                t.status,
              ),
            }"
            >{{ t.status }}</strong
          >
        </div>
        <p v-if="t.changed?.length" class="warn">
          原料净重或过敏原声明已变化　{{
            t.changed.join('、')
          }}。请先复核标签和配方，新批次须重新转产。
        </p>
        <p v-if="t.author">
          {{ t.author }} · {{ date(t.created) }} · {{ t.reason }}
        </p>
        <template v-if="t.estimate">
          <div class="figures">
            <span
              >包装 {{ t.packaging }} · {{ t.life }} 天<b
                >{{ t.grams }} g × {{ t.packs }}</b
              ></span
            ><span
              >每箱物料成本<b>{{ money(t.estimate.materialCost) }}</b></span
            ><span
              >每箱加工费<b>{{ money(t.estimate.processing) }}</b></span
            ><span
              >每箱预计成本<b>{{ money(t.estimate.totalCost) }}</b></span
            >
          </div>
          <p>工艺　{{ t.process }}</p>
          <p class="warn" v-if="t.estimate.missing.length">
            需补齐后复制新版本　{{ t.estimate.missing.join('、') }}
          </p>
          <p v-if="t.estimate.nutrition">
            每 100 g 估算　{{ nutrient(t.estimate.nutrition) }}
          </p>
          <p>
            已登记过敏原　<strong>{{
              t.estimate.allergens.join('、') ||
              (t.estimate.nutrition ? '无已知项' : '待核实')
            }}</strong>
          </p>
          <details class="use">
            <summary>每箱用料与替代明细 · {{ t.components.length }} 项</summary>
            <div class="line" v-for="l in t.components" :key="l.material.code">
              <div>
                <b>{{ l.material.name }} · {{ l.material.code }}</b>
                <p>
                  {{ l.material.kind }} · {{ money(l.material.price) }} /
                  {{ l.material.unit }}
                  {{
                    l.material.version ? ' · 营养 V' + l.material.version : ''
                  }}
                </p>
              </div>
              <div>
                <strong>{{ l.rate }} {{ l.material.unit }}</strong>
                <p v-if="l.replaces">替代 {{ l.replaces }}</p>
              </div>
            </div>
          </details>
        </template>
        <p v-else>
          原有物料　{{ t.bom.join('、') }} · 每箱 {{ t.rules.caseKg ?? '—' }} kg
        </p>
        <div class="inlineops use">
          <button
            v-for="(k, j) in choices(t)"
            :key="k"
            :class="j === 0 && k !== 'plmRetire' ? 'primary' : 'btn'"
            :disabled="k === 'plmSubmit' && !!t.estimate.missing.length"
            @click="open(k, t)"
          >
            {{ actions[k] }}
          </button>
          <button
            v-if="may('plmCreate')"
            class="btn"
            @click="open('plmCreate', t)"
          >
            复制建版
          </button>
          <button v-if="t.version" class="link" @click="open('impact', t)">
            变更影响
          </button>
          <button v-if="t.version" class="link" @click="go('history', '', t)">
            试制与审批记录
          </button>
          <button
            v-if="tab === 'current' && t.version"
            class="link"
            @click="go('versions', t.product)"
          >
            查看版本
          </button>
        </div>
      </template>
    </article>
    <div class="inlineops" v-if="page || model.more">
      <button
        class="btn"
        :disabled="!page || loading"
        @click="
          page--;
          read();
        "
      >
        上一页</button
      >第 {{ page + 1 }} 页<button
        class="btn"
        :disabled="!model.more || loading"
        @click="
          page++;
          read();
        "
      >
        下一页
      </button>
    </div>
    <DevelopmentDialog
      v-if="op"
      :op="op"
      :row="row"
      :device="device"
      :disabled="!may(op)"
      @saved="saved"
      @close="op = ''"
    />
  </section>
</template>
<style scoped src="./desk.css"></style>
<style scoped>
.indicators {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 12px;
  margin-top: 18px;
}
.indicators button {
  display: grid;
  grid-template-columns: auto 1fr auto;
  align-items: center;
  gap: 10px;
  padding: 16px;
  border: 1px solid #dce5ec;
  background: white;
  color: #465e74;
  border-radius: 12px;
  text-align: left;
}
.indicators b {
  font-size: 22px;
  color: #183751;
}
.indicators svg {
  color: #078570;
}
.indicators button:nth-child(2) svg {
  color: #b7602a;
}
.badge,
.sku {
  font-size: 13px;
  padding: 5px 9px;
  border-radius: 6px;
}
.sku {
  color: #45627a;
  background: #eff4f9;
  display: inline-block;
}
.badge {
  background: #e3f5ef;
  color: #067465;
}
.amber {
  color: #a6541e;
  background: #fff0e3;
}
.line {
  display: flex;
  justify-content: space-between;
  border-bottom: 1px solid #e1e9ef;
  padding: 12px 0;
  gap: 10px;
}
.figures span:last-child b {
  color: #047865;
}
.blank {
  padding: 32px;
}
@media (max-width: 760px) {
  .indicators {
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 8px;
  }
  .indicators button {
    padding: 10px;
    font-size: 13px;
  }
  .blank {
    padding: 18px;
  }
  h2 {
    font-size: 16px;
  }
  .inlineops {
    gap: 8px;
  }
}
</style>
