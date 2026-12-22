<script setup lang="ts">
import { computed, nextTick, onUnmounted, ref, watch } from "vue";
import { Send, Clock3, History, SlidersHorizontal } from "lucide-vue-next";
import { request, date, type Row } from "./api";
const props = defineProps<{ offline: boolean }>();
const path = "operations/notifications";
const info = ref<Row>(),
  draft = ref<Row>(),
  selected = ref<Row>();
const mode = ref("规则"),
  severity = ref("严重"),
  status = ref(""),
  number = ref(""),
  pages = ref([0]);
const detailPanel = ref<HTMLElement>();
const busy = ref(false),
  error = ref(""),
  notice = ref(""),
  dirty = ref(false);
const stages = ["首发", "一级升级", "二级升级"];
const template =
  "禾谷 MES · {工厂} · {级别} · {阶段} · 工单{单号} {标题} · {动作} · {状态} · {时间}";
const sample = computed(() => {
  const values: Row = {
    工厂: info.value?.factory,
    级别: severity.value,
    阶段: "一级升级",
    单号: "#108",
    标题: "后台心跳异常",
    状态: "待认领",
    动作: "首次触发",
    时间: "08:30",
  };
  return draft.value?.template.replace(
    /\{([^{}]+)\}/g,
    (t: string, k: string) => values[k] ?? t,
  );
});
const current = computed(() =>
  info.value?.rules.find((r: Row) => r.severity === severity.value),
);
const missing = computed(() => {
  const known = new Set(info.value?.targets.map((t: Row) => t.key));
  return [
    ...new Set<string>(
      (draft.value?.levels || [])
        .flatMap((l: Row) => [...l.day, ...l.night])
        .filter((s: string) => !known.has(s)),
    ),
  ];
});
function reset() {
  const s = current.value?.spec;
  draft.value = s
    ? JSON.parse(JSON.stringify(s))
    : {
        enabled: false,
        template,
        levels: [{ minutes: 0, day: [], night: [] }],
      };
  dirty.value = false;
}
function changeSeverity(value: string) {
  if (
    value === severity.value ||
    (dirty.value && !confirm("切换级别将放弃本次编辑，继续吗？"))
  )
    return;
  severity.value = value;
  reset();
  notice.value = error.value = "";
}
function removeMissing() {
  for (const l of draft.value!.levels)
    for (const k of ["day", "night"])
      l[k] = l[k].filter((v: string) => !missing.value.includes(v));
  dirty.value = true;
}
let token = 0,
  timer: number | undefined,
  retryId = "",
  previous = "";
