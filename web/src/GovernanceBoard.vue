<script setup lang="ts">
import { ref, computed, onMounted } from 'vue';
import {
  ShieldCheck,
  FileLock2,
  History,
  ShieldAlert,
  Archive,
  Settings2,
  Monitor,
  RefreshCw,
} from 'lucide-vue-next';
import { request, date, fmt, type Row } from './api';
const emit = defineEmits(['sessions']);
const board = ref<Row>(),
  policy = ref<Row>({}),
  busy = ref(false),
  error = ref(''),
  notice = ref(''),
  q = ref(''),
  kind = ref(''),
  archive = ref(''),
  stack = ref([0]);
const tab = ref('log');
const tabs = [
  ['log', '审计记录', History],
  ['alerts', '安全预警', ShieldAlert],
  ['permits', '导出审批', FileLock2],
  ['archive', '归档校验', Archive],
  ['policy', '管控策略', Settings2],
] as const;
const labels: Record<string, string> = {
  access_policy: '登录策略',
  audit_policy: '管控策略',
  access_roles: '角色权限',
  access_units: '组织范围',
  access_assignments: '成员授权',
  access_posts: '岗位',
  users: '账号',
  settings: '生产参数',
  lots: '库存',
  batches: '生产批次',
  orders: '生产工单',
  report_designs: '报表设计',
  export_permits: '导出许可',
};
const fields: Record<string, string> = {
  approval: '导出审批',
  threshold: '预警阈值',
  retention: '保留天数',
  revision: '版本',
  state: '状态',
  actor: '账号',
  reviewer: '复核人',
  subject: '申请内容',
  enabled: '启用',
  role_key: '角色',
  menus: '菜单',
  actions: '权限动作',
  credential: '口令',
  attempts: '失败次数',
  lock_minutes: '锁定分钟',
  minimum: '口令长度',
  mixed: '混合字符',
  zones: '仓区',
  lines: '产线',
  day: '计划日',
  line: '产线',
  plan: '计划量',
  product: '产品',
  frozen: '冻结',
  zone: '仓区',
  offline_minutes: '离线分钟',
};
const format = (v: any) =>
  v == null
    ? '—'
    : typeof v === 'boolean'
      ? v
        ? '是'
        : '否'
      : Array.isArray(v)
        ? v.join('、')
        : String(v);
