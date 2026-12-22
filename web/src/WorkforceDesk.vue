<script setup lang="ts">
import { computed, ref, watch, onBeforeUnmount } from "vue";
import {
  RefreshCw,
  Plus,
  Download,
  Users,
  CalendarClock,
  ClipboardCheck,
} from "lucide-vue-next";
import { request, actions, date, fmt, type Row } from "./api";
import { download } from "./excel";
import WorkforceForm from "./WorkforceForm.vue";
const props = defineProps<{
  menu: string;
  device: string;
  session: Row;
  onsite: boolean;
  today: string;
  offline: boolean;
}>();
const emit = defineEmits(["toast", "reload"]);
const info: Row = {
  hr: [
    "员工与排班",
    "维护部门、工位资格和跨日班次。现场考勤仅限厂内联网登记。",
    {
      people: "员工档案",
      skills: "技能矩阵",
      roster: "排班考勤",
      history: "变更记录",
    },
  ],
  performance: [
    "班组绩效",
    "按生产日、产线和班次汇总已确认的有效报工。",
    { teams: "班组统计" },
  ],
  payroll: [
    "工资核算",
    "按生产日试算计时与计件工资。确认后保留明细快照。",
    {
      rates: "员工单价",
      changes: "单价历史",
      preview: "工资试算",
      statements: "已确认工资单",
    },
  ],
};
const [title, subtitle, tabs] = info[props.menu];
const section = ref(Object.keys(tabs)[0]),
  page = ref(0),
  data = ref<Row>({}),
  error = ref(""),
  busy = ref(false),
  query = ref(""),
  op = ref(""),
  row = ref<Row>({});
const lo = ref(props.today),
  hi = ref(props.today),
  period = ref<Row>({}),
  key = ref("");
const dated = computed(() =>
  ["roster", "history", "teams", "preview"].includes(section.value),
);
const show = computed(() => ["preview", "detail"].includes(section.value));
const pay = computed<Row[]>(() => data.value.details || data.value.rows || []);
const shown = computed(() =>
  pay.value.slice(page.value * 30, page.value * 30 + 30),
);
const sum = computed(
  () => pay.value.reduce((s, w) => s + Math.round(w.total * 100), 0) / 100,
);
const issues = computed(
  () =>
    pay.value.filter((w) => w.issue).length +
    (data.value.unmatched?.length || 0),
);
const may = (a: string) =>
  !props.offline &&
  (props.onsite || a !== "hrTime") &&
  (props.session.can
    ? props.session.can(a)
    : props.session.roleKey === "admin" ||
      (props.session.roleKey === "leader" &&
        ["hrTime", "hrSkill", "hrRoster"].includes(a)));