async function load(action = "fetch", row?: Row) {
  if (props.offline || busy.value) return;
  const n = ++token;
  busy.value = true;
  error.value = "";
  if (action !== "silent") notice.value = "";
  try {
    if (action === "publish" || action === "retry") {
      const spec =
        action === "publish"
          ? {
              severity: severity.value,
              revision: current.value?.revision || 0,
              spec: draft.value,
            }
          : { job: row!.seq, attempts: row!.attempts };
      const raw = JSON.stringify(spec);
      if (raw !== previous) {
        previous = raw;
        retryId = crypto.randomUUID();
      }
      await request(path + (action === "retry" ? "/retry" : ""), {
        id: retryId,
        ...spec,
      });
      if (n !== token) return;
      notice.value = action === "publish" ? "策略已发布" : "重发已排队";
      previous = "";
    }
    const query = new URLSearchParams({
      status: status.value,
      alert: String(number.value || 0),
      before: String(pages.value.at(-1)),
      job: String(row?.seq || 0),
    });
    const r = await request(path + "?" + query);
    if (n !== token) return;
    info.value = r;
    selected.value = row
      ? r.rows.find((x: Row) => x.seq === row.seq)
      : undefined;
    if (action === "detail" && selected.value) {
      await nextTick();
      detailPanel.value?.scrollIntoView({ block: "center" });
    }
    if (action === "publish" || !draft.value || action === "reset") reset();
  } catch (e: any) {
    if (n === token) {
      error.value = e.message || "操作失败，请刷新核对";
      if ([401, 403].includes(e.status)) info.value = undefined;
    }
  } finally {
    if (n === token) busy.value = false;
  }
}
function filter() {
  pages.value = [0];
  load();
}
function changePage(next: boolean) {
  if (next) pages.value.push(info.value!.rows.at(-1).seq);
  else pages.value.pop();
  load();
}
function publish() {
  if (
    confirm(
      "发布后仅对后续工单事件生效，旧版本尚未开始的投递将被取消。确认发布" +
        severity.value +
        "级别策略吗？",
    )
  )
    load("publish");
}
function resend() {
  if (confirm("回执丢失也可能已送达。请先核对渠道记录，确认仍需重发吗？"))
    load("retry", selected.value);
}
function switchTab(tab: string) {
  if (mode.value === tab) return;
  if (dirty.value && !confirm("放弃尚未保存的编辑？")) return;
  mode.value = tab;
  number.value = status.value = "";
  pages.value = [0];
  reset();
  load("reset");
}
watch(
  () => props.offline,
  (off) => {
    token++;
    busy.value = false;
    info.value = selected.value = draft.value = undefined;
    dirty.value = false;
    window.clearInterval(timer);
    if (!off) {
      load();
      timer = window.setInterval(() => {
        if (
          mode.value === "记录" &&
          !document.hidden &&
          !selected.value &&
          !error.value &&
          !busy.value
        )
          load("silent");
      }, 15000);
    }
  },
  { immediate: true },
);
onUnmounted(() => {
  token++;
  window.clearInterval(timer);
});
</script>
<template>
  <section class="notice52 card padded">
    <div class="row52 split52">
      <div>
        <h2>通知与升级</h2>
        <small>{{ info?.factory }} · 白班与夜班按工厂班次表计算</small>
      </div>
      <div class="row52">
        <button class="btn" :disabled="busy || offline" @click="load('reset')">
          刷新通知
        </button>
        <button
          :class="mode === '规则' ? 'primary' : 'btn'"
          :disabled="busy || offline"
          @click="switchTab('规则')"
        >
          <SlidersHorizontal :size="16" />通知策略
        </button>
        <button
          :class="mode === '记录' ? 'primary' : 'btn'"
          :disabled="busy || offline"
          @click="switchTab('记录')"
        >
          <History :size="16" />发送记录<span v-if="info?.failures">
            · {{ info.failures }} 失败</span
          >
        </button>
      </div>
    </div>
    <p v-if="offline">已断网，暂停查看和更改通知配置。</p>
    <p v-else role="status" :class="{ warn52: error }">
      {{ error || notice || (busy ? "正在加载…" : "") }}
    </p>
    <template v-if="info && draft && !offline">
      <p class="warn52" v-if="info.invalid">
        外发配置无效，已停用外部渠道。请核对服务器配置。
      </p>
      <template v-if="mode === '规则'">
        <div class="row52">
          <button
            v-for="s in ['严重', '关注']"
            class="btn"
            :aria-pressed="severity === s"
            :disabled="busy"
            @click="changeSeverity(s)"
          >
            {{ s }}
          </button>
          <small
            >{{
              current
                ? "第 " +
                  current.revision +
                  " 版 · " +
                  current.actor +
                  " · " +
                  date(current.created)
                : "尚未发布"
            }}
            · {{ current?.spec.enabled ? "生效中" : "未启用" }}</small
          >
        </div>
        <fieldset :disabled="busy" @input="dirty = true">
          <div class="layout52">
            <div class="box52">
              <h3><Send :size="16" /> 消息模板</h3>
              <label class="check52"
                ><input type="checkbox" v-model="draft.enabled" />启用{{
                  severity
                }}级别通知</label
              >
              <textarea
                aria-label="消息模板"
                v-model="draft.template"
                rows="4"
                maxlength="240"
              />
              <div class="row52">
                <button
                  type="button"
                  v-for="key in info.fields"
                  class="slot52"
                  @click="
                    draft.template += '{' + key + '}';
                    dirty = true;
                  "
                >
                  {{ key }}
                </button>
              </div>
              <small>标题与单号必填。时间为工单事件时间。</small>
              <div class="preview52">
                <b>消息预览</b>
                <p>{{ sample }}</p>
              </div>
              <h3>可用渠道</h3>
              <div class="channels52">
                <span
                  v-for="channel in [
                    '站内信',
                    '企业微信',
                    '钉钉',
                    '邮件',
                    '短信',
                  ]"
                  >{{ channel }} ·
                  {{
                    info.targets.filter((x: Row) => x.channel === channel)
                      .length
                  }}</span
                >
              </div>
              <p>
                外部渠道由服务器登记，页面只显示目标别名。站内信发至指定管理员的消息中心。
              </p>
            </div>
            <div class="box52">
              <h3><Clock3 :size="16" /> 值班与升级时限</h3>
              <p>
                从当前工单事件起算。状态变化后重新计时，信号恢复或关闭时只发首条通知。
              </p>
              <p v-if="missing.length" class="warn52">
                无效目标 {{ missing.join("、") }}
                <button class="link" @click="removeMissing">
                  移除无效目标
                </button>
              </p>
              <div
                v-for="(level, index) in draft.levels"
                :key="index"
                class="level52"
              >
                <div class="row52">
                  <b>{{ stages[Number(index)] }}</b
                  ><template v-if="Number(index) > 0"
                    ><input
                      class="minutes52"
                      type="number"
                      min="1"
                      max="1440"
                      :aria-label="stages[Number(index)] + '分钟'"
                      v-model.number="level.minutes"
                    />
                    分钟后
                    <button
                      class="link"
                      v-if="Number(index) === draft.levels.length - 1"
                      @click="
                        draft.levels.pop();
                        dirty = true;
                      "
                    >
                      移除此级
                    </button></template
                  >
                  <small v-else>事件发生后立即排队</small>
                </div>
                <div class="shifts52">
                  <div v-for="key in ['day', 'night']">
                    <strong>{{ key === "day" ? "白班" : "夜班" }}</strong>
                    <div class="choices52">
                      <label v-for="t in info.targets" class="check52"
                        ><input
                          type="checkbox"
                          :aria-label="
                            [
                              stages[Number(index)],
                              key === 'day' ? '白班' : '夜班',
                              t.key,
                            ].join(' ')
                          "
                          v-model="level[key]"
                          :value="t.key"
                        />{{ t.channel }} · {{ t.key }}</label
                      >
                    </div>
                  </div>
                </div>
              </div>
              <button
                class="btn"
                v-if="draft.levels.length < 3"
                @click="
                  draft.levels.push({
                    minutes: Number(draft.levels.at(-1).minutes) + 10,
                    day: [],
                    night: [],
                  });
                  dirty = true;
                "
              >
                添加升级级别
              </button>
            </div>
          </div>
          <div class="row52 split52">
            <small
              >新策略只处理后续事件，发布会取消旧版待发送及待重试任务。</small
            >
            <button class="primary" @click="publish">发布策略</button>
          </div>
        </fieldset>
      </template>
      <template v-else>
        <form class="row52" @submit.prevent="filter">
          <select
            aria-label="发送状态"
            v-model="status"
            :disabled="busy"
            @change="filter"
          >
            <option value="">全部状态</option>
            <option
              v-for="s in [
                '待发送',
                '发送中',
                '待重试',
                '已失败',
                '已受理',
                '已取消',
              ]"
            >
              {{ s }}
            </option>
          </select>
          <input
            aria-label="工单编号"
            type="number"
            min="1"
            v-model="number"
            :disabled="busy"
            placeholder="工单编号"
          />
          <button class="btn" :disabled="busy">查询记录</button
          ><small>受理表示渠道接受请求，收件人是否已读需另行核实。</small>
        </form>
        <div class="records52">
          <button
            v-for="r in info.rows"
            :key="r.seq"
            :disabled="busy"
            :aria-pressed="selected?.seq === r.seq"
            @click="load('detail', r)"
          >
            <span
              ><b>工单 #{{ r.alert }} · {{ r.severity }}</b
              ><small>{{ r.shift }} · {{ stages[r.stage] }}</small></span
            >
            <span
              >{{ r.channel }} · {{ r.target
              }}<small>计划 {{ date(r.due) }}</small></span
            >
            <span :class="{ warn52: r.state === '已失败' }"
              >{{ r.state }} · {{ r.attempts }} 次<small
                >{{ r.message || "等待投递" }}
                {{ r.state === "待重试" ? date(r.next_at) : "" }}</small
              ></span
            >
          </button>
        </div>
        <p v-if="!info.rows.length">没有符合条件的发送记录</p>
        <div class="row52">
          <button
            class="btn"
            :disabled="busy || pages.length < 2"
            @click="changePage(false)"
          >
            上一页</button
          >第 {{ pages.length }} 页<button
            class="btn"
            :disabled="busy || !info.more"
            @click="changePage(true)"
          >
            下一页
          </button>
        </div>
        <div class="preview52" v-if="selected" ref="detailPanel">
          <div class="row52 split52">
            <b
              >{{ selected.channel }} · {{ selected.target }} · 策略 v{{
                selected.policy
              }}</b
            ><button class="link" @click="selected = undefined">
              收起详情
            </button>
          </div>
          <p>{{ selected.body }}</p>
          <small>投递编号 {{ selected.id }}</small>
          <div v-for="h in info.history" :key="h.seq" class="event52">
            {{ date(h.created) }} · {{ h.actor }} · {{ h.state }} ·
            {{ h.message }}
          </div>
          <button
            v-if="selected.state === '已失败'"
            class="primary"
            :disabled="busy"
            @click="resend"
          >
            核对后重发
          </button>
        </div>
      </template>
    </template>
  </section>
