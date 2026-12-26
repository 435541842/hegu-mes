<script setup lang="ts">
import { computed, ref, watch, onUnmounted } from 'vue';
import { Check, History, RefreshCw } from 'lucide-vue-next';
import { request, date, type Row } from './api';
import { download } from './excel';
const props = defineProps<{ session: Row; offline: boolean }>();
const data = ref<Row>(),
  board = computed(() => data.value?.board);
const draft = ref<Row>({}),
  note = ref(''),
  message = ref(''),
  error = ref(''),
  busy = ref(false);
const history = ref<Row[]>([]),
  more = ref(false),
  restore = ref<Row>();
const published = computed(() => board.value?.published);
const latest = computed(() => board.value?.latest);
const pending = computed(() => ['保存', '恢复'].includes(latest.value?.action));
const own = computed(() => latest.value?.actor === props.session.user);
const selected = computed(() =>
  data.value?.templates.find((i: Row) => i.code === draft.value.code),
);
const plan = computed(() => {
  if (pending.value) return latest.value.snapshot;
  const t = selected.value;
  if (!t) return;
  const v = data.value!.variants.find(
    (r: Row) => r.code === t.code && r.mode === draft.value.mode,
  );
  return {
    ...v,
    template: t,
    unit: draft.value.unit,
    modules: [...v.modules, ...draft.value.options],
  };
});
const locked = computed(() => busy.value || props.offline);
const valid = computed(() => !locked.value && note.value.trim().length >= 4);
let op = '',
  body = '',
  controller: AbortController | undefined;