function title(s: string) {
  const [table, op] = s.split(' · ');
  return labels[table]
    ? labels[table] +
        ' · ' +
        ({ UPDATE: '修改', INSERT: '新增', DELETE: '删除' } as Row)[op]
    : s;
}
const items = computed<Row[]>(() => board.value?.items.slice(0, 30) || []);
const decision = ref<Row>();
const reason = ref('');
const confirmation = ref<HTMLDialogElement>();
function ask(op: string, text: string, args: Row = {}) {
  decision.value = { op, text, args };
  reason.value = '';
  error.value = notice.value = '';
  confirmation.value?.showModal();
}
async function load(path = [0]) {
  const params = new URLSearchParams({
    q: q.value.trim(),
    kind: kind.value,
    before: String(path.at(-1)),
  });
  if (archive.value) params.set('archive', archive.value);
  const data = await request('governance?' + params);
  board.value = data;
  policy.value = { ...data.policy };
  stack.value = path;
}
async function refresh(path = [0]) {
  if (busy.value) return;
  busy.value = true;
  error.value = notice.value = '';
  try {
    await load(path);
  } catch (e: any) {
    error.value = e.message;
    board.value = undefined;
  } finally {
    busy.value = false;
  }
}
async function act() {
  if (!decision.value || busy.value) return;
  busy.value = true;
  error.value = notice.value = '';
  try {
    const data = await request('governance', {
      op: decision.value.op,
      note: reason.value,
      ...decision.value.args,
    });
    notice.value = data.detail;
    await load();
  } catch (e: any) {
    error.value = e.message;
  } finally {
    busy.value = false;
    confirmation.value?.close();
  }
}
function showLog(id = '') {
  q.value = '';
  kind.value = '';
  archive.value = id;
  tab.value = 'log';
  refresh();
}
onMounted(() => refresh());
</script>
<template>
  <section class="govern">
    <div class="gov-head">
      <div>
        <h2><ShieldCheck :size="21" />审计与数据安全</h2>
        <small>本厂 · 北京时间 · 仅管理员可见</small>
      </div>
      <button class="btn" @click="refresh()" :disabled="busy">
        <RefreshCw :size="14" />刷新审计
      </button>
    </div>
    <p
      v-if="notice || error"
      role="status"
      :class="{ fault: error || notice.includes('失败') }"
    >
      {{ error || notice }}
    </p>
    <template v-if="board">
      <div class="stats">
        <button @click="showLog()">
          <History />今日记录<b>{{ fmt(board.today) }}</b>
        </button>
        <button @click="tab = 'alerts'" :class="{ risk: board.alerts.length }">
          <ShieldAlert />待处理预警<b>{{ board.alerts.length }}</b>
        </button>
        <button @click="tab = 'permits'">
          <FileLock2 />待审导出<b>{{ board.waiting }}</b>
        </button>
        <button @click="emit('sessions')">
          <Monitor />有效会话<b>{{ board.sessions }}</b>
        </button>
      </div>
      <div class="navs">
        <button
          v-for="[k, label, icon] in tabs"
          :aria-pressed="tab === k"
          @click="tab = k"
        >
          <component :is="icon" :size="16" />{{ label }}
        </button>
      </div>
      <template v-if="tab === 'log'">
        <form class="filters" @submit.prevent="refresh()">
          <select v-model="kind" aria-label="审计类型" @change="refresh()">
            <option value="">全部类型</option>
            <option
              v-for="k in ['变更', '登录', '拒绝', '导出', '处置', '接口']"
            >
              {{ k }}
            </option>
          </select>
          <input
            v-model.trim="q"
            maxlength="80"
            placeholder="账号、对象、接口或追踪号"
          />
          <button class="btn" :disabled="busy">查询审计</button>
          <button v-if="archive" type="button" class="btn" @click="showLog()">
            退出封存批次
          </button>
          <small>今日导出授权 {{ board.exports }} 次</small>
        </form>
        <article v-for="r in items" :key="r.id">
          <div class="stamp">
            <b>{{ date(r.at) }}</b
            ><small>#{{ r.id }}</small>
          </div>
          <div class="detail">
            <div class="subject">
              <em :class="{ risk: r.status >= 400 }">{{ r.kind }}</em
              ><b>{{ title(r.subject) }}</b
              ><span v-if="r.status" :class="{ bad: r.status >= 400 }">{{
                r.status
              }}</span>
            </div>
            <small>{{ r.target }} {{ r.reason }} {{ r.trace }}</small>
            <div
              class="diff"
              v-for="field in Object.keys({
                ...r.previous,
                ...r.current_value,
              })"
            >
              <span>{{ fields[field] || field }}</span
              ><del>{{ format(r.previous?.[field]) }}</del
              ><span>→</span
              ><strong>{{ format(r.current_value?.[field]) }}</strong>
            </div>
          </div>
          <div class="owner">
            <b>{{ r.actor }}</b
            ><small>{{
              r.onsite == null ? '' : r.onsite ? '厂内' : '远程'
            }}</small>
          </div>
        </article>
        <p v-if="!items.length">当前范围暂无审计记录</p>
        <div class="filters">
          <button
            class="btn"
            @click="refresh(stack.slice(0, -1))"
            :disabled="busy || stack.length < 2"
          >
            上一页</button
          >第 {{ stack.length }} 页
          <button
            class="btn"
            @click="refresh([...stack, items.at(-1)!.id])"
            :disabled="busy || board.items.length < 31"
          >
            下一页
          </button>
        </div>
      </template>
      <template v-if="tab === 'alerts'">
        <p>
          最近 15 分钟，同一账号登录失败、拒绝访问或取得导出许可达到
          {{ board.policy.threshold }} 次时提醒。确认后如有新事件会再次提醒。
        </p>
        <article v-for="r in board.alerts">
          <em class="risk">{{
            r.kind === '登录'
              ? '登录失败'
              : r.kind === '拒绝'
                ? '拒绝访问'
                : '频繁导出'
          }}</em>
          <div class="detail">
            <b>{{ r.actor }} · {{ r.hits }} 次</b
            ><small>最近发生于 {{ date(r.latest) }}</small>
          </div>
          <button
            class="btn"
            @click="
              ask('ack', '确认异常 · ' + r.actor, { eventId: r.event_id })
            "
          >
            确认异常
          </button>
        </article>
        <p v-if="!board.alerts.length">当前没有待处理预警</p>
      </template>
      <template v-if="tab === 'permits'">
        <p>
          导出审批{{ board.policy.approval ? '已启用' : '未启用' }} · 申请 24
          小时内有效，批准后 15 分钟内可重复下载相同内容。其他管理员负责复核。
        </p>
        <article v-for="r in board.permits">
          <em :class="{ risk: r.state === '待审批' }">{{ r.state }}</em>
          <div class="detail">
            <b>{{ r.subject }}</b
            ><small>{{ r.actor }} · {{ date(r.requested) }} · {{ r.id }}</small
            ><small v-if="r.reviewer"
              >{{ r.reviewer }} · {{ date(r.reviewed) }} · {{ r.reason }}</small
            >
          </div>
          <template v-if="r.state === '待审批'"
            ><small v-if="r.self">本人申请</small>
            <div v-else class="tools">
              <button
                class="btn"
                @click="ask('reject', '驳回 · ' + r.subject, { id: r.id })"
              >
                驳回</button
              ><button
                class="primary"
                @click="ask('approve', '批准 · ' + r.subject, { id: r.id })"
              >
                批准
              </button>
            </div></template
          >
        </article>
        <p v-if="!board.permits.length">暂无申请</p>
      </template>
      <template v-if="tab === 'archive'">
        <p>
          每次按编号从早到晚封存最多 1,000
          条新记录。保留原件，在本厂数据库保存只读副本和 SHA-256 摘要。
        </p>
        <button class="primary" @click="ask('archive', '封存下一批审计记录')">
          封存新记录
        </button>
        <article v-for="r in board.archives">
          <div class="detail">
            <b>{{ date(r.at) }} · {{ r.actor }} · {{ r.total }} 条</b
            ><small>{{ r.digest }}</small>
          </div>
          <button class="btn" @click="showLog(r.id)">查阅</button>
          <button
            class="btn"
            @click="ask('verify', '比对原始数据与封存摘要', { id: r.id })"
          >
            校验
          </button>
        </article>
      </template>
      <template v-if="tab === 'policy'">
        <p>
          适用于自定义报表、操作流水 CSV
          和任务中心导出文件。启用前请确保本厂有两名可登录的管理员。停用时单独申请，由另一名管理员在「导出审批」复核。
        </p>
        <div class="config-grid">
          <label
            ><input
              type="checkbox"
              v-model="policy.approval"
            />启用导出审批</label
          >
          <label
            >预警阈值（3 至 30 次）<input
              type="number"
              min="3"
              max="30"
              v-model.number="policy.threshold"
          /></label>
          <label
            >失效会话保留天数<input
              type="number"
              min="7"
              max="3650"
              v-model.number="policy.retention"
          /></label>
        </div>
        <div class="filters">
          <button
            class="primary"
            @click="ask('policy', '更新本厂管控策略', policy)"
          >
            保存管控策略
          </button>
          <button
            class="btn"
            @click="
              ask(
                'cleanup',
                '清理超过 ' +
                  board.policy.retention +
                  ' 天的失效会话，保留审计记录',
              )
            "
          >
            清理过期会话
          </button>
        </div>
      </template>
    </template>
    <dialog ref="confirmation" @cancel="busy && $event.preventDefault()">
      <form @submit.prevent="act()">
        <h2>{{ decision?.text }}</h2>
        <label
          >处理依据<input
            v-model.trim="reason"
            required
            minlength="4"
            maxlength="200"
            placeholder="请勿填写密码或密钥"
        /></label>
        <div class="filters">
          <button
            type="button"
            class="btn"
            @click="confirmation?.close()"
            :disabled="busy"
          >
            取消
          </button>
          <button class="primary" :disabled="busy || reason.length < 4">
            确认提交
          </button>
        </div>
      </form>
    </dialog>
  </section>
