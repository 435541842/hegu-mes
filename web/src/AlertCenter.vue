<script setup lang="ts">
import { computed, onUnmounted, ref, watch } from "vue";
import {
  Activity,
  CircleCheck,
  Inbox,
  RotateCw,
  ShieldAlert,
  UserRound,
} from "lucide-vue-next";
import RolloutTimeline from "./RolloutTimeline.vue";
import { request, date, type Row } from "./api";
const props = defineProps<{ session: Row; offline: boolean; initial?:number; rollout?:boolean }>();
const endpoint = "operations/alerts";
const tabs = ["未关闭", "待认领", "处理中", "待复核", "我的", "已关闭", "全部"];
const cards = [
  ["未关闭", "open", Inbox],
  ["待认领", "unclaimed", UserRound],
  ["待复核", "review", CircleCheck],
  ["严重且未恢复", "critical", ShieldAlert],
] as const;
const data = ref<Row>();
const tab = ref("未关闭"),
  severity = ref(""),
  search = ref(""),
  q = ref("");
const busy = ref(false),
  notice = ref(""),
  error = ref(""),
  note = ref("");
const page = ref([0]),
  selected = ref(0),
  stale = ref(false);
const detail = computed(() => data.value?.detail);
const actions = computed(() => {
  const d = detail.value;
  if (!d) return [];
  const mine = d.owner === props.session.user;
  if (d.state === "待认领") return ["认领"];
  if (d.state === "处理中") return [mine ? "提交处理" : "接管"];
  if (d.state === "待复核" && !mine) return ["复核关闭", "退回"];
  return [];
});
let serial = 0,
  timer: number | undefined,
  retryKey = "",
  retryId = "";
function resetEntry() {
  note.value = "";
  retryKey = "";
  stale.value = false;
}
async function load(id = selected.value, mode = "read", action = "") {
  if (props.offline || busy.value) return;
  const ticket = ++serial;
  const row = detail.value;
  const older = mode === "more" ? row.history.at(-1)?.revision : 0;
  const query = new URLSearchParams({
    rollout: String(!!props.rollout),
    tab: tab.value,
    severity: severity.value,
    q: q.value,
    before: String(page.value.at(-1)),
    alert: String(id),
    older: String(older),
  });
  busy.value = true;
  error.value = "";
  if (mode !== "auto") notice.value = "";
  try {
    if (mode === "submit") {
      const body = {
        alert: row.id,
        revision: row.revision,
        action,
        note: note.value.trim(),
      };
      const key = JSON.stringify(body);
      if (retryKey !== key) {
        retryId = crypto.randomUUID();
        retryKey = key;
      }
      await request(endpoint, { ...body, id: retryId });
      if (ticket !== serial) return;
      notice.value = action + "已记录";
      resetEntry();
    }
    if (mode === "scan") {
      await request(endpoint + "/scan", {});
      if (ticket !== serial) return;
      notice.value = "检测完成";
    }
    const result = await request(endpoint + "?" + query);
    if (ticket !== serial) return;
    if (older && result.detail.revision === row.revision)
      result.detail.history = [...row.history, ...result.detail.history];
    if (
      row &&
      id === row.id &&
      result.detail.revision !== row.revision &&
      mode !== "submit"
    ) {
      resetEntry();
      notice.value = "记录已更新，请重新核对";
    }
    if (selected.value !== id) resetEntry();
    selected.value = id;
    data.value = result;
    stale.value = false;
  } catch (e: any) {
    if (ticket !== serial) return;
    stale.value = true;
    error.value = (e.message || "读取失败") + "。请刷新核对后再操作";
    if (e.status === 401 || e.status === 403) data.value = undefined;
  } finally {
    if (ticket === serial) busy.value = false;
  }
}
function filter() {
  page.value = [0];
  q.value = search.value.trim();
  data.value = undefined;
  resetEntry();
  load(0);
}
function turn(next: boolean) {
  if (next) page.value.push(data.value!.rows.at(-1).id);
  else page.value.pop();
  data.value = undefined;
  resetEntry();
  load(0);
}
watch(
  () => props.offline,
  (offline) => {
    serial++;
    busy.value = false;
    data.value = undefined;
    selected.value = 0;
    resetEntry();
    notice.value = error.value = "";
    window.clearInterval(timer);
    if (!offline) {
      if(props.initial)load(props.initial);else filter();
      timer = window.setInterval(() => {
        if (!document.hidden && !busy.value && !selected.value && !stale.value)
          load(0, "auto");
      }, 15000);
    }
  },
  { immediate: true },
);
onUnmounted(() => {
  serial++;
  window.clearInterval(timer);
});
</script>

