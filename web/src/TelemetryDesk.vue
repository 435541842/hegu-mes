<script setup lang="ts">
import { ref, computed, watch, onBeforeUnmount, nextTick } from "vue";
import {
  Activity,
  ArrowLeft,
  Download,
  RefreshCw,
  Settings2,
  X,
} from "lucide-vue-next";
import { request, type Row } from "./api";
import { download } from "./excel";
const props = defineProps<{
  session: Row;
  onsite: boolean;
  offline: boolean;
  device: string;
}>();
const result = ref<Row>(),
  q = ref(""),
  query = ref(""),
  machine = ref(""),
  page = ref(0),
  cursor = ref<string[]>([]),
  error = ref(""),
  busy = ref(false);
const dlg = ref<HTMLDialogElement>(),
  edit = ref<Row>(),
  saving = ref(false),
  issue = ref(""),
  key = ref(""),
  stored = ref(false),
  retry = ref<Row>();
const rows = computed<Row[]>(() => result.value?.rows || []),
  samples = computed<Row[]>(() => result.value?.samples || []);
const selected = computed(() => rows.value[0]);
const may = computed(
  () =>
    props.onsite &&
    !props.offline &&
    (props.session.can
      ? props.session.can("ioBind")
      : ["admin", "leader"].includes(props.session.roleKey)),
);
const time = (t: string) =>
  t
    ? new Date(t).toLocaleString("zh-CN", {
        timeZone: "Asia/Shanghai",
        hour12: false,
      })
    : "—";
const warn = (s: string) =>
  ["离线", "通信失败", "数据异常", "重量越限"].includes(s);
const state = (r: Row) =>
  r.running == null ? "—" : r.running ? "运行" : "停止";
const num = (v: number) =>
  v == null ? "—" : v.toLocaleString("zh-CN", { maximumFractionDigits: 3 });
