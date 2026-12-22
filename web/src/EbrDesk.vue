<script setup lang="ts">
import { ref, computed, watch, onMounted, onUnmounted } from 'vue';
import {
  FileStack,
  ChevronRight,
  ArrowLeft,
  RefreshCw,
  Search,
  FileDown,
  ShieldCheck,
  CheckCircle2,
  AlertCircle,
  ClipboardList,
  History,
  Thermometer,
} from 'lucide-vue-next';
import { request, authorizedExport, date, type Row } from './api';
import { sections, rowsOf, format, archivePdf } from './ebrPdf';
const props = defineProps<{
  session: Row;
  onsite: boolean;
  offline: boolean;
  shortcut?: Row;
}>();
const emit = defineEmits(['toast', 'trace']);
const q = ref(''),
  line = ref(0),
  phase = ref(''),
  cursors = ref<string[]>([]),
  records = ref<Row[]>([]),
  lines = ref<Row[]>([]);
const info = ref<Row>(),
  latest = computed<Row>(
    () => info.value?.versions[0] || { state: '未提交', step: 0, version: 0 },
  );
const live = ref<Row>({}),
  snap = ref<Row>(),
  can = ref<Row>({});
const current = computed(() => snap.value || live.value);
const pending = computed(() =>
  ['待质审', '待终审'].includes(latest.value.state),
);
const changed = computed(
  () => !!snap.value && snap.value.digest !== live.value.digest,
);
const own = computed(() =>
  [snap.value?.author, snap.value?.reviewer].includes(props.session.user),
);
const reviewing = computed(
  () =>
    pending.value &&
    snap.value?.version === latest.value.version &&
    !own.value &&
    (latest.value.step === 1 ? can.value.review : can.value.archive),
);
const submittable = computed(
  () =>
    !snap.value &&
    can.value.submit &&
    !pending.value &&
    (latest.value.state !== '已归档' ||
      live.value.digest !== latest.value.digest),
);
const busy = ref(false),
  problem = ref(''),
  section = ref(sections[0]),
  page = ref(0),
  rows = ref<Row[]>([]),
  progress = ref('');
const note = ref(''),
  observing = ref(false),
  point = ref(''),
  temperature = ref<number>(),
  humidity = ref<number>(),
  observed = ref('');
const version = computed(() => snap.value?.version || 0);
const total = computed(() => current.value.counts?.[section.value] || 0);
const onsite = computed(() => props.onsite && !props.offline);
let active = true,
  retry: Row | undefined;