function select(t: Row) {
  if (t.code !== draft.value.code)
    draft.value = {
      code: t.code,
      mode: draft.value.mode,
      unit: t.units[0],
      options: [],
    };
}
async function load(older = false) {
  controller?.abort();
  const current = new AbortController();
  controller = current;
  busy.value = true;
  error.value = '';
  if (!older) {
    restore.value = undefined;
    note.value = '';
    data.value = undefined;
  }
  try {
    const result = await request(
      'industry' + (older ? '?before=' + history.value.at(-1)!.revision : ''),
      undefined,
      undefined,
      current.signal,
    );
    if (current.signal.aborted) return;
    if (older) {
      if (result.board.latest?.revision !== latest.value?.revision)
        throw new Error('配置已有更新，请刷新后查看');
      history.value.push(...result.board.history);
    } else {
      data.value = result;
      history.value = [...result.board.history];
      const profile = pending.value
        ? latest.value.profile
        : published.value?.profile || result.defaults;
      draft.value = { ...profile, options: [...profile.options] };
    }
    more.value = result.board.more;
  } catch (e) {
    if (!current.signal.aborted) error.value = (e as Error).message;
  } finally {
    if (!current.signal.aborted) busy.value = false;
  }
}
async function save(action: string) {
  if (!valid.value) return;
  const input = {
    factory: board.value!.factory,
    revision: latest.value?.revision || 0,
    note: note.value.trim(),
    action,
    profile: action === '保存' ? draft.value : undefined,
    source: action === '恢复' ? restore.value!.revision : 0,
  };
  const payload = JSON.stringify(input);
  if (body !== payload) {
    op = crypto.randomUUID();
    body = payload;
  }
  busy.value = true;
  error.value = message.value = '';
  try {
    const res = await request('industry', { ...input, id: op });
    message.value = '已记录「' + action + '」 · 版本 ' + res.revision;
    if (!props.offline) await load();
  } catch (e) {
    error.value = (e as Error).message;
  } finally {
    busy.value = false;
  }
}
function recover(row: Row) {
  restore.value = row;
  document.querySelector('.industry .actions')?.scrollIntoView({block:'center'});
  note.value = '';
}
function exportHistory() {
  download('行业配置-' + board.value!.factory, [
    [
      '工厂',
      board.value!.factory,
      data.value!.demo ? '演练' : '正式',
      '默认生产规则',
      data.value!.production.name,
    ],
    [
      '已加载版本',
      '操作',
      '操作人',
      '操作时间',
      '目标行业',
      '生产模式',
      '计划单位',
      '模块',
      '待建设',
      '说明',
      '恢复来源',
      '系统版本',
    ],
    ...history.value.map((h) => [
      h.revision,
      h.action,
      h.actor,
      h.created,
      h.snapshot.template.name,
      h.profile.mode,
      h.profile.unit,
      h.snapshot.modules.join('、'),
      h.snapshot.pending.join('、'),
      h.note,
      h.action === '恢复' ? h.source_revision : '',
      h.release,
    ]),
  ]);
}
watch(
  () => props.offline,
  (offline) => {
    if (offline) {
      controller?.abort();
      data.value = undefined;
      busy.value = false;
      message.value = '';
    } else load();
  },
  { immediate: true },
);
onUnmounted(() => controller?.abort());
</script>
<template>
  <section class="industry card" aria-label="行业配置中心">
    <div class="row">
      <div>
        <h2>行业配置中心</h2>
        <small v-if="board"
          >{{ board.name }} · {{ board.factory }} ·
          {{ data!.demo ? '演练' : '正式' }} · v{{ data!.release }}</small
        >
      </div>
      <button
        class="btn"
        @click="
          message = '';
          load();
        "
        :disabled="locked"
      >
        <RefreshCw :size="15" /> 刷新配置
      </button>
    </div>
    <p v-if="offline">离线时无法核对工厂配置。联网后将重新读取。</p>
    <p v-if="error" class="error" role="alert">{{ error }}</p>
    <p v-if="message" role="status">{{ message }}</p>
    <p v-if="busy">正在核对本厂配置…</p>
    <template v-if="board && data">
      <div class="overview">
        <div>
          <small>默认生产规则</small
          ><b>{{ data.production.name }} · {{ data.production.units[0] }}</b>
        </div>
        <div>
          <small>已发布方案</small
          ><b>{{
            published
              ? published.snapshot.template.name + ' · V' + published.revision
              : '食品制造 · 默认'
          }}</b>
          <span v-if="published"
            >{{ published.profile.mode }} · {{ published.profile.unit }}</span
          >
        </div>
        <div>
          <small>在产工单 / 待放行批次 / 未结离线授权</small
          ><b>{{ board.running }} / {{ board.waiting }} / {{ board.grants }}</b>
        </div>
      </div>
      <p class="notice">
        此处发布本厂配置预览。正式生产请在「工艺路线 → 路线管理」按产线和产品单独审批。未启用的组合默认按食品规则执行。
      </p>
      <div class="row">
        <h3>
          {{ pending ? '待复核方案 · V' + latest.revision : '选择目标行业' }}
        </h3>
        <button
          v-if="!pending && published"
          class="link"
          :disabled="locked"
          @click="recover({ revision: 0 })"
        >
          恢复默认方案
        </button>
      </div>
      <fieldset :disabled="locked || pending || !!restore">
        <div class="templates">
          <button
            v-for="t in data.templates"
            :key="t.code"
            type="button"
            :aria-pressed="draft.code === t.code"
            @click="select(t)"
          >
            <b
              >{{ t.name }} <Check v-if="draft.code === t.code" :size="17"
            /></b>
            <small
              >{{
                t.code === data.production.code ? '默认生产模板' : '按线审批启用'
              }}
              · {{ t.units.join(' / ') }}</small
            >
          </button>
        </div>
        <div class="choices">
          <label
            >生产模式<select v-model="draft.mode">
              <option v-for="m in data.modes">{{ m }}</option>
            </select></label
          >
          <label
            >计划报工单位<select v-model="draft.unit">
              <option v-for="u in selected.units">{{ u }}</option>
            </select></label
          >
          <div>
            <small>选配模块</small>
            <div class="options">
              <label v-for="o in selected.optional"
                ><input type="checkbox" :value="o" v-model="draft.options" />{{
                  o
                }}</label
              >
            </div>
          </div>
        </div>
      </fieldset>
      <div class="details" v-if="plan">
        <div><b>工艺预览</b>{{ plan.template.steps.join(' → ') }}</div>
        <div><b>质量检查</b>{{ plan.template.checks.join(' · ') }}</div>
        <div><b>目标模块</b>{{ plan.modules.join(' · ') }}</div>
        <div v-if="plan.pending.length" class="gap">
          <b>待建设</b>{{ plan.pending.join(' · ') }}
        </div>
      </div>
      <div v-if="pending" class="notice">
        由 {{ latest.actor }} 于 {{ date(latest.created) }} 提交{{
          latest.action === '恢复'
            ? '，恢复来源 V' + latest.source_revision
            : ''
        }}。{{ latest.note }}
        <div v-if="own">请另一名管理员登录并复核，提交人可撤销。</div>
      </div>
      <div v-if="restore" class="notice">
        即将提交恢复申请 ·
        {{
          restore.revision
            ? 'V' +
              restore.revision +
              ' ' +
              restore.snapshot.template.name +
              ' / ' +
              restore.profile.mode +
              ' / ' +
              restore.profile.unit
            : '默认食品制造方案'
        }}。须由另一名管理员复核。
        <button class="link" :disabled="locked" @click="restore = undefined">
          取消恢复
        </button>
      </div>
      <div class="actions">
        <label
          >变更或复核说明<input
            v-model="note"
            placeholder="请填写 4 至 300 字说明"
            maxlength="300"
            :disabled="locked"
        /></label>
        <button
          v-if="!pending"
          class="primary"
          :disabled="!valid"
          @click="save(restore ? '恢复' : '保存')"
        >
          {{ restore ? '提交恢复' : '提交方案' }}
        </button>
        <button
          v-else-if="own"
          class="btn"
          :disabled="!valid"
          @click="save('撤销')"
        >
          撤销提交
        </button>
        <template v-else
          ><button class="btn" :disabled="!valid" @click="save('退回')">
            退回
          </button>
          <button class="primary" :disabled="!valid" @click="save('发布')">
            复核并发布方案
          </button></template
        >
      </div>
      <div class="row">
        <h3><History :size="16" /> 配置历史</h3>
        <button
          class="btn"
          :disabled="locked || !history.length"
          @click="exportHistory"
        >
          导出已加载记录
        </button>
      </div>
      <small v-if="!history.length">暂无操作记录，使用默认食品模板。</small>
      <article v-for="h in history" :key="h.revision">
        <div class="row">
          <b
            >V{{ h.revision }} · {{ h.action }} ·
            {{ h.snapshot.template.name }} / {{ h.profile.mode }} /
            {{ h.profile.unit }}</b
          >
          <button
            v-if="
              h.action === '发布' &&
              h.revision !== published?.revision &&
              !pending
            "
            class="link"
            :disabled="locked"
            @click="recover(h)"
          >
            恢复 V{{ h.revision }}
          </button>
        </div>
        <small>{{ h.actor }} · {{ date(h.created) }} · {{ h.note }}</small>
        <details>
          <summary>查看配置快照</summary>
          {{ h.snapshot.template.steps.join(' → ') }}<br />{{
            h.snapshot.modules.join(' · ')
          }}<br />{{ h.snapshot.template.checks.join(' · ') }}<br />{{
            h.snapshot.pending.join(' · ')
          }}
        </details>
      </article>
      <button v-if="more" class="btn" :disabled="locked" @click="load(true)">
        加载更早记录
      </button>
    </template>
  </section>
