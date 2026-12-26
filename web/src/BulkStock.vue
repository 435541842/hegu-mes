<script setup lang="ts">
import { computed, ref, onMounted } from "vue";
import { date, request, type Row } from "./api";
import { RefreshCw, Search, Boxes } from "lucide-vue-next";
const props = defineProps<{ onsite: boolean }>();
const emit = defineEmits<{ open: [string] }>();
const data = ref<Row>({}),
  q = ref(""),
  source = ref(""),
  page = ref(0),
  busy = ref(false),
  error = ref(""),
  message = ref("");
const detail = computed(() => data.value.detail);
const history = ref<Row[]>([]),
  more = ref(false);
const action = ref(""),
  note = ref(""),
  vessel = ref(""),
  dest = ref(""),
  target = ref(""),
  kg = ref<number>(),
  minutes = ref<number>(),
  ticket = ref("");
const approval = computed(() =>
  ["批准报损", "驳回报损", "批准延期"].includes(action.value),
);
const timed = computed(() => ["入库", "批准延期"].includes(action.value));
const transfer = computed(() => ["领用", "退回"].includes(action.value));
const blocked = computed(
  () =>
    detail.value?.expired ||
    detail.value?.bulk_phase !== "终审通过" ||
    detail.value?.recalled,
);
const labels: Row = {
  stored: "在库",
  held: "待审占用",
  remaining: "线边余量",
  used: "已灌装",
  lost: "已报损",
  difference: "平衡差额",
};
const confirmable = computed(
  () =>
    note.value.trim().length >= 4 &&
    (timed.value
      ? Number(minutes.value) > 0
      : approval.value ||
        action.value === "料体完工" ||
        (vessel.value &&
          Number(kg.value) > 0 &&
          (!transfer.value || target.value) &&
          (action.value !== "分装" || dest.value))),
);
function choose(a: string, id = "") {
  action.value = a;
  ticket.value = id;
  note.value = dest.value = target.value = "";
  kg.value = minutes.value = undefined;
  vessel.value = detail.value?.bins[0]?.vessel || "";
}
async function load(batch = source.value, p = page.value, before = 0) {
  if (busy.value) return;
  busy.value = true;
  error.value = "";
  try {
    const out = await request(
      "process/bulk?" +
        new URLSearchParams({
          batch,
          page: String(p),
          q: q.value,
          before: String(before),
        }),
    );
    if (before && detail.value.revision !== out.detail?.revision)
      throw new Error("库存有更新，请刷新后查看");
    data.value = out;
    page.value = p;
    source.value = batch;
    const list = out.detail?.history || [];
    history.value = [...(before ? history.value : []), ...list.slice(0, 30)];
    more.value = list.length > 30;
    if (!before) choose("");
  } catch (e: any) {
    error.value = e.message;
  } finally {
    busy.value = false;
  }
}
async function save() {
  if (busy.value || !props.onsite || !confirmable.value) return;
  busy.value = true;
  error.value = message.value = "";
  const r: Row = {
    id: crypto.randomUUID(),
    factory: data.value.factory,
    source: source.value,
    revision: detail.value.revision,
    action: action.value,
    note: note.value.trim(),
  };
  if (timed.value) r.minutes = minutes.value;
  if (approval.value) r.request = ticket.value;
  if (!timed.value && !approval.value && action.value !== "料体完工") {
    r.kg = kg.value;
    r.vessel = vessel.value;
    if (transfer.value) r.batch = target.value;
    if (action.value === "分装") r.destination = dest.value;
  }
  try {
    const out = await request("process/bulk", r);
    message.value = out.state + "已登记 · R" + out.revision;
    busy.value = false;
    await load();
  } catch (e: any) {
    error.value = e.message;
  } finally {
    busy.value = false;
  }
}
onMounted(() => load());
</script>
<template>
  <section class="stock81" aria-label="料体库存与核算">
    <div class="strip panel">
      <Boxes :size="20" /><strong>料体库存</strong>
      <input
        v-model.trim="q"
        aria-label="查询料体"
        maxlength="100"
        placeholder="料体批号、容器或产品编码"
        @keyup.enter="load('', 0)"
      />
      <button class="btn" :disabled="busy" @click="load('', 0)">
        <Search :size="15" />查询
      </button>
      <button class="btn" :disabled="busy" @click="load()">
        <RefreshCw :size="15" />刷新
      </button>
      <span>{{ onsite ? "计量单位 kg" : "远程只读" }}</span>
    </div>
    <p v-if="error" role="alert" class="warning">{{ error }}</p>
    <p v-if="message" role="status" class="success">{{ message }}</p>
    <div class="grid81" v-if="data.rows">
      <section class="panel sources81" aria-label="料体批号列表">
        <h3>待入库与暂存记录</h3>
        <p v-if="!data.rows.length">
          暂无匹配料体。料体终审通过后，在灌装开始前可选择转入暂存。
        </p>
        <button
          v-for="x in data.rows.slice(0, 20)"
          :key="x.batch"
          class="record"
          :disabled="busy"
          :aria-pressed="source === x.batch"
          @click="
            message = '';
            load(x.batch);
          "
        >
          <b>{{ x.bulk }}</b>
          <span>{{ x.line }} 号线 · {{ x.product }} · {{ x.vessel }}</span>
          <strong :class="{ danger: ['已到期', '隔离'].includes(x.status) }">{{
            x.status
          }}</strong>
          <small v-if="x.deadline">截止 {{ date(x.deadline) }}</small>
        </button>
        <div class="strip" v-if="page || data.rows.length > 20">
          <button
            class="btn"
            :disabled="busy || !page"
            @click="load('', page - 1)"
          >
            上一页</button
          >{{ page + 1
          }}<button
            class="btn"
            :disabled="busy || data.rows.length <= 20"
            @click="load('', page + 1)"
          >
            下一页
          </button>
        </div>
      </section>
      <div class="panel" v-if="!detail">
        <h3>选择左侧料体批号</h3>
        <p>
          按容器查看库存、线边余量和损耗。未办理入库的批次仍可按原流程直接灌装。
        </p>
        <p>
          跨线领用前，目标线须完成同产品、同配方批次的清场，且尚未开始工序或领原料。一个成品批次只能使用同一料体批号。
        </p>
      </div>
      <div class="detail81" v-else>
        <section class="panel">
          <div class="strip">
            <h3>{{ detail.bulk }}</h3>
            <button class="link" @click="emit('open', detail.batch)">
              来源工艺 ↗</button
            ><b>R{{ detail.revision }}</b>
          </div>
          <p>
            {{ detail.line }} 号线 · {{ detail.product }} · 料体检验
            {{ detail.bulk_code }} · {{ detail.bulk_phase }}
          </p>
          <template v-if="detail.balance">
            <p>
              入库 {{ detail.kg }} kg · 每箱 {{ detail.case_kg }} kg · 配制完成
              {{ date(detail.made) }}
            </p>
            <div class="tiles">
              <div v-for="(name, k) in labels" :key="k">
                <small>{{ name }}</small
                ><b
                  :class="{
                    danger: k === 'difference' && detail.balance[k] !== 0,
                  }"
                  >{{ detail.balance[k] }}</b
                >
              </div>
            </div>
            <p :class="blocked ? 'warning' : 'success'">
              暂存截止 {{ date(detail.deadline) }} ·
              {{ blocked ? "停止使用，余料隔离回库" : "有效期内" }}
            </p>
            <p v-if="detail.expired">
              {{
                detail.pending
                  ? "到期复检 " + detail.code + " · " + detail.phase
                  : "请在「专项质检 → 登记样品」选择到期复检，完成后由未参与复检的人员批准延期。"
              }}
            </p>
            <h4>分装容器</h4>
            <div class="row" v-for="x in detail.bins" :key="x.vessel">
              <b>{{ x.vessel }}</b
              ><span>在库 {{ x.kg }}</span
              ><span>占用 {{ x.held }}</span
              ><span
                >可用
                {{ blocked ? 0 : Number((x.kg - x.held).toFixed(9)) }}</span
              >
            </div>
          </template>
          <p v-else>
            原容器 {{ detail.vessel }} · 投料
            {{
              detail.target
            }}
            kg。暂存从进入灌装待开始时计时。转入库存后，本线也须领用才能灌装。
          </p>
          <fieldset v-if="onsite" :disabled="busy">
            <div class="strip">
              <button
                v-if="!detail.kg && data.stock"
                class="primary"
                @click="choose('入库')"
              >
                转入库存
              </button>
              <template v-if="detail.kg && data.stock">
                <button
                  v-for="a in ['分装', '领用', '退回', '申请报损']"
                  :key="a"
                  :disabled="blocked && ['分装', '领用'].includes(a)"
                  :class="a === action ? 'primary' : 'btn'"
                  @click="choose(a)"
                >
                  {{ a }}
                </button>
              </template>
              <button
                class="btn"
                v-if="
                  data.review &&
                  detail.kg &&
                  detail.state === '生产中' &&
                  detail.progress === '待开始' &&
                  detail.step === '灌装'
                "
                @click="choose('料体完工')"
              >
                料体完工
              </button>
              <button
                class="btn"
                v-if="
                  data.approve && detail.expired && detail.phase === '终审通过'
                "
                @click="choose('批准延期', detail.pending)"
              >
                批准延期
              </button>
            </div>
            <div class="row" v-for="x in detail.losses" :key="x.operation">
              <span
                >{{ x.actor }} 申请报损 · {{ x.vessel }} · {{ x.kg }} kg ·
                {{ x.note }}</span
              >
              <template v-if="data.approve && x.actor !== data.actor"
                ><button class="btn" @click="choose('批准报损', x.operation)">
                  批准报损</button
                ><button class="btn" @click="choose('驳回报损', x.operation)">
                  驳回
                </button></template
              >
            </div>
            <div v-if="action" class="editor">
              <b>{{ action }} · {{ detail.bulk }}</b>
              <p v-if="action === '料体完工'">
                结束来源工单，保留库存供其他批次领用。本批将不再灌装。
              </p>
              <p v-if="approval && !timed">
                {{
                  detail.losses.find((x: Row) => x.operation === ticket)?.vessel
                }}
                ·
                {{
                  detail.losses.find((x: Row) => x.operation === ticket)?.kg
                }}
                kg
              </p>
              <label v-if="timed"
                >{{ action === "入库" ? "暂存" : "延期" }}分钟数<input
                  type="number"
                  min="1"
                  max="525600"
                  v-model.number="minutes"
              /></label>
              <template v-else-if="!approval && action !== '料体完工'">
                <label
                  >来源容器<select v-model="vessel">
                    <option
                      v-for="x in detail.bins"
                      :key="x.vessel"
                      :value="x.vessel"
                    >
                      {{ x.vessel }} · 库存 {{ x.kg }}
                    </option>
                  </select></label
                >
                <label v-if="action === '分装'"
                  >新容器编号<input v-model.trim="dest" maxlength="60"
                /></label>
                <label v-if="transfer"
                  >生产批次<select v-model="target">
                    <option value="">请选择批次</option>
                    <option
                      v-for="t in action === '领用'
                        ? detail.targets
                        : detail.uses.filter((x: Row) => x.remaining > 0)"
                      :key="t.batch"
                      :value="t.batch"
                    >
                      {{ t.line }} 号线 · {{ t.batch }}
                    </option>
                  </select></label
                >
                <label
                  >数量（kg）<input
                    type="number"
                    step="any"
                    min="0"
                    v-model.number="kg"
                /></label>
              </template>
              <label
                >操作说明<input
                  v-model="note"
                  maxlength="300"
                  placeholder="至少 4 字，填写依据或单据编号"
              /></label>
              <div class="strip">
                <button class="primary" :disabled="!confirmable" @click="save">
                  确认{{ action }}</button
                ><button class="btn" @click="choose('')">取消</button>
              </div>
            </div>
          </fieldset>
        </section>
        <section class="panel" v-if="detail.kg">
          <h3>分批灌装</h3>
          <div class="row" v-for="u in detail.uses" :key="u.batch">
            <button class="link" @click="emit('open', u.batch)">
              {{ u.line }} 号线 · {{ u.batch }}</button
            ><span>净领 {{ u.issued }}</span
            ><span>灌装 {{ u.used }}</span
            ><span>余量 {{ u.remaining }}</span>
          </div>
          <h3>收发与审批记录</h3>
          <div v-for="r in history" :key="r.revision" class="event">
            <b
              >R{{ r.revision }} · {{ r.action }} · {{ r.vessel
              }}{{ r.destination ? " → " + r.destination : "" }} ·
              {{ r.kg }} kg</b
            >
            <span
              >{{ r.batch || r.sample }}
              {{ r.until_at ? "新期限 " + date(r.until_at) : "" }}</span
            >
            <small>{{ date(r.created) }} · {{ r.actor }} · {{ r.note }}</small>
          </div>
          <button
            v-if="more"
            class="btn"
            :disabled="busy"
            @click="load(source, page, history.at(-1)?.revision)"
          >
            更多记录
          </button>
        </section>
      </div>
    </div>
  </section>