const price = (x: number) => "¥" + x.toFixed(2);
let seq = 0;
async function read(n = 0) {
  const id = ++seq;
  error.value = "";
  data.value = {};
  page.value = n;
  if (props.offline) {
    op.value = "";
    busy.value = false;
    return;
  }
  busy.value = true;
  const params = new URLSearchParams({
    section: section.value,
    key: key.value,
    page: String(n),
    q: query.value.trim(),
  });
  if (dated.value) {
    params.set("from", lo.value);
    params.set("to", hi.value);
    period.value = { from: lo.value, to: hi.value };
  }
  try {
    const res = await request(props.menu + "?" + params);
    if (seq === id) data.value = res;
  } catch (e: any) {
    if (seq === id) error.value = e.message;
  } finally {
    if (seq === id) busy.value = false;
  }
}
watch(
  () => props.offline,
  () => read(),
  { immediate: true },
);
onBeforeUnmount(() => seq++);
function go(name: string, id = "", q = "") {
  section.value = name;
  query.value = q;
  key.value = id;
  read();
}
function open(a: string, t: Row = {}) {
  if (!may(a)) return;
  row.value = t;
  op.value = a;
}
async function saved(id: string, day?: string) {
  const a = op.value;
  op.value = "";
  if (a === "hrExport") {
    try {
      const r = await request(
        "payroll?section=export&key=" + encodeURIComponent(id),
      );
      const rows = r.details.map(({ work: w, ...x }: Row) => [
        w.employee,
        w.name,
        w.department,
        w.day,
        w.shift,
        w.line,
        w.team,
        w.station,
        w.status,
        w.minutes,
        w.mode ?? "",
        w.hourly ?? "",
        w.piece ?? "",
        w.rateVersion ?? "",
        x.share,
        x.timePay,
        x.piecePay,
        x.total,
      ]);
      download("工资核算_" + r.begins + "_" + r.ends + "_V" + r.revision, [
        [
          "计薪期间",
          r.begins,
          r.ends,
          "版本",
          r.revision,
          "确认人",
          r.actor,
          "确认时间",
          date(r.at),
          "当前资料变更",
          r.changed ? "是" : "否",
        ],
        [
          "工号",
          "姓名",
          "部门",
          "生产日",
          "班次",
          "产线",
          "班组",
          "工位",
          "考勤",
          "工时分钟",
          "计薪方式",
          "时薪",
          "计件单价",
          "单价版本",
          "分摊箱数",
          "计时工资",
          "计件工资",
          "合计",
        ],
        ...rows,
        [
          "合计（元）",
          r.details.reduce(
            (s: number, x: Row) => s + Math.round(x.total * 100),
            0,
          ) / 100,
        ],
      ]);
    } catch (e: any) {
      error.value = e.message;
      return;
    }
  } else if (a === "hrClose") go("detail", id);
  else if (a === "hrSkill") go("skills", "", row.value.employee);
  else if (a === "hrRoster") {
    lo.value = hi.value = day || lo.value;
    go("roster");
  } else await read(page.value);
  emit("toast", actions[a] + "成功");
  emit("reload");
}
function paginate(n: number) {
  if (show.value) page.value = n;
  else read(n);
}
</script>
<template>
  <section class="fin workforce">
    <div class="spreadline">
      <div>
        <h1>{{ title }}</h1>
        <p>{{ subtitle }}</p>
      </div>
      <div class="inlineops">
        <button class="btn" @click="read()" :disabled="offline || busy">
          <RefreshCw :size="15" />刷新
        </button>
        <button
          v-if="section === 'people' && may('hrEmployee')"
          class="primary"
          :disabled="!data.refs?.units.length"
          @click="open('hrEmployee')"
        >
          <Plus :size="16" />新增员工
        </button>
      </div>
    </div>
    <div v-if="data.refs" class="stats">
      <div>
        <Users /><span>在职员工</span><b>{{ data.refs.active }}</b>
      </div>
      <div>
        <ClipboardCheck /><span>30 天内到期</span
        ><b>{{ data.refs.expiring }}</b>
      </div>
      <div>
        <CalendarClock /><span>{{ dated ? "所选期间" : "今日" }}待登记</span
        ><b>{{ data.refs.awaiting }}</b>
      </div>
    </div>
    <div class="switcher" v-if="menu !== 'performance'">
      <button
        v-for="(name, k) in tabs"
        :class="{
          chosen: section === k || (section === 'detail' && k === 'statements'),
        }"
        @click="go(String(k))"
      >
        {{ name }}
      </button>
    </div>
    <form
      v-if="!['detail', 'statements'].includes(section)"
      class="inlineops filters"
      @submit.prevent="read()"
    >
      <label v-if="dated"
        >开始日<input type="date" required v-model="lo"
      /></label>
      <label v-if="dated"
        >结束日<input type="date" required v-model="hi"
      /></label>
      <input
        v-if="!show"
        v-model="query"
        :placeholder="
          menu === 'performance' ? '班组、产线或班次' : '搜索工号或关键词'
        "
        maxlength="80"
      />
      <button class="btn" :disabled="busy || offline">
        {{ section === "preview" ? "重新试算" : "查询" }}
      </button>
    </form>
    <p v-if="offline" class="warn">请联网后查看。</p>
    <p v-else-if="busy">正在查询…</p>
    <p v-if="error" class="warn" role="alert">{{ error }}</p>
    <template v-if="data.rows || data.details">
      <p v-if="data.refs && !data.refs.units.length" class="warn">
        请先在系统管理建立部门，勾选部门负责的产线。员工档案与登录账号分别管理。
      </p>
      <p v-if="section === 'skills'">
        从员工档案认定技能。仅有效期内的独立或带教资格可排班。每个工位对应一条产线。
      </p>
      <p v-if="section === 'roster'">
        从技能矩阵选择员工排班。点击登记考勤，按实际日期填写到离时间及休息分钟。
      </p>
      <p v-if="section === 'teams'">
        人时产量按确认箱数除以出勤工时。合格率取关联批次成品首次抽样，跨班批次会在各相关班组展示。缺少记录以「—」表示。
      </p>
      <p v-if="section === 'rates'">
        显示各员工最新登记的单价。试算按生产日选择已生效且生效日最近的版本。
      </p>
      <p class="warn" v-if="data.unmatched?.length">
        以下报工未找到对应出勤班组，请补齐排班和考勤后再核算。{{
          data.unmatched.join("、")
        }}
      </p>
      <template v-if="show">
        <article>
          <div class="spreadline">
            <div>
              <h2>
                {{ data.details ? "已确认 · V" + data.revision : "试算明细" }}
              </h2>
              <p>
                {{ data.begins || period.from }} 至
                {{ data.ends || period.to }}　{{ pay.length }} 条 ·
                {{ issues }} 项待复核
              </p>
              <p v-if="data.details">
                {{ data.actor }} · {{ date(data.at) }} · {{ data.note }}
              </p>
            </div>
            <strong class="amount">{{ price(sum) }}</strong>
            <button
              class="primary"
              v-if="section === 'preview' && may('hrClose')"
              :disabled="
                !pay.length ||
                !!issues ||
                period.from !== lo ||
                period.to !== hi
              "
              @click="
                open('hrClose', {
                  ...period,
                  revision: data.revision,
                  token: data.token,
                  total: sum,
                })
              "
            >
              确认核算
            </button>
            <button
              class="primary"
              v-if="data.details && may('hrExport')"
              @click="open('hrExport', data)"
            >
              <Download :size="16" />导出工资单
            </button>
          </div>
          <p v-if="data.changed || data.latest > data.revision" class="warn">
            本单与当前资料存在差异或已有新版。此处及导出保留原确认金额，请复核。
          </p>
          <p>
            计件箱数按同线同班计件人员有效工时分摊。金额不含税费、补贴与其他调整。
          </p>
        </article>
        <article v-for="x in shown">
          <div class="spreadline">
            <b
              >{{ x.work.name }} · {{ x.work.employee }}　{{
                x.work.department
              }}</b
            ><strong>{{ price(x.total) }}</strong>
          </div>
          <p>
            {{ x.work.day }} · {{ x.work.shift }} · {{ x.work.team }} ·
            {{ x.work.line }} 号线 {{ x.work.station }} · {{ x.work.status }}
          </p>
          <div class="figures">
            <span
              >计时 · {{ x.work.minutes }} 分<strong>{{
                price(x.timePay)
              }}</strong></span
            >
            <span
              >计件 · {{ fmt(x.share) }} 箱<strong>{{
                price(x.piecePay)
              }}</strong></span
            ><span
              >计薪方式<strong
                >{{ x.work.mode || "未设置" }}
                {{ x.work.rateVersion ? "V" + x.work.rateVersion : "" }}</strong
              ></span
            >
          </div>
          <p v-if="x.issue" class="warn">{{ x.issue }}</p>
        </article>
      </template>
      <template v-else>
        <article v-for="r in data.rows">
          <template v-if="section === 'people'">
            <div class="spreadline">
              <div>
                <h2>
                  {{ r.name }}　<small>{{ r.employee }}</small>
                </h2>
                <p>
                  {{ r.department }} · {{ r.post }} · {{ r.joined }} 入职 ·
                  {{ r.enabled ? "在职" : "停用" }} {{ r.login || "" }}
                </p>
              </div>
              <div class="inlineops">
                <button class="btn" @click="go('skills', '', r.employee)">
                  查看技能
                </button>
                <button
                  class="btn"
                  v-if="may('hrEmployee')"
                  @click="open('hrEmployee', r)"
                >
                  编辑档案
                </button>
                <button
                  class="primary"
                  v-if="may('hrSkill') && r.enabled"
                  @click="
                    open('hrSkill', { employee: r.employee, name: r.name })
                  "
                >
                  认定技能
                </button>
              </div>
            </div>
          </template>
          <template v-else-if="section === 'skills'">
            <div class="spreadline">
              <div>
                <b
                  >{{ r.name }} · {{ r.employee }}　{{ r.line }} 号线 /
                  {{ r.station }}</b
                >
                <p>{{ r.grade }} · {{ r.evidence }} · V{{ r.revision }}</p>
                <p :class="{ warn: !r.enabled || r.valid_to < today }">
                  {{ r.valid_from }} 至 {{ r.valid_to }} ·
                  {{
                    !r.enabled
                      ? "停用"
                      : r.valid_to < today
                        ? "已到期"
                        : r.valid_from > today
                          ? "未生效"
                          : "有效期内"
                  }}
                </p>
              </div>
              <div class="inlineops">
                <button
                  v-if="may('hrSkill')"
                  class="btn"
                  @click="open('hrSkill', r)"
                >
                  调整资格
                </button>
                <button
                  class="primary"
                  v-if="may('hrRoster') && r.enabled && r.grade !== '学习'"
                  @click="
                    open('hrRoster', {
                      employee: r.employee,
                      name: r.name,
                      line: r.line,
                      station: r.station,
                    })
                  "
                >
                  安排班次
                </button>
              </div>
            </div>
          </template>
          <template v-else-if="['roster', 'history'].includes(section)">
            <div class="spreadline">
              <div>
                <b
                  >{{ r.day }} · {{ r.shift }}　{{ r.team }}　{{ r.line }} 号线
                  / {{ r.station }}</b
                >
                <p>
                  {{ r.name }} · {{ r.employee }} · {{ r.status }} ·
                  {{ r.minutes }} 分钟　V{{ r.revision }}
                </p>
                <p v-if="r.arrival">
                  {{ date(r.arrival) }} 至 {{ date(r.departure) }} · 休息
                  {{ r.rest }} 分
                </p>
                <p v-if="section === 'history'">
                  {{ r.actor }} · {{ date(r.at) }} · {{ r.note }}
                </p>
                <p class="warn" v-if="r.status === '排班' && !r.qualified">
                  资格、工位或班次已变化，须复核
                </p>
              </div>
              <div class="inlineops" v-if="section === 'roster'">
                <button
                  class="btn"
                  v-if="may('hrRoster') && ['排班', '撤班'].includes(r.status)"
                  @click="open('hrRoster', r)"
                >
                  调整排班
                </button>
                <button
                  class="primary"
                  v-if="may('hrTime') && r.status !== '撤班'"
                  @click="open('hrTime', r)"
                >
                  {{ r.status === "排班" ? "登记考勤" : "更正考勤" }}
                </button>
              </div>
            </div>
          </template>
          <template v-else-if="section === 'teams'">
            <div class="spreadline">
              <h2>{{ r.team }} · {{ r.line }} 号线</h2>
              <b>{{ r.day }}　{{ r.shift }}</b>
            </div>
            <p>
              出勤 {{ r.people }} 人 · {{ fmt(r.minutes / 60) }} 人时 ·
              待确认报工 {{ r.pending }} 笔 ·
              {{ r.ended ? "已下班" : "班次进行中或尚未开始" }}
            </p>
            <div class="figures">
              <span
                >确认产量<strong>{{ fmt(r.boxes) }} 箱</strong></span
              >
              <span
                >人时产量<strong>{{
                  r.productivity == null ? "—" : fmt(r.productivity) + " 箱"
                }}</strong></span
              >
              <span
                >抽样合格率<strong>{{
                  r.pass == null ? "—" : r.pass + "%"
                }}</strong></span
              >
              <span
                >报废重量<strong>{{
                  r.scrap == null ? "—" : fmt(r.scrap) + " kg"
                }}</strong></span
              >
              <span
                >每箱报废<strong>{{
                  r.loss == null ? "—" : fmt(r.loss) + " g"
                }}</strong></span
              >
            </div>
            <p v-if="r.samples != null">
              首次抽样 {{ r.samples }} 件，其中不合格 {{ r.defects }} 件
            </p>
          </template>
          <template v-else-if="section === 'rates' || section === 'changes'">
            <div class="spreadline">
              <div>
                <b
                  >{{ r.name || r.employee }} {{ r.name ? r.employee : "" }}　{{
                    r.department
                  }}</b
                >
                <p v-if="r.mode">
                  {{ r.mode }} · {{ r.effective }} 生效 · V{{ r.revision }}
                </p>
                <p v-if="r.mode">
                  时薪 {{ r.hourly }} 元　计件 {{ r.piece }} 元 / 箱
                </p>
                <p v-else class="warn">尚未设置单价</p>
                <p v-if="r.actor">
                  {{ r.actor }} · {{ date(r.at) }} · {{ r.note }}
                </p>
              </div>
              <button
                v-if="section === 'rates' && may('hrRate')"
                class="btn"
                @click="open('hrRate', r)"
              >
                设置单价
              </button>
            </div>
          </template>
          <template v-else-if="section === 'statements'">
            <div class="spreadline">
              <div>
                <b
                  >{{ r.begins }} 至 {{ r.ends }}　V{{ r.revision }}　{{
                    price(r.total)
                  }}</b
                >
                <p>
                  {{ r.actor }} · {{ date(r.at) }} · 已申请导出
                  {{ r.exports }} 次
                </p>
              </div>
              <button class="btn" @click="go('detail', r.operation)">
                查看工资单
              </button>
            </div>
          </template>
        </article>
      </template>
      <div class="blank" v-if="!pay.length">暂无符合条件的记录</div>
      <div
        class="inlineops"
        v-if="page || data.more || (show && pay.length > 30)"
      >
        <button class="btn" :disabled="!page" @click="paginate(page - 1)">
          上一页</button
        >第 {{ page + 1 }} 页
        <button
          class="btn"
          :disabled="show ? (page + 1) * 30 >= pay.length : !data.more"
          @click="paginate(page + 1)"
        >
          下一页
        </button>
      </div>
    </template>
    <WorkforceForm
      v-if="op"
      :op="op"
      :row="row"
      :refs="data.refs"
      :device="device"
      :today="today"
      :disabled="offline || !may(op)"
      @close="op = ''"
      @saved="saved"
    />
  </section>