</template>
<style scoped>
.industry.card {
  padding: clamp(12px, 2vw, 24px);
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 16px;
  min-width: 0;
  color: #304a61;
  font-size: 14px;
  overflow-wrap: anywhere;
}
.row,
.actions,
.options {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  flex-wrap: wrap;
}
h2,
h3 {
  margin: 0;
  color: #19384c;
}
small {
  color: #60778b;
  line-height: 1.7;
}
.overview,
.templates,
.choices {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 12px;
}
.overview {
  padding: 18px;
  border-radius: 12px;
  background: #12374a;
  color: white;
  grid-template-columns: 1fr 1fr 1.4fr;
}
.overview small {
  color: #b8d5de;
}
.overview b {
  display: block;
  margin-top: 5px;
  font-size: 18px;
}
.overview span {
  font-size: 12px;
  color: #d4e5eb;
}
fieldset {
  border: none;
  min-width: 0;
  padding: 0;
  margin: 0;
}
.templates button:disabled {
  opacity: 1;
  cursor: default;
}
.templates button {
  display: block;
  height: auto;
  white-space: normal;
  padding: 16px;
  border-radius: 12px;
  text-align: left;
  background: white;
  border: 1px solid #d4dfe7;
  color: #24475c;
}
.templates b {
  display: flex;
  justify-content: space-between;
  font-size: 16px;
  margin-bottom: 6px;
}
.templates button[aria-pressed='true'] {
  background: #ebf9f4;
  border-color: #108972;
  color: #087564;
}
.choices {
  margin-top: 18px;
  grid-template-columns: 1fr 1fr 2fr;
}
label,
select,
.actions input {
  display: block;
  min-width: 0;
  width: 100%;
}
select,
.actions input {
  margin-top: 6px;
}
.options {
  justify-content: start;
  margin-top: 8px;
}
.options label {
  display: flex;
  align-items: center;
  gap: 6px;
  width: auto;
}
.options input {
  width: 16px;
  height: 16px;
}
.notice,
.details {
  border-radius: 10px;
  padding: 14px;
  background: #f1f6fb;
  margin: 0;
  line-height: 1.8;
}
.details > div {
  display: grid;
  grid-template-columns: 80px 1fr;
}
.gap {
  color: #986018;
}
.actions {
  align-items: end;
}
.actions label {
  flex: 1 1 250px;
}
article {
  border-top: 1px solid #e0e9f0;
  padding-top: 10px;
}
summary {
  cursor: pointer;
  color: #097f70;
  margin-top: 6px;
}
.error {
  color: #a63120;
}
@media (max-width: 780px) {
  .overview,
  .templates,
  .choices {
    grid-template-columns: 1fr;
  }
  .details > div {
    display: block;
  }
  .details b {
    display: block;
  }
}
</style>