<template>
  <section class="ops51 card padded">
    <div class="head51">
      <div>
        <h2>{{ rollout ? "灰度投产风险监控" : "运维告警工单" }}</h2>
        <small
          >{{ session.demo ? "演示环境" : "正式环境" }} ·
          {{ data?.factory || session.factoryCode }} · 后台每 15 秒检测<span
            v-if="data?.sampled"
          >
            · 本节点上次检测 {{ date(data.sampled) }}</span
          ></small
        >
      </div>
      <div class="bar51">
        <button class="btn" :disabled="busy || offline" @click="load()">
          <RotateCw :size="15" />刷新工单
        </button>
        <button
          class="primary"
          :disabled="busy || offline"
          @click="load(selected, 'scan')"
        >
          <Activity :size="15" />立即检测
        </button>
      </div>
    </div>
    <p v-if="offline">连接已中断，恢复联网后再核对工单。</p>
    <p v-else role="status" :class="{ bad51: error }">
      {{
        error ||
        notice ||
        (busy
          ? "正在获取最新状态…"
          : "仅记录异常及处置过程，现场业务请在对应模块办理。")
      }}
    </p>
    <template v-if="!offline">
      <p v-if="data?.interrupted" class="bad51" role="alert">
        本节点采集中断或超时，请检查后台日志。下方历史不能代表当前服务状态。
      </p>
      <p v-else-if="data && !data.sampled">
        本节点正在等待首次检测，可点击“立即检测”。
      </p>
      <p v-if="rollout" class="riskGuide">
        放线人先收站内信。持续 10 分钟通知批次审批人，30 分钟通知本厂启用管理员。认领不重置计时，恢复后停止升级。回退请到「灰度投产」办理。
      </p>
      <div v-if="data" class="figures51">
        <div
          v-for="[label, key, icon] in cards"
          :key="key"
          :class="{ danger51: key === 'critical' && data.counts[key] }"
        >
          <component :is="icon" :size="19" /><span>{{ label }}</span
          ><strong>{{ data.counts[key] }}</strong>
        </div>
      </div>
      <form class="bar51" @submit.prevent="filter">
        <select
          aria-label="工单状态"
          :disabled="busy"
          v-model="tab"
          @change="filter"
        >
          <option v-for="t in tabs">{{ t }}</option>
        </select>
        <select
          aria-label="严重程度"
          :disabled="busy"
          v-model="severity"
          @change="filter"
        >
          <option value="">全部级别</option>
          <option>严重</option>
          <option>关注</option>
        </select>
        <input
          type="search"
          aria-label="搜索告警"
          placeholder="编号、告警名称或责任人"
          :disabled="busy"
          v-model="search"
          maxlength="60"
        />
        <button class="btn" :disabled="busy">查询</button>
        <small v-if="data"
          >更新于 {{ date(data.checked) }} ·
          {{ detail ? "详情模式请手动刷新" : "列表自动刷新" }}</small
        >
      </form>
      <div v-if="data" class="split51">
        <div>
          <div class="cases51">
            <button
              v-for="r in data.rows"
              :key="r.id"
              :aria-pressed="r.id === selected"
              :disabled="busy"
              @click="load(r.id)"
            >
              <span class="head51"
                ><b>{{ r.title }}</b
                ><span
                  class="label51"
                  :class="{ red51: r.active && r.severity === '严重' }"
                  >{{ r.active ? r.severity : "已恢复" }}</span
                ></span
              >
              <span class="head51"
                ><small>#{{ r.id }} · {{ date(r.started) }}</small
                ><small>{{ r.owner || "未指派" }} · {{ r.state }}</small></span
              >
              <small v-if="r.risk" class="riskLine">
                放线 {{ r.risk.operator_login }} · {{ ['首报','一级升级','二级升级'][r.risk.stage] || '待通知' }}
                <template v-if="r.active && r.risk.next_due"> · 下次 {{ date(r.risk.next_due) }}</template>
              </small>
            </button>
            <p v-if="!data.rows.length">当前筛选下暂无工单</p>
          </div>
          <div class="bar51" v-if="page.length > 1 || data.more">
            <button
              class="btn"
              :disabled="busy || page.length === 1"
              @click="turn(false)"
            >
              上一页</button
            >第 {{ page.length }} 页
            <button
              class="btn"
              :disabled="busy || !data.more"
              @click="turn(true)"
            >
              下一页
            </button>
          </div>
        </div>
        <div v-if="detail" class="detail51">
          <div class="head51">
            <h3>#{{ detail.id }} {{ detail.title }}</h3>
            <button class="link" :disabled="busy" @click="load(0)">
              关闭详情
            </button>
          </div>
          <div class="bar51">
            <span class="label51" :class="{ red51: detail.active }">{{
              detail.active ? "异常持续" : "信号已恢复"
            }}</span
            ><b>{{ detail.state }}</b
            ><span>{{ detail.owner || "未指派" }}</span>
          </div>
          <p>触发时记录 · {{ detail.detail }}</p>
          <small
            >首次触发 {{ date(detail.started) }} · v{{ detail.release }}
            <template v-if="detail.recovered">
              · 恢复 {{ date(detail.recovered) }}</template
            ></small
          >
          <RolloutTimeline v-if="detail.risk" :risk="detail.risk" :active="detail.active" />
          <div v-if="actions.length" class="editor51">
            <label for="opsNote51">处理说明或证据编号</label>
            <textarea
              id="opsNote51"
              v-model="note"
              rows="2"
              :disabled="busy || stale"
              maxlength="300"
              placeholder="填写 4 至 300 字，勿录入口令等敏感信息"
            />
            <div class="bar51">
              <button
                v-for="act in actions"
                :class="act === '退回' ? 'btn' : 'primary'"
                :disabled="
                  busy ||
                  stale ||
                  note.trim().length < 4 ||
                  (act === '复核关闭' && detail.active)
                "
                @click="load(selected, 'submit', act)"
              >
                {{ act }}
              </button>
            </div>
            <small v-if="detail.active && detail.state === '待复核'"
              >告警源尚未恢复，暂不能关闭。处理后请立即检测。</small
            >
          </div>
          <p v-else-if="detail.state === '待复核'">
            请由另一位管理员独立复核。
          </p>
          <h3>处置记录</h3>
          <div class="event51" v-for="h in detail.history" :key="h.revision">
            <div class="head51">
              <b>{{ h.action }} · {{ h.actor }}</b
              ><small>{{ date(h.created) }}</small>
            </div>
            <p>{{ h.note }}</p>
            <small
              >{{ h.state }} · {{ h.owner || "未指派" }} ·
              {{ h.active ? "异常" : "已恢复" }}
              <template v-if="['首次触发', '再次触发'].includes(h.action)">
                · {{ h.detail }}</template
              ></small
            >
          </div>
          <button
            class="btn"
            v-if="detail.more"
            :disabled="busy"
            @click="load(selected, 'more')"
          >
            加载更早记录
          </button>
        </div>
        <div v-else class="blank51">
          <Inbox :size="32" /><b>选择工单查看处置记录</b
          ><span>认领 → 提交处理 → 独立复核</span
          ><span>信号恢复后仍需复核，历史可从已关闭列表查看。</span>
        </div>
      </div>
    </template>
  </section>
