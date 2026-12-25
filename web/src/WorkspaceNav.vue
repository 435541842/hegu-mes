<script setup lang="ts">
import { computed, ref, watch, nextTick, onMounted, onUnmounted } from 'vue';
import {
  Search,
  ChevronDown,
  Star,
  PanelLeftClose,
  PanelLeftOpen,
  ArrowLeft,
  ArrowRight,
  X,
  Check,
  Settings2,
} from 'lucide-vue-next';
import { request, ApiError, type Row } from './api';

const keyboardHint = /Mac|iPhone|iPad/.test(navigator.platform)
  ? '⌘ K'
  : 'Ctrl K';
const p = defineProps<{
  menus: Row[];
  page: string;
  session: Row;
  onsite: boolean;
  offline: boolean;
  managed: boolean;
  alerts: number;
  workflows: number;
}>();
const emit = defineEmits(['go', 'settings', 'toast']);
const mobile = defineModel<boolean>('mobile', { required: true });
const density = defineModel<string>('density', { required: true });
const narrow = defineModel<boolean>('narrow', { required: true });
const groups = [
  ['工作台', 'home pda group workflow decisions overview'],
  [
    '生产执行',
    'planning aps orders feed reports daily shifts screen command andon process sop incidents',
  ],
  ['仓储物流', 'stock wms ship print ledger'],
  ['质量与追溯', 'qc qms qstandards qanalysis trace ebr recalls'],
  ['采购与供应', 'purchase sourcing incoming supplier finance'],
  ['销售与经营', 'sales delivery receivables profit costing'],
  ['设备与能源', 'equipment oee spares telemetry energy'],
  ['研发与人力', 'plm hr performance payroll'],
  [
    '设置与集成',
    'base config logs security mdm extensions automation erp management transfers business scanner',
  ],
] as const;
const editing = ref(false);
const query = ref(''),
  search = ref<HTMLInputElement>(),
  dialog = ref<HTMLDialogElement>();
const matchesIndustry = computed(() => p.session.roleKey === 'admin' &&
  !!query.value.trim() && '行业配置中心'.includes(query.value.trim()));
const matchesLaunch = computed(
  () =>
    p.session.roleKey === 'admin' &&
    !!query.value.trim() &&
    '上线验收 采购联查'.includes(query.value.trim()),
);
const actorKey = computed(() =>
  JSON.stringify([p.session.factoryCode, p.session.user, p.session.simulation]),
);
const cacheKey = computed(() => 'workspace41:' + actorKey.value);
const favorites = ref<string[]>([]),
  draft = ref<string[]>([]),
  draftDensity = ref('standard'),
  revision = ref(0);
const openGroups = ref<string[]>([]),
  loaded = ref(false),
  saving = ref(false),
  conflict = ref(false),
  message = ref(''),
  filter = ref('');
