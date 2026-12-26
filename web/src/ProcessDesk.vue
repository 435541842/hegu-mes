<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { request, terminal, date, type Row } from "./api";
import {
  RefreshCw,
  GitBranch,
  ClipboardList,
  AlertTriangle,
} from "lucide-vue-next";
import IndustryActivation from "./IndustryActivation.vue";
import IndustryBatch from "./IndustryBatch.vue";
import BulkStock from "./BulkStock.vue";
const bulk = ref(false);
import ProcessDesigner from "./ProcessDesigner.vue";
const props = defineProps<{
  onsite: boolean;
  offline: boolean;
  device: string;
  initial: string;
}>();
const data = ref<Row>({}),
  busy = ref(false),
  error = ref(""),
  message = ref("");
const batch = ref(props.initial),
  search = ref(batch.value),
  line = ref(0),
  product = ref(""),
  query = ref(""),
  design = ref(false);
const note = ref(""),
  values = ref<string[]>([]),
  current = computed(() => data.value.current),
  rights = computed(() => data.value.permissions || {});
const active = computed(
  () => current.value?.status === "生产中" && current.value.state !== "已完成",
);
const recordable = computed(
  () => active.value && current.value.state !== "待开始",
);
const blocked = computed(() =>
  ["超限", "待复核"].includes(current.value?.state),
);
const editable = computed(() => props.onsite && !props.offline && !busy.value);
const wrongDevice = computed(
  () =>
    !!current.value?.stage.device &&
    current.value.stage.device !== props.device,
);
const records = ref<Row[]>([]);
let sequence = 0;
async function read(before = 0) {
  const key = ++sequence;
  if (props.offline) return;
  busy.value = true;
  error.value = "";
  const params = new URLSearchParams({
    line: String(line.value),
    product: product.value,
    batch: design.value ? "" : batch.value,
    q: query.value,
    before: String(before),
  });
  try {
    const result = await request("process?" + params);
    if (key !== sequence) return;
    if (before && result.current?.revision === current.value?.revision) {
      records.value.push(...result.current.records);
      return;
    }
    data.value = result;
    records.value = result.current?.records || [];
    values.value = current.value?.stage.limits.map(() => "") || [];
    note.value = "";
  } catch (e: any) {
    if (key === sequence) {
      data.value = {};
      error.value = e.message;
    }
  } finally {
    if (key === sequence) busy.value = false;
  }
}
function reset() {
  batch.value = search.value = product.value = query.value = message.value = "";
  return read();
}
function open(code: string) {
  batch.value = search.value = code.trim();
  message.value = "";
  return read();
}
function select(code: string, id = line.value) {
  line.value = id;
  product.value = code;
  message.value = "";
  return read();
}
async function save(path: string, body: Row) {
  if (busy.value || props.offline) return;
  const key = ++sequence;
  error.value = message.value = "";
  busy.value = true;
  try {
    const saved = await request("process/" + path, {
      id: crypto.randomUUID(),
      factory: data.value.factory,
      ...body,
    });
    if (sequence !== key) return;
    message.value =
      path === "industry"
        ? "行业方案已" + saved.state
        : path !== "routes"
          ? "已登记 · " + saved.state
          : "路线已" + saved.state;
    await read();
  } catch (e: any) {
    if (key === sequence) error.value = e.message;
  } finally {
    if (key === sequence) busy.value = false;
  }
}
function step(action: string) {
  if (!editable.value) return;
  save("steps", {
    action,
    batch: current.value.batch,
    revision: current.value.revision,
    device: props.device,
    terminal,
    note: note.value.trim(),
    values: action === "记录" ? values.value.map((s) => s.trim()) : undefined,
  });
}
watch(
  () => props.offline,
  (offline) => {
    ++sequence;
    data.value = {};
    records.value = [];
    busy.value = false;
    message.value = error.value = "";
    if (!offline) read();
  },
  { immediate: true },
);
</script>