</template>

<style scoped>
.riskGuide {
  border-left: 3px solid #148178;
  padding: 10px 12px;
  background: #edf8f6;
}
.riskLine { display: block; margin-top: 6px; overflow-wrap: anywhere; }
.ops51 {
  font-size: 14px;
  color: #19354a;
}
.head51,
.bar51 {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}
.head51 {
  justify-content: space-between;
}
.bar51 {
  margin: 12px 0;
}
.ops51 small,
.ops51 p {
  color: #50677a;
  font-size: 13px;
  line-height: 1.6;
}
.ops51 p {
  margin: 9px 0;
}
.ops51 h3 {
  font-size: 16px;
  margin: 10px 0;
}
.ops51 .bad51 {
  color: #a3351f;
}
.figures51 {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 10px;
}
.figures51 > div {
  background: #f2f7fa;
  border-radius: 12px;
  padding: 14px;
  display: grid;
  align-items: center;
  grid-template-columns: auto 1fr auto;
  gap: 8px;
  color: #37546a;
}
.figures51 strong {
  font-size: 24px;
  font-variant-numeric: tabular-nums;
}
.figures51 .danger51,
.ops51 .red51 {
  background: #fff0ea;
  color: #ac401e;
}
.bar51 select,
.bar51 input {
  width: auto;
  max-width: 100%;
}
.split51 {
  display: grid;
  grid-template-columns: minmax(280px, 2fr) minmax(0, 3fr);
  gap: 18px;
}
.cases51 {
  display: grid;
  gap: 8px;
  max-height: 620px;
  overflow: auto;
}
.cases51 button {
  display: grid;
  background: white;
  text-align: left;
  gap: 10px;
  height: auto;
  padding: 14px;
  border: 1px solid #d9e5ec;
  color: #19354a;
  border-radius: 10px;
  white-space: normal;
  cursor: pointer;
}
.cases51 button[aria-pressed="true"],
.cases51 button:hover {
  background: #effaf7;
  border-color: #1d8978;
}
.label51 {
  display: inline-flex;
  color: #286458;
  background: #e4f3ed;
  border-radius: 6px;
  padding: 4px 8px;
  font-size: 12px;
}
.detail51,
.blank51 {
  border: 1px solid #dbe7ee;
  border-radius: 12px;
  padding: 16px;
  overflow-wrap: anywhere;
  min-width: 0;
}
.blank51 {
  display: grid;
  justify-items: center;
  text-align: center;
  align-content: center;
  gap: 10px;
  min-height: 220px;
  color: #5a7285;
}
.editor51 {
  margin: 16px 0;
  background: #f4f8fa;
  padding: 12px;
  border-radius: 10px;
}
.editor51 label {
  display: block;
  font-weight: 600;
}
.editor51 textarea {
  width: 100%;
  margin-top: 8px;
  resize: vertical;
}
.event51 {
  padding: 6px 0 14px 16px;
  border-left: 2px solid #cce5df;
  position: relative;
}
.event51::before {
  content: "";
  position: absolute;
  left: -5px;
  top: 11px;
  width: 8px;
  height: 8px;
  background: #138370;
  border-radius: 50%;
}
.event51 p {
  color: #19354a;
  margin: 4px 0;
}
@media (max-width: 1100px) {
  .figures51 {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}
@media (max-width: 820px) {
  .split51 {
    grid-template-columns: minmax(0, 1fr);
  }
  .cases51 {
    max-height: 210px;
  }
  .figures51 > div {
    grid-template-columns: 1fr auto;
    padding: 10px;
    font-size: 12px;
  }
  .figures51 svg {
    display: none;
  }
  .figures51 strong {
    font-size: 20px;
  }
  .detail51 {
    padding: 10px;
  }
}
</style>
