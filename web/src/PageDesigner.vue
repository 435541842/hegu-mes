<script setup lang="ts">
import { computed, ref, onMounted } from "vue";
import {
  ArrowUp,
  ArrowDown,
  LayoutGrid,
  Table2,
  PanelsTopLeft,
  Plus,
  X,
  Link2,
  UsersRound,
} from "lucide-vue-next";
import { type Row, request } from "./api";
import BusinessList from "./BusinessList.vue";
const p = defineProps<{ spec: Row; roles: Row; menus: Row[]; code: string }>();
const page = computed(() => p.spec.page);
const fields = computed<Row[]>(() => p.spec.fields);
const section = ref(0);
const chosen = computed<string[]>(() =>
  section.value === 0
    ? page.value.columns
    : page.value.groups[section.value - 1]?.keys || [],
);
const label = (key: string) =>
  fields.value.find((f) => f.key === key)?.label || key;
const parent = ref<Row>(),
  problem = ref(""),
  loading = ref(false);
const sources = computed(() =>
  p.menus.filter((m) => m.enabled && m.code !== p.code),
);
const link = computed(() => page.value?.source);
const demo = computed(() =>
  [1, 2].map((id) => ({
    id,
    number: (p.spec.prefix || "ZD") + "-000" + id,
    actor: "示例用户",
    created: new Date().toISOString(),
    groups: page.value.groups,
    labels: Object.fromEntries(fields.value.map((f) => [f.key, f.label])),
    payload: Object.fromEntries(
      fields.value.map((f) => [
        f.key,
        f.kind === "数字"
          ? String(f.min ?? id * 10)
          : f.kind === "日期"
            ? new Date().toISOString().slice(0, 10)
            : f.options?.[id - 1] || f.label + " " + id,
      ]),
    ),
  })),
);
function reset() {
  if (confirm("清除页面、来源和独立录入权限？发布后恢复普通表单权限。"))
    p.spec.page = null;
}
function enable() {
  p.spec.page = {
    style: "表格",
    columns: fields.value.slice(0, 3).map((f) => f.key),
    groups: [{ name: "基本信息", keys: fields.value.map((f) => f.key) }],
    writers: p.spec.roles.filter((r: string) => r !== "viewer"),
    source: null,
  };
  section.value = 0;
}
function toggle(key: string) {
  const a = chosen.value;
  if (a.includes(key)) {
    a.splice(a.indexOf(key), 1);
    return;
  }
  if (section.value)
    for (const g of page.value.groups)
      g.keys = g.keys.filter((k: string) => k !== key);
  chosen.value.push(key);
}
function move(a: any[], i: number, d: number) {
  if (i + d >= 0 && i + d < a.length) a.splice(i + d, 0, ...a.splice(i, 1));
}
function group() {
  section.value = page.value.groups.push({
    name: "分组" + (page.value.groups.length + 1),
    keys: [],
  });
}
function removeGroup() {
  page.value.groups.splice(section.value - 1, 1);
  section.value = 0;
}
async function bind(code: string, renew = false) {
  problem.value = "";
  parent.value = undefined;
  if (!code) {
    page.value.source = null;
    return;
  }
  loading.value = true;
  try {
    const r = await request("extensions?code=" + encodeURIComponent(code));
    if (!r.form?.enabled) throw new Error("来源对象未发布或已停用");
    if (renew)
      page.value.source = { code, version: r.form.version, copies: [] };
    if (link.value?.version !== r.form.version)
      throw new Error("来源已更新，请重新绑定并检查字段");
    parent.value = r.form.definition;
  } catch (e: any) {
    problem.value = e.message;
  } finally {
    loading.value = false;
  }
}
onMounted(() => {
  if (link.value) bind(link.value.code);
});
</script>
<template>
  <div class="studio48">
    <div v-if="!page" class="welcome48">
      <PanelsTopLeft :size="38" />
      <h2>设计业务应用</h2>
      <p>
        用当前表单定义业务对象，配置列表、详情、录入权限与来源单据。已有单据继续保留。
      </p>
      <button :disabled="!fields.length" class="accent48" @click="enable">
        启用应用页面
      </button>
      <small v-if="!fields.length">请先在设计页添加字段</small>
    </div>
    <template v-else>
      <div class="title48">
        <b><PanelsTopLeft /> {{ spec.section }} / {{ spec.menu }}</b
        ><small>{{ code || "未编码" }}　{{ fields.length }} 个字段</small>
        <button :disabled="loading" @click="reset">还原普通表单</button>
      </div>
      <div class="studioGrid48">
        <div class="side48">
          <h3>页面结构</h3>
          <button :class="{ active48: !section }" @click="section = 0">
            <Table2 />列表字段 <small>{{ page.columns.length }} / 8</small>
          </button>
          <h4>详情分组</h4>
          <button
            v-for="(g, i) in page.groups"
            :class="{ active48: section === Number(i) + 1 }"
            @click="section = Number(i) + 1"
          >
            {{ g.name || "未命名" }} <small>{{ g.keys.length }}</small>
          </button>
          <button
            class="dash48"
            @click="group"
            :disabled="page.groups.length >= 8"
          >
            <Plus />添加分组
          </button>
          <h4>{{ section ? "分配字段" : "显示列" }}</h4>
          <label v-for="f in fields" class="check48" :key="f.key">
            <input
              type="checkbox"
              :checked="chosen.includes(f.key)"
              @change="toggle(f.key)"
              :disabled="
                !section && chosen.length >= 8 && !chosen.includes(f.key)
              "
            />{{ f.label }}
            <small>{{ f.kind }}</small>
          </label>
        </div>
        <div class="preview48">
          <div class="row48">
            <h3>页面预览</h3>
            <button
              :class="{ active48: page.style === '表格' }"
              @click="page.style = '表格'"
            >
              <Table2 />表格
            </button>
            <button
              :class="{ active48: page.style === '卡片' }"
              @click="page.style = '卡片'"
            >
              <LayoutGrid />卡片
            </button>
          </div>
          <small>示例数据 · 点击单号或卡片预览详情</small>
          <BusinessList :spec="spec" :items="demo" preview />
          <div class="row48" v-if="section">
            <label
              >分组标题<input
                v-model.trim="page.groups[section - 1].name"
                maxlength="20"
            /></label>
            <button @click="removeGroup" :disabled="page.groups.length === 1">
              删除分组
            </button>
          </div>
          <b>{{
            section ? "详情 · " + page.groups[section - 1].name : "列表列顺序"
          }}</b>
          <small v-if="!chosen.length">在左侧选择字段</small>
          <div
            class="field48"
            v-for="(k, i) in chosen"
            :key="k"
            :class="{ missing48: !fields.some((f) => f.key === k) }"
          >
            <small>{{ i + 1 }}</small
            >{{ label(k) }}<small>{{ k }}</small>
            <button
              aria-label="向上移动"
              :disabled="!i"
              @click="move(chosen, i, -1)"
            >
              <ArrowUp />
            </button>
            <button
              aria-label="向下移动"
              :disabled="i === chosen.length - 1"
              @click="move(chosen, i, 1)"
            >
              <ArrowDown />
            </button>
            <button aria-label="移除字段" @click="toggle(k)"><X /></button>
          </div>
          <small
            >详情字段在分组间移动。隐藏字段只影响展示，不改变接口访问权限。旧单据保留当时的详情布局。</small
          >
        </div>
        <div class="side48">
          <h3><UsersRound /> 允许录入</h3>
          <small>已授权岗位默认可查本人记录。勾选后还须具备提交权限。</small>
          <label
            v-for="r in [...new Set([...spec.roles, ...page.writers])].filter(
              (k) => k !== 'viewer',
            )"
            :key="String(r)"
            class="check48"
          >
            <input type="checkbox" v-model="page.writers" :value="r" />{{
              roles[String(r)]
            }}
            {{ spec.roles.includes(r) ? "" : "（请移除）" }}
          </label>
          <h3><Link2 /> 关联取数</h3>
          <small v-if="spec.link !== '无'"
            >请先在设计页将内置关联改为「无」</small
          >
          <label
            >来源对象<select
              :value="link?.code || ''"
              :disabled="loading"
              @change="bind(($event.target as HTMLSelectElement).value, true)"
            >
              <option value="">不关联</option>
              <option
                v-for="m in sources"
                :value="m.code"
                :disabled="spec.link !== '无'"
              >
                {{ m.code }} · V{{ m.version }}
              </option>
            </select></label
          >
          <small v-if="problem" class="missing48">{{ problem }}</small>
          <template v-if="link">
            <div class="row48">
              {{ link.code }} · V{{ link.version
              }}<button :disabled="loading" @click="bind(link.code, true)">
                重新绑定
              </button>
            </div>
            <small
              >选定同厂来源后自动填入同类型字段。重新绑定将清空映射。</small
            >
            <template v-if="parent">
              <div class="pair48" v-for="(m, i) in link.copies">
                <label
                  >取自<select v-model="m.from" @change="m.to = ''">
                    <option value="">选择字段</option>
                    <option v-for="f in parent.fields" :value="f.key">
                      {{ f.label }}
                    </option>
                  </select></label
                >
                <label
                  >填入<select v-model="m.to">
                    <option value="">选择字段</option>
                    <option
                      v-for="f in fields.filter(
                        (f) =>
                          f.kind ===
                          parent?.fields.find((x: Row) => x.key === m.from)
                            ?.kind,
                      )"
                      :value="f.key"
                    >
                      {{ f.label }}
                    </option>
                  </select></label
                >
                <button @click="link.copies.splice(i, 1)">移除映射</button>
              </div>
              <button
                class="dash48"
                :disabled="link.copies.length >= 8"
                @click="link.copies.push({ from: '', to: '' })"
              >
                <Plus />添加映射
              </button>
            </template>
          </template>
        </div>
      </div>
    </template>
  </div>