<template>
  <section class="process" aria-label="工艺路线">
    <div class="strip">
      <button
        :class="design || bulk ? 'btn' : 'primary'"
        :disabled="busy"
        @click="
          bulk = false;
          design = false;
          line = 0;
          reset();
        "
      >
        <ClipboardList :size="16" />工序执行
      </button>
      <button
        v-if="rights.edit || rights.publish"
        :class="design ? 'primary' : 'btn'"
        :disabled="busy"
        @click="
          bulk = false;
          design = true;
          line = 0;
          reset();
        "
      >
        <GitBranch :size="16" />路线管理
      </button>
      <button
        :class="bulk ? 'primary' : 'btn'"
        :disabled="busy || offline"
        @click="
          bulk = true;
          design = false;
          message = error = '';
        "
      >
        料体库存
      </button>
      <button
        v-if="!bulk"
        class="btn"
        :disabled="busy || offline"
        @click="
          message = '';
          read();
        "
      >
        <RefreshCw :size="15" />刷新
      </button>
      <span class="muted" v-if="!design">{{
        onsite ? "当前设备 " + device : "远程只读"
      }}</span>
    </div>
    <p class="warning" v-if="offline">
      当前离线。已授权的投料和报工可继续，工序流转与参数登记需联网。
    </p>
    <p role="alert" class="warning" v-if="error">{{ error }}</p>
    <p role="status" :class="blocked ? 'warning' : 'success'" v-if="message">
      {{ message }}
    </p>
    <BulkStock
      v-if="!offline && bulk"
      :onsite="onsite"
      @open="
        (code) => {
          bulk = false;
          line = 0;
          open(code);
        }
      "
    />
    <template v-else-if="!offline && data.lines">
      <fieldset :disabled="busy" class="strip panel">
        <label
          >产线<select aria-label="产线" v-model="line" @change="reset()">
            <option :value="0">
              {{ design ? "请选择产线" : "全部授权产线" }}
            </option>
            <option v-for="l in data.lines" :key="l.id" :value="l.id">
              {{ l.id }} · {{ l.name }}
            </option>
          </select></label
        >
        <template v-if="design">
          <label
            >产品检索<input
              v-model="query"
              placeholder="产品编码或名称"
              @keyup.enter="select('')"
          /></label>
          <button class="btn" @click="select('')">查询产品</button>
          <label
            >产品<select
              aria-label="产品"
              v-model="product"
              @change="select(product)"
            >
              <option value="">选择产品</option>
              <option v-for="p in data.products" :key="p.code" :value="p.code">
                {{ p.code }} · {{ p.name }}
              </option>
            </select></label
          >
        </template>
        <template v-else>
          <label
            >批次号<input
              v-model="search"
              placeholder="批号、样品号或容器编号"
              @keyup.enter="open(search)"
          /></label>
          <button class="btn" @click="open(search)">查询批次</button>
        </template>
      </fieldset>
      <template v-if="design">
        <div class="strip" v-if="data.pending.length">
          待审批
          <button
            class="btn"
            v-for="item in data.pending"
            :key="item.line + ':' + item.product"
            :disabled="busy"
            @click="select(item.product, item.line)"
          >
            {{ item.line }} 号线 · {{ item.product }} V{{ item.version
            }}{{ item.retire ? " 停用" : "" }}
          </button>
        </div>
        <div class="strip" v-if="data.activations?.length">
          行业待审批
          <button
            class="btn"
            v-for="x in data.activations"
            :key="x.line + ':' + x.product"
            :disabled="busy"
            @click="select(x.product, x.line)"
          >
            {{ x.line }} 号线 · {{ x.product }} · {{ x.actor }}
          </button>
        </div>
        <IndustryActivation
          v-if="data.activation && line && product"
          :key="line + ':' + product + ':' + data.activation.latest?.revision"
          :info="data.activation"
          :actor="data.actor"
          :rights="rights"
          :busy="busy"
          @save="(body) => save('industry', { ...body, line, product })"
        />
        <ProcessDesigner
          v-if="data.design && line && product"
          :key="
            line + ':' + product + ':' + (data.design.latest?.revision || 0)
          "
          :info="data.design"
          :rights="rights"
          :busy="busy"
          :actor="data.actor"
          :stations="data.lines.find((l: Row) => l.id === line)?.stations || ''"
          @save="(body) => save('routes', { ...body, line, product })"
        />
        <p v-else>
          选择产线与产品，查看生效版本或提交新路线。仅新开批次应用已发布的版本。
        </p>
      </template>
      <div v-else class="layout">
        <div class="panel worklist">
          <h3>在产批次 · {{ data.work.length }}</h3>
          <p v-if="!data.work.length">暂无绑定工艺路线的在产批次</p>
          <button
            v-for="b in data.work"
            :key="b.batch"
            :disabled="busy"
            class="item"
            :aria-pressed="b.batch === batch"
            @click="open(b.batch)"
          >
            <strong>{{ b.batch }}</strong
            ><span>{{ b.line }} 号线 · {{ b.product }} · V{{ b.version }}</span>
            <span :class="{ danger: ['超限', '待复核'].includes(b.state) }"
              >{{ b.position }}. {{ b.step }} · {{ b.state }}</span
            >
          </button>
        </div>
        <div class="route-detail" v-if="current">
          <IndustryBatch
            v-if="current.industry"
            :key="
              current.batch +
              ':' +
              current.revision +
              ':' +
              current.industry.logs?.length
            "
            :current="current"
            :busy="busy"
            :device="device"
            :allowed="active && onsite && rights.run && !wrongDevice"
            @save="(body) => save('clearance', body)"
          />
          <section class="panel">
            <div class="strip">
              <h3>{{ current.route.name }} · V{{ current.version }}</h3>
              <span>{{ current.batch }} · {{ current.status }}</span>
            </div>
            <ol>
              <li
                v-for="(s, i) in current.route.steps"
                :key="s.name"
                :class="{
                  here: Number(i) + 1 === current.position,
                  done:
                    Number(i) + 1 < current.position ||
                    current.state === '已完成',
                }"
              >
                {{ Number(i) + 1 }}. {{ s.name }}
              </li>
            </ol>
            <h3>{{ current.stage.name }} · {{ current.state }}</h3>
            <p>
              {{ current.stage.mode }}　{{
                current.stage.device || "本线任意设备"
              }}　最短 {{ current.stage.minimumSeconds }} 秒
              <span v-if="current.started">
                · 开始于 {{ date(current.started) }}</span
              >
            </p>
            <p class="warning" v-if="blocked">
              <AlertTriangle :size="15" />
              {{
                current.state === "超限"
                  ? "存在超限参数，暂停流转。请核查原因并完整复测。"
                  : "复测已合格。须由未参与本工序测量的管理员或授权生产主管复核。"
              }}
            </p>
            <p class="warning" v-if="current.outstanding">
              尚有离线授权未结，请完成补传与核账后再流转。
            </p>
            <p v-if="active && wrongDevice && rights.run" class="warning">
              请在 {{ current.stage.device }} 操作此工序。
            </p>
            <div
              class="reading"
              v-for="(x, k) in current.stage.limits"
              :key="x.name"
            >
              <div>
                <strong>{{ x.name }} · {{ x.unit }}</strong
                ><br />目标 {{ x.target }}　范围 {{ x.min }} ～ {{ x.max }}
              </div>
              <input
                v-if="recordable && rights.run && onsite"
                :disabled="!editable || wrongDevice"
                v-model="values[Number(k)]"
                :aria-label="x.name + '实测值'"
                inputmode="decimal"
                placeholder="实测值"
              />
            </div>
            <template
              v-if="
                active &&
                onsite &&
                (rights.run || (rights.review && current.state === '待复核'))
              "
            >
              <label
                >操作说明<input
                  v-model="note"
                  maxlength="300"
                  :disabled="busy"
                  placeholder="至少 4 字，异常时注明原因及措施"
              /></label>
              <fieldset
                class="strip"
                :disabled="!editable || note.trim().length < 4"
              >
                <template v-if="rights.run && !wrongDevice">
                  <button
                    v-if="!recordable"
                    class="primary"
                    :disabled="
                      !!current.industry &&
                      (!current.industry.vessel ||
                        (current.stage.name === '灌装' &&
                          (current.industry.bulk_phase !== '终审通过' ||
                            current.industry.managed?.expired ||
                            current.industry.managed?.issued === 0)))
                    "
                    @click="step('开始')"
                  >
                    开始工序
                  </button>
                  <button
                    v-else
                    class="primary"
                    :disabled="values.some((v) => !v.trim())"
                    @click="step('记录')"
                  >
                    {{ blocked ? "提交复测" : "登记参数" }}
                  </button>
                  <button
                    v-if="['合格', '已复核'].includes(current.state)"
                    class="btn"
                    :disabled="
                      (current.industry &&
                        current.stage.name === '灌装' &&
                        !current.industry.first_ok) ||
                      current.outstanding ||
                      values.some((v) => v.trim())
                    "
                    @click="step('完成')"
                  >
                    完成工序
                  </button>
                </template>
                <template
                  v-if="
                    current.state === '待复核' &&
                    rights.review &&
                    current.independent
                  "
                >
                  <button class="primary" @click="step('复核')">复核通过</button
                  ><button class="btn" @click="step('退回')">退回复测</button>
                </template>
              </fieldset>
            </template>
          </section>
          <section class="panel">
            <h3>工序履历 · {{ current.revision }}</h3>
            <article v-for="r in records" :key="r.revision">
              <b
                >#{{ r.revision }} {{ current.route.steps[r.step - 1].name }} ·
                {{ r.action }} → {{ r.state }}</b
              >
              <p class="muted">
                {{ date(r.created) }} · {{ r.actor }} · {{ r.device }} ·
                {{ r.note }}
              </p>
              <span
                v-for="x in r.readings"
                :key="x.name"
                :class="{ danger: !x.passed }"
                >{{ x.name }} {{ x.value }} {{ x.unit }}（{{ x.min }} ～
                {{ x.max }}）{{ x.passed ? "合格" : "超限" }}　</span
              >
            </article>
            <button
              v-if="records.length && records[records.length - 1].revision > 1"
              class="btn"
              :disabled="busy"
              @click="read(records[records.length - 1].revision)"
            >
              加载更早记录
            </button>
          </section>
        </div>
        <div class="panel" v-else>
          {{
            batch
              ? "该批次未绑定工艺路线或不在当前范围内。"
              : "选择在产批次查看工序和参数。未绑定路线的批次沿用原流程。"
          }}
        </div>
      </div>
    </template>
  </section>