async function task(job: () => Promise<void>) {
  if (busy.value || props.offline) return;
  busy.value = true;
  problem.value = '';
  try {
    await job();
  } catch (e: any) {
    problem.value = e.message;
  } finally {
    busy.value = false;
    progress.value = '';
  }
}
async function list(reset = false) {
  if (reset) cursors.value = [];
  const args = new URLSearchParams({
    q: q.value.trim(),
    line: String(line.value),
    phase: phase.value,
    before: cursors.value.at(-1) || '',
  });
  const r = await request('ebr?' + args);
  info.value = undefined;
  records.value = r.items;
  lines.value = r.lines;
}
async function browse(s: string, n = 0) {
  section.value = s;
  page.value = n;
  rows.value = [];
  if (total.value)
    rows.value = await rowsOf(info.value!.code, version.value, s, n);
}
async function detail(batch: string, v = 0, focus = false) {
  const result = await request(
    'ebr?' + new URLSearchParams({ batch, version: String(v) }),
  );
  if (focus && result.info.versions.length)
    return await detail(batch, result.info.versions[0].version);
  info.value = result.info;
  live.value = result.live;
  snap.value = result.snapshot;
  can.value = result.permissions;
  note.value = '';
  observing.value = false;
  retry = undefined;
  await browse(sections[0]);
}
function init() {
  task(async () => {
    if (props.shortcut?.batch)
      await detail(props.shortcut.batch, 0, props.shortcut.review);
    else await list(true);
  });
}
function resetObservation() {
  observing.value = !observing.value;
  note.value = '';
  point.value = '';
  observed.value = '';
  temperature.value = humidity.value = undefined;
}
async function apply(action: string) {
  const batch = info.value!.code;
  const payload = {
    action,
    batch,
    version: latest.value.version,
    step: latest.value.step,
    digest: current.value.digest,
    note: note.value.trim(),
    ...(action === 'observe'
      ? {
          point: point.value.trim(),
          temperature: temperature.value,
          humidity: humidity.value,
          observed: observed.value
            ? new Date(observed.value).toISOString()
            : null,
        }
      : {}),
  };
  const key = JSON.stringify(payload);
  if (retry?.key !== key) retry = { key, id: crypto.randomUUID() };
  const res = await request('ebr', { ...payload, id: retry!.id });
  emit('toast', '批记录 · ' + res.state);
  await detail(batch, res.state === '退回' ? 0 : res.version);
}
async function download() {
  const result = await authorizedExport('ebr/export', {
    batch: info.value!.code,
    version: version.value,
  });
  if (!result?.snapshot) {
    if (result?.approval && !result.ask) emit('toast', result.approval);
    return;
  }
  await archivePdf(
    props.session.factoryName || '禾谷 MES',
    result.snapshot,
    result.watermark,
    (s) => (progress.value = s),
    () => active && onsite.value,
  );
}
function move(forward: boolean) {
  if (forward) cursors.value.push(records.value[19].code);
  else cursors.value.pop();
  return list();
}
function refresh() {
  return info.value ? detail(info.value.code, version.value) : list();
}
onMounted(init);
watch(
  () => props.offline,
  (v) => {
    if (!v) init();
  },
);
onUnmounted(() => (active = false));
</script>
<template>
  <div class="ebr">
    <div v-if="offline" class="alert">电子批记录需联网查阅，请先恢复连接。</div>
    <template v-else>
      <div class="spread59">
        <div class="inline59">
          <FileStack :size="25" />
          <div>
            <h2>{{ info ? info.code : '电子批生产记录' }}</h2>
            <small>{{
              info
                ? info.wo + '　·　' + info.line + ' 号线　·　' + info.name
                : '按生产批次查看物料来源、现场执行、质量凭据与发货流向'
            }}</small>
          </div>
        </div>
        <div class="inline59">
          <button
            class="btn"
            v-if="info"
            :disabled="busy"
            @click="task(() => list())"
          >
            <ArrowLeft :size="15" />批次列表
          </button>
          <button class="btn" :disabled="busy" @click="task(refresh)">
            <RefreshCw :size="15" />刷新
          </button>
        </div>
      </div>
      <div class="alert" role="alert" v-if="problem">{{ problem }}</div>
      <div class="notice59" v-if="busy">{{ progress || '正在核对记录…' }}</div>
      <template v-if="!info">
        <section class="paper">
          <form class="inline59" @submit.prevent="task(() => list(true))">
            <input
              class="query59"
              v-model="q"
              maxlength="100"
              placeholder="批次、工单、产品、完整原料批号或发货单"
            />
            <select aria-label="筛选产线" v-model="line">
              <option :value="0">全部产线</option>
              <option v-for="l in lines" :key="l.id" :value="l.id">
                {{ l.name }}
              </option>
            </select>
            <select aria-label="记录状态" v-model="phase">
              <option value="">全部状态</option>
              <option
                v-for="s in ['未提交', '待质审', '待终审', '退回', '已归档']"
                :key="s"
              >
                {{ s }}
              </option>
            </select>
            <button class="primary" :disabled="busy">
              <Search :size="16" />查询
            </button>
          </form>
          <div class="batchHead">
            <span>批次 / 工单</span><span>产品 / 产线</span><span>开批时间</span
            ><span>产量 / 批状态</span><span>最新批记录</span>
          </div>
          <button
            class="batchRow"
            v-for="b in records.slice(0, 20)"
            :key="b.code"
            :disabled="busy"
            @click="task(() => detail(b.code))"
          >
            <div>
              <strong>{{ b.code }}</strong
              ><small>{{ b.wo }}</small>
            </div>
            <div>
              {{ b.name }}<small>{{ b.product }} · {{ b.line }} 号线</small>
            </div>
            <div>{{ date(b.started) }}</div>
            <div>
              {{ b.qty }}<small>{{ b.state }}</small>
            </div>
            <div>
              <span
                class="badge"
                :class="{
                  ok: b.phase === '已归档',
                  attention: b.phase.startsWith('待'),
                }"
                >{{ b.phase }}</span
              ><small v-if="b.version">V{{ b.version }}</small>
            </div>
            <ChevronRight :size="16" />
          </button>
          <p v-if="!busy && !records.length">未找到匹配的批次。</p>
          <div class="spread59 foot">
            <small>每页 20 批 · 按批号倒序</small>
            <div class="inline59">
              <button
                v-if="cursors.length"
                class="btn"
                :disabled="busy"
                @click="task(() => move(false))"
              >
                上一页</button
              ><button
                class="btn"
                v-if="records.length > 20"
                :disabled="busy"
                @click="task(() => move(true))"
              >
                下一页
              </button>
            </div>
          </div>
        </section>
      </template>
      <template v-else>
        <section class="paper accent">
          <div class="spread59">
            <div class="inline59">
              <strong>{{ info.product }}　{{ info.state }}</strong
              ><span>实时产量 {{ info.qty }}　已发 {{ info.shipped }}</span
              ><button
                v-if="!session.menu || session.menu('trace')"
                class="link"
                @click="emit('trace', info.code)"
              >
                批次追溯
              </button>
            </div>
            <small
              >开批 {{ date(info.started) }}　放行
              {{ info.released ? date(info.released) : '未放行' }}</small
            >
          </div>
          <div class="spread59 tabs59">
            <div class="inline59">
              <History :size="17" />
              <button
                v-for="v in [{ version: 0 }, ...info.versions]"
                :key="v.version"
                :disabled="busy"
                :class="version === v.version ? 'primary' : 'btn'"
                @click="task(() => detail(info!.code, v.version))"
              >
                {{ v.version ? 'V' + v.version + ' · ' + v.state : '实时记录' }}
              </button>
            </div>
            <button
              class="btn"
              v-if="onsite && snap?.state === '已归档' && can.export"
              :disabled="busy"
              @click="task(download)"
            >
              <FileDown :size="16" />导出归档 PDF
            </button>
          </div>
          <div class="alert" v-if="changed">
            当前业务数据与 V{{ version }} 快照不同。{{
              snap?.state === '已归档'
                ? '原归档保留，可从实时记录提交补充版本。'
                : '请核对差异，审批中的版本须退回重编。'
            }}
          </div>
          <div
            class="alert"
            v-else-if="
              !snap &&
              latest.state === '已归档' &&
              latest.digest !== live.digest
            "
          >
            归档后有新记录，请核对并提交补充版本。
          </div>
          <div class="notice59" v-if="!snap && pending">
            V{{ latest.version }} 已提交，请切换至该版本审核。
          </div>
          <div class="notice59" v-if="snap">
            <ShieldCheck :size="17" /> V{{ version }} 快照摘要校验通过 ·
            {{ date(snap.created) }} <code>{{ snap.digest }}</code>
          </div>
          <div class="trail59" v-if="snap">
            <div v-for="r in snap.reviews" :key="r.id">
              <strong
                >{{ r.step === 1 ? '提交' : r.step === 2 ? '质审' : '终审' }} ·
                {{ r.actor }}</strong
              ><small>{{ r.state }} · {{ date(r.time) }}</small
              >{{ r.note }}
            </div>
          </div>
        </section>
        <section class="paper" v-if="!snap || reviewing">
          <div class="spread59">
            <div class="inline59">
              <AlertCircle
                v-if="live.gaps.length"
                color="#ae6d1c"
                :size="19"
              /><CheckCircle2 v-else color="#008674" :size="19" />
              <h3>实时完整性检查</h3>
              <span
                class="badge"
                :class="live.gaps.length ? 'attention' : 'ok'"
                >{{
                  live.gaps.length ? live.gaps.length + ' 项待处理' : '通过'
                }}</span
              >
            </div>
            <button
              class="btn"
              v-if="onsite && !snap && can.observe && !pending"
              :disabled="busy"
              @click="resetObservation"
            >
              <Thermometer :size="16" />{{
                observing ? '取消登记' : '登记环境'
              }}
            </button>
          </div>
          <div class="gaps">
            <span v-for="x in live.gaps" :key="x">{{ x }}</span>
          </div>
          <small v-if="!live.counts['设备与环境']"
            >未找到设备采样、停机或环境实测记录，请按现场要求核对。</small
          >
          <form
            v-if="
              onsite &&
              (observing || reviewing || (submittable && !live.gaps.length))
            "
            @submit.prevent="
              task(() =>
                apply(
                  observing
                    ? 'observe'
                    : reviewing
                      ? latest.step === 1
                        ? 'review'
                        : 'archive'
                      : 'submit',
                ),
              )
            "
          >
            <div class="inline59" v-if="observing">
              <label
                >测点<input v-model="point" maxlength="60" required
              /></label>
              <label
                >温度 ℃<input
                  type="number"
                  v-model.number="temperature"
                  min="-273.15"
                  max="9999.99"
                  step="0.01"
                  required
              /></label>
              <label
                >湿度 %RH<input
                  type="number"
                  min="0"
                  max="100"
                  step="0.01"
                  v-model.number="humidity"
                  required
              /></label>
              <label
                >实测时间（本机时区）<input
                  type="datetime-local"
                  step="1"
                  v-model="observed"
                  :required="!!info.closed"
              /></label>
            </div>
            <div class="inline59">
              <input
                class="query59"
                required
                maxlength="300"
                v-model="note"
                :placeholder="
                  observing
                    ? '测量说明'
                    : reviewing
                      ? '审核意见或退回原因'
                      : '编制说明或补充原因'
                "
              />
              <button
                class="primary"
                :disabled="
                  busy ||
                  !note.trim() ||
                  (reviewing && (changed || live.gaps.length > 0))
                "
              >
                {{
                  observing
                    ? '保存实测'
                    : reviewing
                      ? latest.step === 1
                        ? '质审通过'
                        : '终审归档'
                      : '提交质审'
                }}
              </button>
              <button
                class="btn"
                type="button"
                v-if="reviewing"
                :disabled="busy || !note.trim()"
                @click="task(() => apply('reject'))"
              >
                退回重编
              </button>
            </div>
          </form>
        </section>
        <div class="layout59">
          <section class="paper parts">
            <h3><ClipboardList :size="17" /> 记录目录</h3>
            <button
              v-for="s in sections"
              :key="s"
              :disabled="busy"
              :class="{ selected59: s === section }"
              @click="task(() => browse(s))"
            >
              {{ s }} <b>{{ current.counts[s] || 0 }}</b>
            </button>
          </section>
          <section class="paper detail59">
            <div class="spread59">
              <h3>{{ section }}</h3>
              <small
                >{{ version ? 'V' + version + ' 固定快照' : '实时数据' }} ·
                {{ total }} 条</small
              >
            </div>
            <small v-if="section === '设备与环境'"
              >设备按产线及生产时段关联，环境实测按批次登记。</small
            >
            <p v-if="!total && !busy">本批次未收录该类记录。</p>
            <article v-for="(row, k) in rows" :key="k">
              <div class="grid59">
                <div
                  v-for="(value, key) in row"
                  :key="key"
                  :class="{ wide59: format(value).length > 53 }"
                >
                  <small>{{ key }}</small
                  ><span>{{ format(value, String(key)) }}</span>
                </div>
              </div>
            </article>
            <div class="inline59" v-if="total > 100">
              <button
                type="button"
                class="btn"
                :disabled="busy || page === 0"
                @click="task(() => browse(section, page - 1))"
              >
                前一页
              </button>
              {{ page + 1 }} / {{ Math.ceil(total / 100) }}
              <button
                type="button"
                class="btn"
                :disabled="busy || (page + 1) * 100 >= total"
                @click="task(() => browse(section, page + 1))"
              >
                后一页
              </button>
            </div>
          </section>
        </div>
      </template></template
    >
  </div>