const weights = computed(() => samples.value.slice(0, 36).reverse());
const maxWeight = computed(() =>
  Math.max(1, ...weights.value.map((x) => Math.max(x.grams || 0, x.high || 0))),
);
let seq = 0;
async function read(keep = false) {
  const token = ++seq;
  error.value = "";
  if (!keep) result.value = undefined;
  if (props.offline) {
    busy.value = false;
    return;
  }
  busy.value = true;
  const params = new URLSearchParams({
    machine: machine.value,
    page: String(machine.value ? 0 : page.value),
    q: machine.value ? "" : query.value,
  });
  if (machine.value && cursor.value.length)
    params.set("before", cursor.value.at(-1)!);
  try {
    const res = await request("telemetry?" + params);
    if (seq === token) result.value = res;
  } catch (e: any) {
    if (token === seq) {
      result.value = undefined;
      error.value = e.message;
    }
  } finally {
    if (seq === token) busy.value = false;
  }
}
watch(
  () => props.offline,
  () => {
    if (props.offline) dlg.value?.close();
    read();
  },
  { immediate: true },
);
const ticker = setInterval(() => {
  if (
    !document.hidden &&
    !props.offline &&
    !busy.value &&
    !edit.value &&
    !cursor.value.length
  )
    read(true);
}, 5000);
onBeforeUnmount(() => {
  clearInterval(ticker);
  seq++;
});
function view(value: string) {
  machine.value = value;
  cursor.value = [];
  read();
}
function search() {
  page.value = 0;
  query.value = q.value.trim();
  read();
}
function turn(dir: number) {
  if (!machine.value) page.value += dir;
  else if (dir < 0) cursor.value.pop();
  else cursor.value.push(samples.value.at(-1)!.observed);
  read();
}
function makeKey() {
  key.value = Array.from(crypto.getRandomValues(new Uint8Array(32)), (b) =>
    b.toString(16).padStart(2, "0"),
  ).join("");
  stored.value = false;
}
function saveKey() {
  const a = document.createElement("a");
  a.href = URL.createObjectURL(new Blob([key.value], { type: "text/plain" }));
  a.download = "mes-device.key";
  a.click();
  setTimeout(() => URL.revokeObjectURL(a.href), 1500);
}
async function configure(r: Row) {
  if (!may.value) return;
  edit.value = { ...r, on: true, seconds: r.timeout_seconds, note: "" };
  issue.value = "";
  key.value = "";
  retry.value = undefined;
  if (!r.enabled) makeKey();
  await nextTick();
  dlg.value?.showModal();
}
function clear() {
  key.value = "";
  stored.value = false;
  edit.value = undefined;
  retry.value = undefined;
}
async function submit() {
  if (!may.value || !edit.value || saving.value) return;
  saving.value = true;
  issue.value = "";
  const r = edit.value;
  try {
    const digest =
      key.value && r.on
        ? Array.from(
            new Uint8Array(
              await crypto.subtle.digest(
                "SHA-256",
                new TextEncoder().encode(key.value),
              ),
            ),
            (b) => b.toString(16).padStart(2, "0"),
          ).join("")
        : null;
    const payload = retry.value ?? {
      id: crypto.randomUUID(),
      device: props.device,
      machine: r.machine,
      protocol: r.protocol,
      point: r.point,
      enabled: r.on,
      timeoutSeconds: r.seconds,
      low: r.low === "" ? null : r.low,
      high: r.high === "" ? null : r.high,
      digest,
      revision: r.revision,
      note: r.note.trim(),
    };
    retry.value = payload;
    await request("actions/ioBind", payload);
    dlg.value?.close();
    await read(true);
  } catch (e: any) {
    issue.value = e.message;
    if (e.status && e.status < 500) retry.value = undefined;
  } finally {
    saving.value = false;
  }
}
function exportRows() {
  download("采集记录_" + machine.value, [
    [
      "设备",
      "采样编号",
      "采集时间",
      "接收时间",
      "累计产量",
      "不良累计",
      "运行状态",
      "重量（克）",
      "异常",
      "配置版本",
    ],
    ...samples.value.map((s) => [
      machine.value,
      s.id,
      s.observed,
      s.received,
      s.total ?? "",
      s.rejects ?? "",
      state(s),
      s.grams ?? "",
      s.fault || (s.outside ? "重量越限" : ""),
      s.revision,
    ]),
  ]);
}
</script>
<template>
  <section class="fin io">
    <div class="spreadline">
      <div>
        <h1>设备联网</h1>
        <p>只读采集 · 断线与停机分别记录 · 在线页面每 5 秒刷新</p>
      </div>
      <div class="inlineops">
        <button v-if="machine" class="btn" @click="view('')">
          <ArrowLeft :size="15" /> 全部设备</button
        ><button class="btn" @click="read(true)" :disabled="busy || offline">
          <RefreshCw :size="15" /> 刷新
        </button>
      </div>
    </div>
    <div class="spreadline toolbox" v-if="!machine">
      <form class="inlineops" @submit.prevent="search">
        <input
          aria-label="查询设备"
          v-model="q"
          maxlength="80"
          placeholder="设备、产线或点位"
        /><button class="btn">查询</button>
      </form>
      <a
        class="link"
        v-if="!session.menu || session.menu('equipment')"
        href="#equipment"
        >设备档案 →</a
      >
    </div>
    <p v-if="!onsite">厂外只读，采集配置仅限厂内联网操作。</p>
    <p v-if="offline || error" class="warning">
      {{ offline ? "已断网，请联网查看设备状态。" : error }}
    </p>
    <p v-else-if="!result">正在读取设备…</p>
    <template v-else>
      <div class="summary" v-if="!machine">
        <div>
          本页设备<b>{{ rows.length }}</b>
        </div>
        <div>
          已启用通道<b>{{ rows.filter((r) => r.enabled).length }}</b>
        </div>
        <div>
          运行中<b>{{
            rows.filter(
              (r) => r.running && ["在线", "重量越限"].includes(r.status),
            ).length
          }}</b>
        </div>
        <div>
          通信或读数异常<b class="warn">{{
            rows.filter((r) => warn(r.status)).length
          }}</b>
        </div>
      </div>
      <p v-if="!rows.length">
        暂无匹配设备。请先在设备档案登记采集方式和点位标识。
      </p>
      <div class="cards" :class="{ single: machine }">
        <article v-for="r in rows" :key="r.machine">
          <div class="spreadline">
            <h2>{{ r.name }}</h2>
            <span
              class="badge"
              :class="{ alert: warn(r.status), live: r.status === '在线' }"
              >{{ r.status }}</span
            >
          </div>
          <p>
            {{ r.machine }} · {{ r.line }} 号线 · {{ r.protocol }} {{ r.point }}
          </p>
          <div class="figures">
            <div>
              累计产量 · {{ r.unit }}<b>{{ num(r.total) }}</b>
            </div>
            <div>
              不良累计<b>{{ num(r.rejects) }}</b>
            </div>
            <div>
              运行信号<b>{{ state(r) }}</b>
            </div>
            <div>
              重量 · 克<b :class="{ warn: r.status === '重量越限' }">{{
                num(r.grams)
              }}</b>
            </div>
          </div>
          <p>
            末次采样 {{ time(r.observed) }}<br />接收时间 {{ time(r.received) }}
          </p>
          <p v-if="r.enabled">
            离线阈值 {{ r.timeout_seconds }} 秒 · 通道版本 {{ r.revision }}
            <span v-if="r.low != null || r.high != null">
              · 重量 {{ r.low ?? "不限" }} 至 {{ r.high ?? "不限" }} 克</span
            >
          </p>
          <p v-if="r.protocol === '手工'">请先在设备档案选择采集协议和点位。</p>
          <div class="inlineops links">
            <button v-if="!machine" class="btn" @click="view(r.machine)">
              <Activity :size="15" /> 采集记录
            </button>
            <button
              v-if="r.asset_enabled && r.protocol !== '手工' && may"
              class="btn"
              @click="configure(r)"
            >
              <Settings2 :size="15" /> 配置通道
            </button>
            <button
              class="btn"
              v-if="machine && samples.length"
              @click="exportRows"
            >
              <Download :size="15" /> 导出本页
            </button>
          </div>
        </article>
      </div>
      <template v-if="machine && selected">
        <details v-if="result.changes.length">
          <summary>配置历史 · 最近 {{ result.changes.length }} 版</summary>
          <p v-for="r in result.changes" :key="r.revision">
            V{{ r.revision }} · {{ r.enabled ? "启用" : "停用" }} ·
            {{ r.protocol }} {{ r.point }} · {{ r.timeout_seconds }} 秒 ·
            {{ r.low ?? "不限" }} 至 {{ r.high ?? "不限" }} 克 ·
            {{ time(r.at) }} · {{ r.actor }} · {{ r.note }}
          </p>
        </details>
        <article v-if="weights.some((x) => x.grams != null)">
          <div class="spreadline">
            <b>本页重量变化 · 克</b><small>按采样顺序，橙色为越限</small>
          </div>
          <div class="spark">
            <div
              v-for="s in weights"
              :key="s.id"
              :title="time(s.observed) + ' · ' + num(s.grams) + ' 克'"
            >
              <i
                :class="{ out: s.outside }"
                :style="{ height: ((s.grams ?? 0) / maxWeight) * 100 + '%' }"
              ></i>
            </div>
          </div>
          <div class="spreadline">
            <small>{{ time(weights[0]?.observed) }}</small
            ><small>{{ time(weights.at(-1)?.observed) }}</small>
          </div>
        </article>
        <div class="spreadline links">
          <h2>采集记录</h2>
          <small>上海时间 · 最新在前 · 每页 100 条</small>
        </div>
        <p v-if="cursor.length">
          历史页已暂停自动刷新。<button class="link" @click="view(machine)">
            回到最新
          </button>
        </p>
        <p v-if="!samples.length">暂无采样。</p>
        <div v-else class="scroll">
          <table>
            <thead>
              <tr>
                <th>采集时间</th>
                <th>接收时间</th>
                <th>累计产量</th>
                <th>不良累计</th>
                <th>重量（克）</th>
                <th>状态</th>
                <th>版本</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="s in samples" :key="s.id">
                <td>{{ time(s.observed) }}</td>
                <td>{{ time(s.received) }}</td>
                <td>{{ num(s.total) }}</td>
                <td>{{ num(s.rejects) }}</td>
                <td :class="{ warn: s.outside }">{{ num(s.grams) }}</td>
                <td :class="{ warn: s.fault || s.outside }">
                  {{ s.fault || (s.outside ? "重量越限" : state(s)) }}
                </td>
                <td>{{ s.revision }}</td>
              </tr>
            </tbody>
          </table>
        </div>
      </template>
      <div class="inlineops pages">
        <button
          class="btn"
          :disabled="busy || !(machine ? cursor.length : page)"
          @click="turn(-1)"
        >
          上一页</button
        >第 {{ 1 + (machine ? cursor.length : page) }} 页<button
          class="btn"
          :disabled="busy || !(machine ? result.older : result.more)"
          @click="turn(1)"
        >
          下一页
        </button>
      </div>
    </template>
    <dialog
      ref="dlg"
      @close="clear"
      @cancel="saving && $event.preventDefault()"
    >
      <form v-if="edit" @submit.prevent="submit">
        <div class="spreadline">
          <h2>配置采集通道</h2>
          <button
            aria-label="关闭"
            type="button"
            :disabled="saving"
            @click="dlg?.close()"
          >
            <X :size="18" />
          </button>
        </div>
        <p>{{ edit.machine }} · {{ edit.protocol }} · {{ edit.point }}</p>
        <fieldset :disabled="saving || !!retry">
          <label
            >采集状态<select v-model="edit.on">
              <option :value="true">启用</option>
              <option :value="false">停用并吊销密钥</option>
            </select></label
          >
          <template v-if="edit.on">
            <label
              >离线阈值（秒）<input
                type="number"
                required
                min="5"
                max="3600"
                v-model.number="edit.seconds"
            /></label>
            <div class="limits">
              <label
                >重量下限（克）<input
                  type="number"
                  min="0"
                  step="0.001"
                  v-model.number="edit.low"
              /></label>
              <label
                >重量上限（克）<input
                  type="number"
                  min="0"
                  step="0.001"
                  v-model.number="edit.high"
              /></label>
            </div>
            <button class="btn" v-if="!key" type="button" @click="makeKey">
              轮换密钥
            </button>
            <div v-else class="secret">
              <b>新密钥仅本次可下载</b>
              <p>
                保存到采集机受限目录，配置生效后原密钥失效。请勿将密钥写入备注。
              </p>
              <button class="btn" type="button" @click="saveKey">
                下载设备密钥
              </button>
              <label
                ><input type="checkbox" v-model="stored" required />
                已安全保存新密钥</label
              >
            </div>
          </template>
          <p>
            修改配置会切换采集版本。请先补传队列，避免影响当前班次的自动取数。
          </p>
          <label
            >操作说明<input required maxlength="200" v-model.trim="edit.note"
          /></label>
        </fieldset>
        <p class="warning" v-if="issue">{{ issue }}</p>
        <button
          class="primary links"
          :disabled="saving || !may || (!!key && edit.on && !stored)"
        >
          {{ retry ? "原单重试" : "保存通道" }}
        </button>
      </form>
    </dialog>
  </section>