const byKey = computed(() => new Map(p.menus.map((m) => [m.k, m])));
const pins = computed(() => favorites.value.filter((k) => byKey.value.has(k)));
const filtered = computed(() =>
  p.menus.filter(
    (m) =>
      m.name.toLowerCase().includes(query.value.trim().toLowerCase()) ||
      ((matchesLaunch.value || matchesIndustry.value) && m.k === 'config'),
  ),
);
const sections = computed(() => {
  const keys = new Set(filtered.value.map((m) => m.k));
  const result = [['常用功能', pins.value.join(' ')], ...groups]
    .map(([label, ids], i) => ({
      label,
      items: ids
        .split(' ')
        .filter((k) => keys.has(k) && (!i || !pins.value.includes(k)))
        .map((k) => byKey.value.get(k)!),
    }))
    .filter((g) => g.items.length);
  return result;
});
const selected = computed(() =>
  p.managed
    ? p.page
    : (
        {
          planning: 'orders',
          scanner: 'feed',
          business: 'base',
          recalls: 'qc',
          daily: 'home',
          screen: 'home',
          shifts: 'home',
          management: 'home',
          incidents: 'home',
          transfers: 'home',
          supplier: 'stock',
          ledger: 'stock',
        } as Row
      )[p.page] || p.page,
);
function toggle(label: string) {
  if (query.value || (narrow.value && !mobile.value)) return;
  openGroups.value = openGroups.value.includes(label)
    ? openGroups.value.filter((k) => k !== label)
    : [...openGroups.value, label];
}
function go(k: string) {
  const settings = matchesIndustry.value ? 'industry' : matchesLaunch.value ? 'launch' : '';
  query.value = '';
  if (k === 'config' && settings) emit('settings', settings);
  emit('go', k);
}
function resetDraft() {
  draft.value = [...pins.value];
  draftDensity.value = density.value;
  filter.value = '';
  conflict.value = false;
}
function apply(data: Row) {
  if (!Array.isArray(data?.pins) || !Number.isInteger(data.revision)) return;
  revision.value = data.revision;
  density.value = data.density === 'compact' ? 'compact' : 'standard';
  favorites.value = [
    ...new Set<string>(data.pins.filter((k: unknown) => typeof k === 'string')),
  ].slice(0, 8);
}
let generation = 0;
async function load() {
  const id = ++generation;
  if (p.offline) return;
  try {
    const data = await request('preferences');
    if (id !== generation) return;
    apply(data);
    try {
      localStorage.setItem(cacheKey.value, JSON.stringify(data));
    } catch {}
    loaded.value = true;
    message.value = '';
    if (dialog.value?.open) resetDraft();
  } catch (e: any) {
    if (id === generation) {
      loaded.value = false;
      message.value = e.message || '加载失败，请重试';
    }
  }
}
watch(
  actorKey,
  () => {
    dialog.value?.close();
    openGroups.value = [];
    favorites.value = [];
    density.value = 'standard';
    revision.value = 0;
    loaded.value = false;
    query.value = '';
    narrow.value = false;
    try {
      apply(JSON.parse(localStorage.getItem(cacheKey.value) || 'null'));
    } catch {}
  },
  { immediate: true },
);
watch([actorKey, () => p.offline], () => void load(), { immediate: true });
watch(selected, () => {
  const group = sections.value.find((g) =>
    g.items.some((m) => m.k === selected.value),
  );
  if (group)
    openGroups.value = openGroups.value.filter((x) => x !== group.label);
});
function edit() {
  message.value = '';
  resetDraft();
  mobile.value = false;
  editing.value = true;
  nextTick(() => dialog.value?.showModal());
  if (!loaded.value) void load();
}
function choose(k: string) {
  if (draft.value.includes(k)) draft.value = draft.value.filter((x) => x !== k);
  else if (draft.value.length < 8) draft.value.push(k);
}
function move(i: number, d: number) {
  const a = draft.value;
  if (i + d >= 0 && i + d < a.length) [a[i], a[i + d]] = [a[i + d], a[i]];
}
async function save() {
  if (saving.value || p.offline || !loaded.value || conflict.value) return;
  const id = ++generation;
  saving.value = true;
  message.value = '';
  try {
    const body = {
      pins: draft.value.filter((k) => byKey.value.has(k)),
      density: draftDensity.value,
      revision: revision.value,
    };
    const result = await request('preferences', body);
    if (id !== generation) return;
    apply(result);
    try {
      localStorage.setItem(cacheKey.value, JSON.stringify(result));
    } catch {}
    dialog.value?.close();
    emit('toast', '个人工作台已保存');
  } catch (e: any) {
    if (id !== generation) return;
    conflict.value = e instanceof ApiError && e.status === 409;
    message.value = e.message || '保存失败，请重试';
  } finally {
    saving.value = false;
  }
}
function keys(e: KeyboardEvent) {
  if (
    e.defaultPrevented ||
    document.querySelector('dialog[open], .overlay, .wall')
  )
    return;
  if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase() === 'k') {
    e.preventDefault();
    narrow.value = false;
    if (matchMedia('(max-width:760px)').matches) mobile.value = true;
    nextTick(() => {
      search.value?.focus();
      search.value?.select();
    });
  } else if (e.key === 'Escape' && mobile.value) mobile.value = false;
}
onMounted(() => window.addEventListener('keydown', keys));
onUnmounted(() => {
  generation++;
  window.removeEventListener('keydown', keys);
});
defineExpose({ edit });
</script>
<template>
  <aside
    class="workspace-nav"
    aria-label="业务导航"
    :class="{ rail: narrow && !mobile }"
  >
    <div class="brand">
      <img src="/logo.svg" alt="" width="34" /><b>禾谷 <strong>MES</strong></b>
      <button
        class="fold"
        @click="narrow = !narrow"
        :aria-label="narrow ? '展开导航' : '收起导航'"
      >
        <component :is="narrow ? PanelLeftOpen : PanelLeftClose" :size="17" />
      </button>
      <button
        class="drawer-close"
        aria-label="关闭菜单"
        @click="mobile = false"
      >
        <X :size="18" />
      </button>
    </div>
    <label class="finder"
      ><Search :size="16" /><input
        ref="search"
        v-model="query"
        type="search"
        aria-label="搜索功能"
        placeholder="搜索功能"
        maxlength="40"
        @keydown.esc.stop="query ? (query = '') : (mobile = false)"
        @keydown.enter="filtered.length === 1 && go(filtered[0].k)"
      /><kbd v-if="!query">{{ keyboardHint }}</kbd></label
    >
    <nav aria-label="主菜单">
      <p v-if="!filtered.length" class="nav-empty">没有匹配的功能</p>
      <details
        v-for="g in sections"
        :key="g.label"
        :open="!!query || (narrow && !mobile) || !openGroups.includes(g.label)"
      >
        <summary @click.prevent="toggle(g.label)">
          {{ g.label }}<ChevronDown :size="13" />
        </summary>
        <button
          v-for="n in g.items"
          :key="n.k"
          :class="{ selected: selected === n.k }"
          :aria-current="n.k === selected ? 'page' : undefined"
          :aria-label="n.k === 'config' && matchesIndustry ? '行业配置中心' : matchesLaunch && n.k === 'config' ? '上线验收' : n.name"
          :title="n.name"
          @click="go(n.k)"
        >
          <component :is="n.icon" :size="17" :stroke-width="1.8" /><label>{{
            n.k === 'config' && matchesIndustry ? '行业配置中心' : matchesLaunch && n.k === 'config' ? '上线验收' : n.name
          }}</label>
          <span v-if="n.k === 'workflow' && workflows && !offline">{{
            workflows
          }}</span>
          <span v-if="n.k === 'stock' && alerts">{{ alerts }}</span>
        </button>
      </details>
    </nav>
    <button
      class="customize"
      aria-label="配置常用功能"
      title="配置常用功能"
      @click="edit"
    >
      <Star :size="17" /><b>常用功能设置</b><Settings2 :size="16" />
    </button>
    <div class="environment">
      <i /><label>{{
        session.demo ? '本地演示环境' : onsite ? '厂内生产环境' : '远程管理入口'
      }}</label
      ><small>v7.9.0</small>
    </div>
  </aside>
  <dialog
    v-if="editing"
    @close="editing = false"
    ref="dialog"
    class="workspace-settings"
    aria-labelledby="pref-title"
    @cancel="saving && $event.preventDefault()"
  >
    <div class="spread">
      <h2 id="pref-title">个人工作台</h2>
      <button
        class="plain"
        aria-label="关闭个人设置"
        :disabled="saving"
        @click="dialog?.close()"
      >
        <X :size="18" />
      </button>
    </div>
    <p>{{ session.factoryName }} · {{ session.displayName }} · 按账号同步</p>
    <h3>
      常用功能 <small>{{ draft.length }} / 8</small>
    </h3>
    <div class="chosen-links">
      <p v-if="!draft.length">从下方选择功能，常用入口将置顶到菜单。</p>
      <template v-for="(key, i) in draft" :key="key">
        <div v-if="byKey.has(key)" class="pin-chip">
          <b>{{ byKey.get(key)?.name }}</b>
          <button
            :disabled="!i"
            :aria-label="'前移' + byKey.get(key)?.name"
            @click="move(i, -1)"
          >
            <ArrowLeft :size="14" />
          </button>
          <button
            :disabled="i === draft.length - 1"
            :aria-label="'后移' + byKey.get(key)?.name"
            @click="move(i, 1)"
          >
            <ArrowRight :size="14" />
          </button>
          <button
            :aria-label="'移除' + byKey.get(key)?.name"
            @click="choose(key)"
          >
            <X :size="14" />
          </button>
        </div>
      </template>
    </div>
    <input
      type="search"
      placeholder="按功能名称查找"
      aria-label="查找可选功能"
      v-model="filter"
    />
    <div class="available">
      <button
        v-for="m in menus.filter((m) =>
          m.name.toLowerCase().includes(filter.trim().toLowerCase()),
        )"
        :aria-pressed="draft.includes(m.k)"
        :key="m.k"
        @click="choose(m.k)"
        :disabled="!draft.includes(m.k) && draft.length >= 8"
      >
        <component :is="draft.includes(m.k) ? Check : m.icon" :size="15" />{{
          m.name
        }}
      </button>
    </div>
    <div class="spread">
      <h3>表格行距</h3>
      <div class="switch">
        <button
          v-for="[k, name] in [
            ['standard', '标准'],
            ['compact', '紧凑'],
          ]"
          @click="draftDensity = k"
          :aria-pressed="draftDensity === k"
          :class="{ active: draftDensity === k }"
        >
          {{ name }}
        </button>
      </div>
    </div>
    <p role="status" v-if="offline || message || !loaded">
      {{
        offline ? '离线时只读，联网后再保存' : message || '正在读取个人设置…'
      }}
    </p>
    <footer>
      <button
        class="link"
        :disabled="saving"
        @click="
          draft = [];
          draftDensity = 'standard';
        "
      >
        恢复默认</button
      ><button
        v-if="!offline && (conflict || !loaded)"
        class="btn"
        @click="load()"
      >
        重新加载
      </button>
      <button
        class="primary"
        :disabled="saving || !loaded || offline || conflict"
        @click="save"
      >
        {{ saving ? '保存中…' : '保存设置' }}
      </button>
    </footer>
  </dialog>
</template>