</template>
<style scoped>
.stock81,
.detail81,
.event,
.editor,
.record {
  display: grid;
  gap: 12px;
  min-width: 0;
  grid-template-columns: minmax(0, 1fr);
}
.stock81 > .strip input {
  max-width: 300px;
  flex: 1 1 165px;
}
.grid81 {
  display: grid;
  grid-template-columns: minmax(235px, 27%) minmax(0, 1fr);
  align-items: start;
  gap: 14px;
}
.record {
  width: 100%;
  border: 1px solid #dae5e7;
  background: #fff;
  padding: 12px;
  color: #26465a;
  text-align: left;
  margin-bottom: 8px;
  border-radius: 9px;
  gap: 5px;
}
.record[aria-pressed="true"],
.editor,
.tiles div {
  background: #edf7f5;
  color: #105c56;
  border-color: #218579;
}
.tiles {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 7px;
}
.tiles div,
.editor {
  border-radius: 8px;
  padding: 12px;
}
.tiles b {
  display: block;
  font-size: 1.23rem;
  margin-top: 6px;
}
.row,
.event {
  padding: 10px 0;
  border-top: 1px solid #dbe7eb;
}
.row {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 9px;
  justify-content: space-between;
}
.event {
  gap: 4px;
}
small {
  color: #536776;
}
.danger {
  color: #ab3825;
}
fieldset {
  padding: 8px 0 0;
}
.editor {
  margin-top: 14px;
}
@media (max-width: 800px) {
  .grid81 {
    grid-template-columns: minmax(0, 1fr);
  }
  .sources81 {
    max-height: 270px;
    overflow: auto;
  }
  .tiles {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}
</style>