</template>
<style scoped src="./desk.css"></style>
<style scoped>
.io {
  min-width: 0;
}
.toolbox,
.summary,
.links,
details,
.scroll,
.pages {
  margin-top: 16px;
}
.summary,
.cards,
.limits {
  display: grid;
  gap: 12px;
  grid-template-columns: repeat(4, minmax(0, 1fr));
}
.summary > div {
  background: #fff;
  border: 1px solid #dce5ee;
  border-radius: 10px;
  padding: 15px;
  color: #61758a;
  font-size: 13px;
}
.summary b {
  display: block;
  font-size: 24px;
  margin-top: 6px;
  color: #173852;
}
.cards {
  grid-template-columns: repeat(2, minmax(0, 1fr));
}
.cards.single {
  grid-template-columns: 1fr;
}
.cards article {
  margin-bottom: 0;
}
.badge {
  font-size: 12px;
  padding: 5px 10px;
  border-radius: 30px;
  background: #edf1f5;
  color: #596b7e;
}
.badge.live {
  background: #dff6ef;
  color: #007862;
}
.badge.alert {
  background: #fff0df;
  color: #a0480c;
}
.io .btn,
.io .link {
  display: inline-flex;
  align-items: center;
  gap: 6px;
}
.io input:not([type="checkbox"]),
.io select {
  font: inherit;
  padding: 10px;
  border-radius: 7px;
  background: white;
  border: 1px solid #d8e2ed;
  color: inherit;
  min-width: 0;
  max-width: 100%;
}
.limits {
  grid-template-columns: repeat(2, minmax(0, 1fr));
}
.secret {
  background: #edf6f5;
  padding: 12px;
  border-radius: 9px;
}
.secret label {
  display: block;
  margin-top: 9px;
}
.secret button {
  margin-top: 10px;
}
.spark {
  height: 112px;
  display: flex;
  align-items: flex-end;
  gap: 4px;
  margin: 18px 0 8px;
  background: repeating-linear-gradient(
    to bottom,
    #edf1f6 0 1px,
    transparent 1px 25%
  );
}
.spark div {
  display: flex;
  flex: 1;
  align-items: end;
  height: 100%;
  justify-content: center;
}
.spark i {
  background: #109881;
  width: 100%;
  max-width: 34px;
  border-radius: 4px 4px 0 0;
}
.spark i.out {
  background: #e8a045;
}
.scroll {
  overflow: auto;
}
.io table {
  white-space: nowrap;
  background: white;
  border-collapse: collapse;
  width: 100%;
  font-size: 13px;
}
.io td,
.io th {
  padding: 11px;
  border-bottom: 1px solid #dfe7ef;
  text-align: left;
}
.pages {
  justify-content: center;
}
@media (max-width: 850px) {
  .cards {
    grid-template-columns: 1fr;
  }
  .summary,
  .figures {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
  .toolbox form {
    width: 100%;
  }
  .toolbox input {
    flex: 1;
  }
  .io .btn {
    min-height: 40px;
  }
}
</style>