</template>
<style scoped>
.govern {
  padding: 20px;
  color: #19354c;
  font-size: 14px;
}
.gov-head,
.filters,
.navs,
.subject,
.govern button,
h2,
article {
  display: flex;
  align-items: center;
  gap: 8px;
}
.gov-head {
  justify-content: space-between;
}
h2 {
  font-size: 18px;
  margin: 0 0 6px;
  overflow-wrap: anywhere;
}
small {
  color: #667c90;
  font-size: 12px;
  display: block;
  line-height: 1.7;
  overflow-wrap: anywhere;
}
.stats,
.config-grid {
  display: grid;
  gap: 12px;
  margin: 18px 0;
  grid-template-columns: repeat(4, minmax(0, 1fr));
}
.stats button {
  background: #f2f7fb;
  border-radius: 10px;
  border: 1px solid #deebf5;
  padding: 15px;
  color: #375a76;
  font-size: 13px;
  flex-wrap: wrap;
}
.stats b {
  font-size: 22px;
  margin-left: auto;
}
.stats svg {
  width: 19px;
  color: #00816e;
}
.navs,
.filters,
.subject {
  flex-wrap: wrap;
}
.navs {
  border-bottom: 1px solid #dce7ef;
  padding-bottom: 10px;
}
.navs button {
  padding: 9px 12px;
  background: transparent;
  border: 0;
  color: #475f78;
  font-size: 14px;
}
.navs button[aria-pressed='true'],
em,
p {
  background: #eaf7f3;
  color: #006651;
  border-radius: 7px;
}
p {
  padding: 12px 15px;
  line-height: 1.6;
  font-size: 13px;
}
.filters {
  margin: 15px 0;
}
.filters small {
  margin-left: auto;
}
.filters input {
  min-width: 0;
  width: min(300px, 100%);
}
article {
  border-bottom: 1px solid #e7edf2;
  padding: 14px 4px;
  align-items: flex-start;
  gap: 16px;
}
article:hover {
  background: #f8fafc;
}
.stamp {
  min-width: 102px;
  font-size: 13px;
  color: #526b83;
}
.owner {
  text-align: right;
  overflow-wrap: anywhere;
  max-width: 20%;
}
.detail {
  min-width: 0;
  flex: 1;
  overflow-wrap: anywhere;
}
em {
  font-size: 12px;
  padding: 3px 7px;
  font-style: normal;
}
.bad,
.fault {
  color: #a33325;
}
.fault {
  background: #fff2ed;
}
.stats .risk,
.risk {
  background: #fff3dd;
  color: #995110;
  border-color: #f9e7ce;
}
.diff {
  display: grid;
  grid-template-columns: 100px 1fr 20px 1fr;
  gap: 6px;
  padding: 7px;
  background: #f3f7fb;
  margin-top: 4px;
  font-size: 13px;
  border-radius: 5px;
}
.diff del {
  color: #975345;
}
.diff strong {
  color: #00796b;
}
.config-grid {
  grid-template-columns: repeat(3, minmax(0, 1fr));
  align-items: center;
}
label input:not([type='checkbox']) {
  display: block;
  width: 100%;
  margin-top: 7px;
}
dialog {
  margin: auto;
  max-width: 92vw;
  width: 420px;
  color: inherit;
  border: none;
  border-radius: 14px;
  padding: 24px;
}
dialog h2 {
  margin-bottom: 20px;
}
dialog::backdrop {
  background: #11334c6b;
}
dialog .filters {
  justify-content: flex-end;
  margin: 18px 0 0;
}
@media (max-width: 850px) {
  .govern {
    padding: 12px;
  }
  .stats {
    grid-template-columns: 1fr 1fr;
    gap: 6px;
  }
  .stats button {
    padding: 9px;
  }
  .stats b {
    font-size: 17px;
  }
  .config-grid {
    grid-template-columns: 1fr;
  }
  article {
    flex-wrap: wrap;
    gap: 7px;
  }
  .detail {
    min-width: 100%;
    order: 3;
  }
  .owner {
    margin-left: auto;
    max-width: 50%;
  }
  .diff {
    grid-template-columns: 64px 1fr 14px 1fr;
  }
  .filters small {
    margin-left: 0;
  }
  .navs button {
    padding: 8px;
  }
}
</style>