</template>
<style scoped>
.studio48 {
  background: #f3f7f8;
  border: 1px solid #dae6e8;
  border-radius: 14px;
  padding: 15px;
  color: #163e47;
  display: grid;
  gap: 14px;
  min-width: 0;
  font-size: 13px;
  grid-template-columns: minmax(0, 1fr);
}
.welcome48 {
  text-align: center;
  display: grid;
  justify-items: center;
  gap: 12px;
  padding: 60px 16px;
  background: white;
  border-radius: 12px;
  color: #106d61;
}
.studio48 small {
  font-size: 12px;
  color: #627b86;
  line-height: 1.6;
}
.studio48 button,
.title48,
.row48,
.title48 b,
.studio48 h3,
.field48,
.check48 {
  display: flex;
  gap: 7px;
  align-items: center;
  overflow-wrap: anywhere;
}
.studio48 button {
  padding: 8px 10px;
  border: 1px solid #dbe6e9;
  border-radius: 8px;
  background: white;
  color: #35505e;
  font-size: 13px;
  justify-content: center;
}
.studio48 button:is(:hover, .active48) {
  background: #e3f6ef;
  border-color: #a7dacd;
  color: #087663;
}
.studio48 button.accent48 {
  color: white;
  background: #077767;
  padding: 12px 24px;
}
.studio48 button.dash48 {
  border-style: dashed;
  color: #087964;
}
.studio48 :is(button, h3, b) svg {
  width: 16px;
  height: 16px;
}
.title48,
.row48 {
  flex-wrap: wrap;
}
.title48 button,
.row48 h3,
.check48 small,
.field48 small:last-of-type,
.studio48 .side48 button small {
  margin-left: auto;
}
.row48 h3,
.field48 small:last-of-type {
  margin: 0 auto 0 0;
}
.studioGrid48 {
  display: grid;
  grid-template-columns: 185px minmax(0, 1fr) 215px;
  gap: 12px;
  align-items: start;
}
.studioGrid48 > * {
  min-width: 0;
  background: white;
  border-radius: 10px;
  border: 1px solid #dfe9eb;
  padding: 15px;
  display: grid;
  gap: 11px;
  grid-template-columns: minmax(0, 1fr);
  position: static;
  align-content: start;
  width: auto;
  height: auto;
}
.studio48 h3,
.studio48 h4 {
  font-size: 14px;
  margin: 5px 0;
  color: #1a4249;
}
.studio48 h4 {
  margin-top: 11px;
}
.studio48 label.check48 {
  display: flex;
  flex-direction: row;
  align-items: center;
  gap: 7px;
}
.studio48 label {
  font-size: 13px;
  min-width: 0;
  overflow-wrap: anywhere;
}
.studio48 :is(input, select) {
  max-width: 100%;
  width: 100%;
  min-width: 0;
  font: inherit;
}
.studio48 input[type="checkbox"] {
  width: 16px;
  height: 16px;
  accent-color: #087761;
}
.field48,
.pair48 {
  padding: 9px;
  border: 1px solid #dfe8ea;
  border-radius: 8px;
}
.field48 button {
  padding: 5px;
  border: none;
  background: #f1f6f7;
}
.pair48 {
  display: grid;
  gap: 8px;
}
.studio48 .missing48 {
  color: #b34329;
}
@media (max-width: 1060px) {
  .studioGrid48 {
    grid-template-columns: minmax(0, 1fr);
  }
  .studio48 {
    padding: 8px;
  }
}
</style>