</template>
<style scoped>
.notice52 {
  font-size: 14px;
  color: #19394d;
  overflow-wrap: anywhere;
}
.row52,
.check52,
.notice52 h3 {
  display: flex;
  align-items: center;
  gap: 9px;
  flex-wrap: wrap;
}
.row52 {
  margin: 12px 0;
}
.split52 {
  justify-content: space-between;
}
.notice52 p,
.notice52 small {
  color: #537081;
  line-height: 1.65;
  font-size: 13px;
}
.notice52 .warn52 {
  color: #ad401f;
}
.notice52 fieldset {
  min-width: 0;
  margin: 0;
  border: 0;
  padding: 0;
}
.layout52,
.shifts52 {
  display: grid;
  gap: 16px;
  grid-template-columns: minmax(0, 2fr) minmax(0, 3fr);
}
.shifts52 {
  grid-template-columns: repeat(2, minmax(0, 1fr));
}
.box52 {
  border: 1px solid #d9e4ec;
  padding: 18px;
  border-radius: 14px;
}
.box52 h3 {
  font-size: 16px;
  margin: 0 0 12px;
}
.box52 h3 svg {
  color: #087f71;
}
.check52 {
  font-size: 13px;
  display: flex;
  flex-direction: row;
  justify-content: flex-start;
  color: #24465b;
  margin: 8px 0;
}
.check52 input {
  width: 16px;
  height: 16px;
  accent-color: #097968;
}
.notice52 textarea {
  width: 100%;
  font: inherit;
  padding: 10px;
  line-height: 1.6;
  resize: vertical;
  border-radius: 9px;
  border: 1px solid #cbdbe6;
}
.slot52,
.channels52 span {
  background: #e9f4f2;
  border: none;
  color: #126558;
  border-radius: 6px;
  padding: 5px 9px;
  font-size: 13px;
}
.slot52 {
  cursor: pointer;
}
.channels52 {
  display: flex;
  gap: 7px;
  flex-wrap: wrap;
}
.preview52 {
  background: #f2f7f9;
  border-radius: 12px;
  padding: 14px;
  margin: 16px 0;
}
.level52 {
  border-top: 1px solid #e2ebf0;
  padding: 6px 0;
}
.choices52 {
  max-height: 174px;
  overflow: auto;
}
.row52 input,
.row52 select {
  max-width: 100%;
  width: auto;
}
.row52 .minutes52 {
  width: 90px;
}
.notice52 button[aria-pressed="true"] {
  background: #e1f3ee;
  color: #075f54;
  border-color: #319685;
}
.records52 button {
  width: 100%;
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  text-align: left;
  border: 1px solid #d9e5ed;
  padding: 12px;
  margin: 7px 0;
  border-radius: 9px;
  background: white;
  height: auto;
  color: #19394d;
  white-space: normal;
  cursor: pointer;
}
.records52 small {
  display: block;
}
.event52 {
  border-top: 1px solid #d9e5ed;
  padding: 10px 0;
}
@media (max-width: 1000px) {
  .layout52 {
    grid-template-columns: minmax(0, 1fr);
  }
}
@media (max-width: 670px) {
  .records52 button,
  .shifts52 {
    grid-template-columns: minmax(0, 1fr);
    gap: 6px;
  }
  .box52 {
    padding: 12px;
  }
}
</style>
