<script setup lang="ts">
import { ref, computed, onMounted } from "vue";
import { request, terminal, actions, type Row } from "./api";
const props = defineProps<{
  op: string;
  row: Row;
  refs?: Row;
  device: string;
  today: string;
  disabled: boolean;
}>();
const emit = defineEmits(["close", "saved"]);
const { op, row: r, today } = props;
const dialog = ref<HTMLDialogElement>(),
  saving = ref(false),
  error = ref(""),
  retry = ref<Row>();
const f = ref<Row>({
  employee: r.employee || "",
  name: r.name || "",
  unit: r.unit || "",
  post: r.post || "",
  joined: r.joined || today,
  login: r.login || "",
  enabled: r.enabled ?? true,
  grade: r.grade || "独立",
  evidence: r.evidence || "",
  line: r.line || "",
  station: r.station || "",
  validFrom: r.valid_from || today,
  validTo: r.valid_to || "",
  day: r.day || today,
  team: r.team || "",
  shift: r.shift || "白班",
  cancel: false,
  status: ["请假", "缺勤"].includes(r.status) ? r.status : "出勤",
  arrival: r.in_time || r.begin_time,
  departure: r.out_time || r.end_time,
  breakMinutes: r.rest || 0,
  effective: today,
  mode: r.mode || "计时",
  hourly: r.hourly ?? 0,
  piece: r.piece ?? 0,
  note: "",
});
const stations = computed<Row[]>(() => props.refs?.stations || []);
const lines = computed(() =>
  Array.from(new Set(stations.value.map((s) => s.line))),
);
const revision = r.revision || 0;
onMounted(() => dialog.value?.showModal());
function payload() {
  const {
    employee,
    name,
    unit,
    post,
    joined,
    login,
    enabled,
    line,
    station,
    grade,
    evidence,
    validFrom,
    validTo,
    team,
    day,
    shift,
    cancel,
    status,
    arrival,
    departure,
    breakMinutes,
    effective,
    mode,
    hourly,
    piece,
    note,
  } = f.value;
  const fields: Row = {
    hrEmployee: { name, unit, post, joined, login, enabled },
    hrSkill: { line, station, grade, evidence, validFrom, validTo, enabled },
    hrRoster: { line, station, team, day, shift, cancel },
    hrTime: {
      day,
      shift,
      status,
      ...(status === "出勤"
        ? { arrival, departure, breakMinutes }
        : { breakMinutes: 0 }),
    },
    hrRate: {
      effective,
      mode,
      hourly: mode === "计件" ? 0 : hourly,
      piece: mode === "计时" ? 0 : piece,
    },
    hrClose: { from: r.from, to: r.to, token: r.token },
    hrExport: { statement: r.operation },
  };
  return {
    id: crypto.randomUUID(),
    device: props.device,
    terminal,
    note,
    revision,
    ...(employee ? { employee } : {}),
    ...fields[op],
  };
}
async function save() {
  if (saving.value || props.disabled) return;
  const body = retry.value || payload();
  saving.value = true;
  error.value = "";
  try {
    const res = await request("actions/" + op, body);
    if (!res.ok || res.id !== body.id) throw Error("回执未确认");
    emit("saved", res.id, f.value.day);
  } catch (e: any) {
    if (!e.status || e.status >= 500) retry.value = body;
    error.value = e.message;
  } finally {
    saving.value = false;
  }
}
</script>
<template>
  <dialog ref="dialog" @cancel.prevent="!saving && emit('close')">
    <form @submit.prevent="save">
      <h2>{{ actions[op] }}</h2>
      <p v-if="r.employee">
        {{ r.name }}　{{ r.employee }}　{{ r.day }} {{ r.shift }}
      </p>
      <fieldset :disabled="saving || !!retry">
        <template v-if="op === 'hrEmployee'">
          <label
            >员工工号<input
              v-model.trim="f.employee"
              :readonly="!!revision"
              required
              maxlength="32"
          /></label>
          <label
            >员工姓名<input required v-model.trim="f.name" maxlength="60"
          /></label>
          <label
            >所属部门<select v-model="f.unit" required>
              <option disabled value="">选择系统管理中的部门</option>
              <option v-for="u in refs?.units" :value="u.id">
                {{ u.name }}
              </option>
            </select></label
          >
          <label
            >岗位名称<input required v-model.trim="f.post" maxlength="60"
          /></label>
          <label
            >入职日期<input type="date" required v-model="f.joined"
          /></label>
          <label
            >关联登录名（选填）<input v-model.trim="f.login" maxlength="60"
          /></label>
          <label class="check"
            ><input type="checkbox" v-model="f.enabled" />在职</label
          >
        </template>
        <template v-else-if="op === 'hrSkill' || op === 'hrRoster'">
          <div class="pair">
            <label
              >产线<select
                v-model="f.line"
                required
                @change="f.station = ''"
                :disabled="op === 'hrSkill' && !!revision"
              >
                <option disabled value="">选择产线</option>
                <option v-for="n in lines" :value="n">{{ n }} 号线</option>
              </select></label
            >
            <label
              >工位<select
                v-model="f.station"
                required
                :disabled="op === 'hrSkill' && !!revision"
              >
                <option disabled value="">选择工位</option>
                <option v-for="s in stations.filter((x) => x.line === f.line)">
                  {{ s.station }}
                </option>
              </select></label
            >
          </div>
          <template v-if="op === 'hrSkill'">
            <label
              >技能等级<select v-model="f.grade">
                <option>学习</option>
                <option>独立</option>
                <option>带教</option>
              </select></label
            >
            <label
              >认定依据<input
                required
                v-model.trim="f.evidence"
                maxlength="100"
            /></label>
            <label
              >有效期起<input type="date" required v-model="f.validFrom"
            /></label>
            <label
              >有效期至<input type="date" required v-model="f.validTo"
            /></label>
            <label class="check"
              ><input type="checkbox" v-model="f.enabled" />启用资格</label
            >
          </template>
          <template v-else>
            <label
              >生产日<input
                type="date"
                required
                v-model="f.day"
                :readonly="!!revision"
            /></label>
            <label
              >班次<select v-model="f.shift" :disabled="!!revision">
                <option>白班</option>
                <option>夜班</option>
              </select></label
            >
            <label
              >班组名称<input required v-model.trim="f.team" maxlength="60"
            /></label>
            <label class="check" v-if="revision && r.status !== '撤班'"
              ><input type="checkbox" v-model="f.cancel" />撤销本次排班</label
            >
          </template></template
        >
        <template v-else-if="op === 'hrTime'">
          <p>
            班次范围　{{ r.begin_time?.replace("T", " ") }} 至
            {{ r.end_time?.replace("T", " ") }}
          </p>
          <label
            >出勤状态<select v-model="f.status">
              <option>出勤</option>
              <option>请假</option>
              <option>缺勤</option>
            </select></label
          >
          <template v-if="f.status === '出勤'">
            <label
              >实际到岗<input
                type="datetime-local"
                required
                v-model="f.arrival"
            /></label>
            <label
              >实际离岗<input
                type="datetime-local"
                required
                v-model="f.departure"
            /></label>
            <label
              >休息分钟<input
                type="number"
                required
                min="0"
                v-model.number="f.breakMinutes"
            /></label>
          </template>
        </template>
        <template v-else-if="op === 'hrRate'">
          <label
            >生效日<input type="date" required v-model="f.effective"
          /></label>
          <label
            >计薪方式<select v-model="f.mode">
              <option>计时</option>
              <option>计件</option>
              <option>计时加计件</option>
            </select></label
          >
          <label v-if="f.mode !== '计件'"
            >时薪（元）<input
              type="number"
              min="0.01"
              step="0.01"
              required
              v-model.number="f.hourly"
          /></label>
          <label v-if="f.mode !== '计时'"
            >计件单价（元/箱）<input
              type="number"
              min="0.0001"
              step="0.0001"
              required
              v-model.number="f.piece"
          /></label>
          <p>保存为新版本。回溯调整可能影响已确认期间的复算结果。</p>
        </template>
        <template v-else-if="op === 'hrClose'">
          <strong>{{ r.from }} 至 {{ r.to }}　¥{{ r.total.toFixed(2) }}</strong>
          <p>
            确认后锁定期间内的排班及考勤。请先核实全部产线已排班、离线报工已补传。此操作不会发放工资。
          </p>
          <label class="check"
            ><input
              required
              type="checkbox"
            />已复核人员、工时、产量及工资单价</label
          >
        </template>
        <p v-else>
          导出 {{ r.begins }} 至 {{ r.ends }} 的 V{{
            r.revision
          }}
          工资单。文件含个人薪资，仅可存放在获授权的位置。
        </p>
        <label
          >操作原因<input v-model.trim="f.note" required maxlength="200"
        /></label>
      </fieldset>
      <p role="alert" v-if="error" class="warn">{{ error }}</p>
      <div class="inlineops use">
        <button
          type="button"
          class="btn"
          @click="emit('close')"
          :disabled="saving"
        >
          取消
        </button>
        <button class="primary" :disabled="disabled || saving || !f.note">
          {{
            retry ? "重试原请求" : op === "hrExport" ? "确认导出" : "确认提交"
          }}
        </button>
      </div>
    </form>
  </dialog>
</template>
<style scoped src="./desk.css"></style>
<style scoped>
.check {
  display: flex;
  align-items: center;
  gap: 8px;
}
.check input {
  accent-color: #008675;
  width: 16px;
  height: 16px;
  flex: none;
}
.pair {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 10px;
}
input,
select {
  width: 100%;
}
</style>