</template>

<style scoped>
.process,
.route-detail {
  display: grid;
  gap: 14px;
  min-width: 0;
  grid-template-columns: minmax(0, 1fr);
  overflow-wrap: anywhere;
}
.process :deep(.panel) {
  margin: 0;
  min-width: 0;
  padding: 18px;
  border-radius: 12px;
  background: white;
  box-shadow: 0 1px 4px #15395812;
}
.process :deep(fieldset) {
  border: 0;
  margin: 0;
  min-width: 0;
}
.process :deep(.strip) {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}
.process :deep(label) {
  display: grid;
  gap: 5px;
  min-width: 0;
  max-width: 100%;
}
.process :deep(input),
.process :deep(select) {
  max-width: 100%;
  min-width: 0;
  width: 100%;
}
.process :deep(h3) {
  margin: 0 0 8px;
}
.layout {
  display: grid;
  grid-template-columns: minmax(220px, 26%) minmax(0, 1fr);
  gap: 14px;
  align-items: start;
}
.worklist {
  max-height: 68vh;
  overflow: auto;
}
.item {
  display: grid;
  gap: 6px;
  width: 100%;
  padding: 12px;
  border: 1px solid #dce5eb;
  border-radius: 9px;
  background: white;
  text-align: left;
  margin-top: 8px;
  color: #36536a;
}
.item[aria-pressed="true"],
.here {
  background: #e3f4f5;
  border-color: #148481;
  color: #07625f;
}
ol {
  padding: 0;
  display: flex;
  list-style: none;
  gap: 6px;
  flex-wrap: wrap;
  margin: 14px 0 20px;
}
li {
  background: #eef2f7;
  padding: 8px 12px;
  border-radius: 6px;
}
.here {
  box-shadow: inset 0 -3px #168987;
}
.done,
.success {
  color: #076650;
  background: #e4f6ef;
}
.reading,
article {
  border-top: 1px solid #dee6eb;
  padding: 12px 0;
  line-height: 1.6;
}
.reading {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(90px, 30%);
  align-items: center;
  gap: 10px;
}
.warning,
.success {
  margin: 10px 0;
  border-radius: 8px;
  padding: 12px;
}
.warning {
  background: #fff0df;
}
.warning,
.danger {
  color: #98390e;
}
.muted {
  color: #52687a;
  font-size: 13px;
  margin: 4px 0;
}
@media (max-width: 800px) {
  .layout {
    grid-template-columns: minmax(0, 1fr);
  }
  .worklist {
    max-height: 225px;
  }
  .process :deep(.panel) {
    padding: 12px;
  }
  .process :deep(label) {
    flex: 1 1 150px;
  }
}
</style>