</template>
<style scoped>
.ebr {
  display: grid;
  gap: 15px;
  grid-template-columns: minmax(0, 1fr);
  color: #19364c;
  font-size: 14px;
  overflow-wrap: anywhere;
}
.spread59,
.inline59,
.ebr h3,
.ebr .btn,
.ebr .primary,
.gaps {
  display: flex;
  align-items: center;
  gap: 10px;
}
.spread59,
.inline59,
.gaps {
  flex-wrap: wrap;
}
.spread59 {
  justify-content: space-between;
}
.ebr h2,
.ebr h3 {
  margin: 0;
  font-size: 20px;
}
.ebr h3 {
  font-size: 16px;
}
.ebr small {
  font-size: 13px;
  color: #688096;
  display: block;
  margin: 4px 0;
}
.paper {
  background: #fff;
  box-shadow: 0 3px 12px #15374c04;
  border-radius: 14px;
  border: 1px solid #dce5ea;
  padding: 20px;
  min-width: 0;
}
.accent {
  border-top: 3px solid #10947d;
}
.query59 {
  flex: 1;
  min-width: min(220px, 100%);
}
.ebr select,
.ebr input {
  max-width: 100%;
}
.ebr select {
  width: auto;
}
.batchRow,
.batchHead {
  display: grid;
  grid-template-columns: 1.4fr 1.5fr 1fr 1fr 1fr 20px;
  align-items: center;
  gap: 10px;
  text-align: left;
  width: 100%;
  padding: 15px 12px;
  background: white;
  color: #28455a;
  border: none;
  border-bottom: 1px solid #ecf0f3;
}
.batchHead {
  background: #f3f7fa;
  font-size: 13px;
  color: #617589;
  margin-top: 20px;
}
.batchRow:hover {
  background: #f0faf8;
}
.batchRow strong {
  color: #047664;
}
.badge {
  background: #eff3f6;
  border-radius: 6px;
  padding: 5px 9px;
  display: inline-block;
  font-size: 13px;
}
.ok,
.notice59,
.parts .selected59 {
  background: #e8f7f3;
  color: #067863;
}
.attention,
.gaps span,
.alert {
  background: #fff2df;
  color: #99510e;
}
.gaps span {
  padding: 6px 10px;
  border-radius: 6px;
  font-size: 13px;
}
.tabs59,
.foot,
.gaps,
.trail59,
.alert,
.notice59,
.paper form:not(:first-child),
.paper form > div + div {
  margin-top: 14px;
}
.notice59,
.alert {
  padding: 12px 15px;
  border-radius: 9px;
  line-height: 1.6;
}
.notice59 code {
  display: block;
  font-size: 12px;
}
.trail59 {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(210px, 1fr));
  gap: 14px;
}
.trail59 > div {
  padding-left: 12px;
  border-left: 3px solid #9cd5c8;
}
.layout59 {
  display: grid;
  grid-template-columns: 195px minmax(0, 1fr);
  gap: 14px;
  align-items: start;
}
.parts {
  display: grid;
  gap: 3px;
  padding: 12px;
}
.parts h3 {
  padding: 8px 10px;
}
.parts button {
  color: #465d73;
  display: flex;
  justify-content: space-between;
  padding: 11px 10px;
  background: none;
  border: none;
  border-radius: 7px;
}
.parts button:hover {
  background: #eff7f6;
}
.parts b {
  font-size: 13px;
}
.detail59 article {
  padding: 15px 0;
  border-top: 1px solid #e3edf2;
  margin-top: 12px;
}
.grid59 {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(165px, 100%), 1fr));
  gap: 12px;
  line-height: 1.45;
}
.grid59 .wide59 {
  grid-column: 1/-1;
  white-space: pre-wrap;
}
@media (max-width: 800px) {
  .paper {
    padding: 14px;
  }
  .layout59 {
    grid-template-columns: minmax(0, 1fr);
  }
  .parts {
    grid-template-columns: 1fr 1fr;
  }
  .parts h3 {
    grid-column: 1/-1;
  }
  .batchRow {
    grid-template-columns: 1fr 1fr;
    padding: 14px 3px;
  }
  .batchHead,
  .batchRow svg {
    display: none;
  }
  .batchRow > div:last-of-type {
    grid-column: 1/-1;
    display: flex;
    gap: 8px;
  }
  .ebr label {
    width: 100%;
  }
  .ebr input {
    min-width: 0;
  }
  .ebr .query59 {
    min-width: 100%;
  }
  .grid59 {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}
</style>