</template>
<style scoped src="./desk.css"></style>
<style scoped>
.figures span strong {
  display: block;
  margin-top: 6px;
  font-size: 16px;
}
.stats {
  display: grid;
  grid-template-columns: repeat(3, 1fr);
  gap: 12px;
  margin-top: 18px;
}
.stats div {
  display: flex;
  align-items: center;
  gap: 10px;
  border: 1px solid #dfe6ee;
  background: white;
  border-radius: 12px;
  padding: 18px;
  color: #49637c;
}
.stats svg {
  color: #008675;
  width: 20px;
}
.stats b {
  margin-left: auto;
  font-size: 21px;
  color: #172d41;
}
.filters {
  margin: 14px 0;
}
.filters label {
  display: flex;
  gap: 7px;
  align-items: center;
}
small {
  font-weight: 500;
  font-size: 13px;
  color: #607188;
}
.amount {
  font-size: 22px;
}
@media (max-width: 720px) {
  .stats {
    gap: 6px;
  }
  .stats div {
    display: grid;
    gap: 4px;
    padding: 10px;
    font-size: 12px;
  }
  .stats b {
    margin: 0;
  }
  .filters label {
    width: 100%;
  }
  .filters input {
    flex: 1;
  }
  .filters label input {
    width: 0;
  }
}
</style>
