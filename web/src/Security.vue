<script setup lang="ts">
import GovernanceBoard from './GovernanceBoard.vue';
import { computed, ref, watch, nextTick } from 'vue';
import {
  Users,
  ShieldCheck,
  Building2,
  Monitor,
  Plus,
  RefreshCw,
  X,
} from 'lucide-vue-next';
import { request, date, type Row } from './api';
const props = defineProps<{ session: Row; lines: Row[]; offline: boolean }>();
const emit = defineEmits(['reload', 'legacy', 'toast']);
const tabs: Row = {
  users: '用户管理',
  units: '部门',
  posts: '岗位',
  roles: '角色与权限',
  assignments: '临时授权',
  sessions: '在线会话',
  logins: '登录日志',
  changes: '操作日志',
  policy: '安全策略',
  governance:'审计中心',
};
const kinds: Row = {
  users: 'member',
  units: 'unit',
  posts: 'post',
  roles: 'role',
  policy: 'policy',
};
const titles: Row = {
  unit: '部门',
  post: '岗位',
  role: '角色',
  member: '用户授权',
  policy: '安全策略',
  governance:'审计中心',
  disconnect: '强制下线',
};
const model = ref<Row>(),
  tab = ref('users'),
  err = ref(''),
  saving = ref(false),
  pending = ref(false),
  search = ref(''),
  page = ref(0);
const dialog = ref<HTMLDialogElement>(),
  f = ref<Row>({}),
  fault = ref('');
let ticket = 0;
async function read() {
  const n = ++ticket;
  err.value = '';
  if (props.offline) {
    model.value = undefined;
    dialog.value?.close();
    return;
  }
  pending.value = true;
  try {
    const m = await request('security');
    if (n === ticket) model.value = m;
  } catch (e: any) {
    if (n === ticket) {
      model.value = undefined;
      err.value = e.message;
    }
  } finally {
    if (n === ticket) pending.value = false;
  }
}
watch(() => props.offline, read, { immediate: true });
watch(tab, () => {
  search.value = '';
  page.value = 0;
});
watch(search, () => (page.value = 0));
const data = computed<Row>(() => model.value?.data || {});
const rows = (key: string): Row[] =>
  Array.isArray(data.value[key]) ? data.value[key] : [];
const find = (key: string, id: string) => rows(key).find((x) => x.id === id);
const title = (key: string, id: string) => find(key, id)?.name || '—';
const roles = (login: string) =>
  rows('assignments').filter((a) => a.login === login);
const expired = (r: Row) => r.until_at && Date.parse(r.until_at) <= Date.now();
const supervisor = computed(() => find('posts', f.value.post)?.supervisor);
const list = computed(() =>
  rows(tab.value).filter(
    (x) =>
      (tab.value !== 'assignments' || x.until_at) &&
      [x.name, x.login, x.full_name, x.actor, x.note, title('roles', x.role_id)]
        .join(' ')
        .toLowerCase()
        .includes(search.value.toLowerCase()),
  ),
);
const cards = computed(
  () =>
    [
      ['users', '实名账号', rows('users').length, Users],
      ['units', '部门', rows('units').length, Building2],
      [
        'roles',
        '启用角色',
        rows('roles').filter((x) => x.enabled).length,
        ShieldCheck,
      ],
      ['sessions', '有效会话', rows('sessions').length, Monitor],
    ] as const,
);
const toLocal = (s: string) =>
  new Date(Date.parse(s) - new Date(s).getTimezoneOffset() * 60000)
    .toISOString()
    .slice(0, 19);
const isoTime = (s: string) =>
  new Date(s).toLocaleString('zh-CN', { hour12: false });
const rules = (k: string): Row[] =>
  model.value!.rules.filter(
    (r: Row) => r.menu === k && r.roles.includes(f.value.template),
  );
function open(kind: string, row: Row = {}) {
  const selected = roles(row.login).filter((a) => !expired(a));
  fault.value = '';
  f.value = {
    enabled: true,
    lines: [],
    zones: [],
    menus: [],
    actions: [],
    template: 'leader',
    ...JSON.parse(JSON.stringify(row)),
    kind,
    note: '',
    unit: row.unit_id,
    post: row.post_id,
    fullName: row.full_name,
    checked: selected.map((a) => a.role_id),
    deadlines: Object.fromEntries(
      selected.map((a) => [a.role_id, a.until_at ? toLocal(a.until_at) : '']),
    ),
  };
  if (kind === 'disconnect') f.value.session = row.id;
  nextTick(() => dialog.value?.showModal());
}
async function save() {
  if (saving.value || props.offline) return;
  saving.value = true;
  fault.value = '';
  const payload = { ...f.value };
  try {
    if (payload.kind === 'member') {
      payload.emergency = !!supervisor.value && !!payload.emergency;
      payload.assignments = payload.checked.map((role: string) => ({
        role,
        until: payload.deadlines[role]
          ? new Date(payload.deadlines[role]).toISOString()
          : null,
      }));
    }
    if (payload.kind === 'role')
      payload.actions = payload.actions.filter((a: string) =>
        model.value!.rules.some(
          (r: Row) =>
            r.code === a &&
            payload.menus.includes(r.menu) &&
            r.roles.includes(payload.template),
        ),
      );
    await request('security', payload);
    dialog.value?.close();
    emit('toast', '已保存并记入操作日志');
    emit('reload');
    page.value = 0;
    search.value = '';
    await read();
  } catch (e: any) {
    fault.value = e.message;
  } finally {
    saving.value = false;
  }
}
function condition(u: Row) {
  return !u.enabled
    ? '已停用'
    : u.retry_after && Date.parse(u.retry_after) > Date.now()
      ? '锁定中'
      : '已启用';
}
</script>
<template>
  <section class="security">
    <div class="spread">
      <div>
        <h1>系统管理</h1>
        <p>组织与人员 · 角色授权 · 访问审计</p>
      </div>
      <div class="tools">
        <button class="btn" @click="read" :disabled="offline || pending">
          <RefreshCw :size="15" />刷新</button
        ><button class="btn" @click="emit('legacy')">固定岗位账号</button>
      </div>
    </div>
    <p v-if="offline || err" class="warning">
      {{ offline ? '账号和权限管理需要联网' : err }}
    </p>
    <template v-if="model">
      <div class="summary">
        <button
          class="card"
          v-for="[key, label, value, icon] in cards"
          @click="tab = key"
        >
          <component :is="icon" :size="20" /><span>{{ label }}</span
          ><strong>{{ value }}</strong>
        </button>
      </div>
      <div class="card">
        <div class="tabs">
          <button
            v-for="(label, k) in tabs"
            :class="{ on: tab === k }"
            @click="tab = String(k)"
          >
            {{ label }}
          </button>
        </div>
        <GovernanceBoard v-if="tab==='governance'" :key="ticket" @sessions="tab='sessions'"/>
        <template v-else>
        <div class="spread toolbar">
          <div class="tools">
            <input
              v-if="tab !== 'policy'"
              v-model.trim="search"
              type="search"
              placeholder="搜索名称、账号或说明"
            /><span v-if="tab !== 'policy'">{{ list.length }} 条</span>
            <strong v-else>登录与密码要求</strong>
          </div>
          <button
            class="primary"
            v-if="kinds[tab]"
            @click="open(kinds[tab], tab === 'policy' ? data.policy : {})"
          >
            <Plus v-if="tab !== 'policy'" :size="15" />{{
              tab === 'policy'
                ? '编辑策略'
                : tab === 'users'
                  ? '新增用户'
                  : '新增' + titles[kinds[tab]]
            }}
          </button>
        </div>
        <p class="hint" v-if="tab === 'users'">
          自定义用户先建部门、岗位和角色，再按人分配。固定岗位账号沿用原权限，内置演示身份不计入实名账号。
        </p>
        <p class="hint" v-if="tab === 'assignments'">
          在用户管理中勾选角色并填写截止时间即为临时授权。取消勾选并保存可提前撤销。
        </p>
        <p class="hint" v-if="tab === 'sessions'">
          显示最近活跃的 500
          个有效会话。最后活动每分钟更新。强制下线将冻结该账号所有未交账离线额度。
        </p>
        <p class="hint" v-if="tab === 'roles'">
          岗位模板限定可选操作。勾选菜单可查看该模块，业务按钮和接口按具体操作授权。
        </p>
        <div class="settings" v-if="tab === 'policy'">
          <div>
            最短密码<strong>{{ data.policy.minimum }} 位</strong>
          </div>
          <div>
            字符要求<strong>{{
              data.policy.mixed ? '字母、数字、符号' : '仅限制长度'
            }}</strong>
          </div>
          <div>
            连续失败<strong>{{ data.policy.attempts }} 次</strong>
          </div>
          <div>
            暂停登录<strong>{{ data.policy.lock_minutes }} 分钟</strong>
          </div>
        </div>
        <div class="scroll" v-else>
          <table>
            <thead>
              <tr v-if="tab === 'users'">
                <th>人员 / 账号</th>
                <th>部门 · 岗位</th>
                <th>角色</th>
                <th>应急授权</th>
                <th>状态</th>
                <th>管理</th>
              </tr>
              <tr v-else-if="tab === 'units'">
                <th>部门</th>
                <th>上级</th>
                <th>产线范围</th>
                <th>仓区范围</th>
                <th>操作</th>
              </tr>
              <tr v-else-if="tab === 'posts'">
                <th>岗位</th>
                <th>类别</th>
                <th>操作</th>
              </tr>
              <tr v-else-if="tab === 'roles'">
                <th>角色</th>
                <th>模板</th>
                <th>可见菜单</th>
                <th>操作数</th>
                <th>状态</th>
                <th>操作</th>
              </tr>
              <tr v-else-if="tab === 'assignments'">
                <th>账号</th>
                <th>角色</th>
                <th>截止时间</th>
                <th>状态</th>
                <th>操作</th>
              </tr>
              <tr v-else-if="tab === 'sessions'">
                <th>账号</th>
                <th>入口</th>
                <th>登录时间</th>
                <th>最后活动</th>
                <th>操作</th>
              </tr>
              <tr v-else-if="tab === 'logins'">
                <th>时间</th>
                <th>账号</th>
                <th>入口</th>
                <th>结果</th>
              </tr>
              <tr v-else>
                <th>时间</th>
                <th>操作人</th>
                <th>权限变更记录</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="r in list.slice(page * 20, page * 20 + 20)">
                <template v-if="tab === 'users'"
                  ><td>
                    <b>{{ r.full_name }}</b
                    ><small>{{ r.login }}</small>
                  </td>
                  <td>
                    {{ title('units', r.unit_id) }} ·
                    {{ title('posts', r.post_id) }}
                  </td>
                  <td class="wrap">
                    <template v-if="r.role_key === 'custom'"
                      ><span v-for="a in roles(r.login)" class="badge"
                        >{{ title('roles', a.role_id)
                        }}{{
                          expired(a) ? ' · 已到期' : a.until_at ? ' · 临时' : ''
                        }}</span
                      >{{ roles(r.login).length ? '' : '未分配' }}</template
                    ><template v-else
                      >{{ session.roles[r.role_key] }} · 固定</template
                    >
                  </td>
                  <td>{{ r.emergency ? '已授权' : '—' }}</td>
                  <td>
                    <span
                      class="pill"
                      :class="{ warn: condition(r) !== '已启用' }"
                      >{{ condition(r) }}</span
                    >
                  </td>
                  <td>
                    <button
                      v-if="r.role_key === 'custom'"
                      class="link"
                      @click="open('member', r)"
                    >
                      编辑授权
                    </button>
                    <button
                      v-else-if="
                        r.role_key !== 'admin' && !session.roles[r.login]
                      "
                      class="link"
                      @click="open('member', r)"
                    >
                      转自定义
                    </button>
                    <button v-else class="link" @click="emit('legacy')">
                      固定岗位
                    </button>
                  </td></template
                >
                <template v-else-if="tab === 'units'"
                  ><td>{{ r.name }}</td>
                  <td>{{ title('units', r.parent) }}</td>
                  <td class="wrap">{{ r.lines.join('、') || '无' }}</td>
                  <td>{{ r.zones.join('、') || '无' }}</td>
                  <td>
                    <button class="link" @click="open('unit', r)">编辑</button>
                  </td></template
                >
                <template v-else-if="tab === 'posts'"
                  ><td>{{ r.name }}</td>
                  <td>{{ r.supervisor ? '生产主管' : '普通岗位' }}</td>
                  <td>
                    <button class="link" @click="open('post', r)">编辑</button>
                  </td></template
                >
                <template v-else-if="tab === 'roles'"
                  ><td>{{ r.name }}</td>
                  <td>
                    {{
                      session.roles[r.template] ||
                      (r.template === 'hr' ? '人事专员' : r.template === 'rd' ? '研发员' : r.template === 'mechanic' ? '设备维修员' : r.template === 'sales'
                        ? '销售员'
                        : r.template === 'finance'
                          ? '财务'
                          : r.template === 'buyer'
                            ? '采购员'
                            : '业务维护')
                    }}
                  </td>
                  <td>
                    {{ r.menus.map((m: string) => model!.menus[m]).join('、') }}
                  </td>
                  <td>{{ r.actions.length }}</td>
                  <td>{{ r.enabled ? '启用' : '停用' }}</td>
                  <td>
                    <button class="link" @click="open('role', r)">
                      编辑权限
                    </button>
                  </td></template
                >
                <template v-else-if="tab === 'assignments'"
                  ><td>{{ r.login }}</td>
                  <td>{{ title('roles', r.role_id) }}</td>
                  <td>{{ isoTime(r.until_at) }}</td>
                  <td>
                    {{
                      expired(r)
                        ? '已到期'
                        : find('roles', r.role_id)?.enabled
                          ? '生效中'
                          : '角色停用'
                    }}
                  </td>
                  <td>
                    <button
                      class="link"
                      @click="
                        open(
                          'member',
                          rows('users').find((u) => u.login === r.login),
                        )
                      "
                    >
                      调整授权
                    </button>
                  </td></template
                >
                <template v-else-if="tab === 'sessions'"
                  ><td>{{ r.login }}</td>
                  <td>{{ r.onsite ? '厂内' : '远程' }}</td>
                  <td>{{ date(r.started) }}</td>
                  <td>{{ date(r.seen) }}</td>
                  <td>
                    <span v-if="r.current">当前会话</span
                    ><button v-else class="link" @click="open('disconnect', r)">
                      强制下线
                    </button>
                  </td></template
                >
                <template v-else-if="tab === 'logins'"
                  ><td>{{ isoTime(r.at) }}</td>
                  <td>{{ r.login }}</td>
                  <td>{{ r.onsite ? '厂内' : '远程' }}</td>
                  <td>{{ r.outcome }}</td></template
                >
                <template v-else
                  ><td>{{ isoTime(r.at) }}</td>
                  <td>{{ r.actor }}</td>
                  <td class="wrap">{{ r.note }}</td></template
                >
              </tr>
            </tbody>
          </table>
          <div class="empty" v-if="!list.length">暂无记录</div>
        </div>
        <div class="tools toolbar" v-if="list.length > 20">
          <button class="btn" :disabled="page === 0" @click="page--">
            上一页</button
          >第 {{ page + 1 }} 页<button
            class="btn"
            :disabled="page * 20 + 20 >= list.length"
            @click="page++"
          >
            下一页
          </button>
        </div>
      </template>
      </div></template
    >
    <dialog
      ref="dialog"
      @close="f = {}"
      @cancel="saving && $event.preventDefault()"
    >
      <form v-if="f.kind && model" @submit.prevent="save">
        <div class="spread">
          <h2>{{ titles[f.kind] }}</h2>
          <button
            type="button"
            class="plain"
            aria-label="关闭"
            :disabled="saving"
            @click="dialog?.close()"
          >
            <X :size="18" />
          </button>
        </div>
        <label v-if="['unit', 'post', 'role'].includes(f.kind)"
          >{{ titles[f.kind] }}名称<input
            required
            maxlength="60"
            v-model.trim="f.name"
        /></label>
        <template v-if="f.kind === 'unit'">
          <label
            >上级部门<select v-model="f.parent">
              <option :value="null">无上级</option>
              <option
                v-for="u in rows('units').filter((u) => u.id !== f.id)"
                :value="u.id"
              >
                {{ u.name }}
              </option>
            </select></label
          >
          <fieldset>
            <legend>允许访问的产线</legend>
            <div class="checks">
              <label v-for="l in lines"
                ><input type="checkbox" v-model="f.lines" :value="l.id" />{{
                  l.id
                }}
                号线</label
              >
            </div>
          </fieldset>
          <fieldset>
            <legend>允许访问的仓区</legend>
            <div class="checks">
              <label v-for="z in ['原料库', '冷库', '包材库']"
                ><input type="checkbox" v-model="f.zones" :value="z" />{{
                  z
                }}</label
              >
            </div>
          </fieldset>
          <small
            >不勾选表示无权访问。每个部门单独设置范围，上下级不自动继承。</small
          >
        </template>
        <label v-else-if="f.kind === 'post'" class="inline"
          ><input
            type="checkbox"
            v-model="f.supervisor"
          />生产主管岗位，可按人授予应急权限</label
        >
        <template v-else-if="f.kind === 'role'">
          <label
            >岗位模板<select v-model="f.template" @change="f.actions = []">
              <option
                v-for="k in [
                  'leader',
                  'operator',
                  'worker',
                  'warehouse',
                  'qc',
                  'viewer',
                  'data',
                  'buyer',
                  'finance',
                  'sales',
                  'mechanic',
                  'rd',
                  'hr',
                ]"
                :value="k"
              >
                {{
                  session.roles[k] ||
                  (k === 'hr' ? '人事专员' : k === 'rd' ? '研发员' : k === 'mechanic' ? '设备维修员' : k === 'sales'
                    ? '销售员'
                    : k === 'finance'
                      ? '财务'
                      : k === 'buyer'
                        ? '采购员'
                        : '业务维护')
                }}
              </option>
            </select></label
          >
          <label class="inline"
            ><input type="checkbox" v-model="f.enabled" />启用角色</label
          >
          <fieldset>
            <legend>菜单与操作权限</legend>
            <div v-for="(label, k) in model.menus" class="perm">
              <label class="inline"
                ><input type="checkbox" v-model="f.menus" :value="k" /><b>{{
                  label
                }}</b
                ><small v-if="model.globalMenus.includes(k)"
                  >全厂范围</small
                ></label
              >
              <div v-if="f.menus.includes(k)" class="checks">
                <label v-for="r in rules(String(k))"
                  ><input
                    type="checkbox"
                    v-model="f.actions"
                    :value="r.code"
                  />{{ r.title }}{{ r.emergency ? ' *' : '' }}</label
                ><small v-if="!rules(String(k)).length">只读</small>
              </div>
            </div>
          </fieldset>
          <small
            >标记全厂范围的菜单仅对已选全部产线和三个仓区的部门生效。星号操作还要求主管岗位及个人应急授权。授权离线预留时必须同时勾选扫码投料。</small
          >
        </template>
        <template v-else-if="f.kind === 'member'">
          <p
            v-if="
              !rows('units').length ||
              !rows('posts').length ||
              !rows('roles').length
            "
            class="warning"
          >
            请先在对应页新建部门、岗位和角色。
          </p>
          <div class="pair">
            <label
              >登录账号<input
                required
                v-model.trim="f.login"
                :disabled="!!f.revision"
                autocomplete="off"
                maxlength="32" /></label
            ><label
              >姓名<input required maxlength="40" v-model.trim="f.fullName"
            /></label>
            <label
              >所属部门<select required v-model="f.unit">
                <option v-for="u in rows('units')" :value="u.id">
                  {{ u.name }}
                </option>
              </select></label
            >
            <label
              >所属岗位<select required v-model="f.post">
                <option v-for="r in rows('posts')" :value="r.id">
                  {{ r.name }}
                </option>
              </select></label
            >
          </div>
          <label
            >{{ f.revision ? '重置密码（留空不改）' : '初始密码'
            }}<input
              :minlength="data.policy.minimum"
              :required="!f.revision"
              maxlength="200"
              autocomplete="new-password"
              v-model="f.password"
              type="password"
              :placeholder="
                '至少 ' +
                data.policy.minimum +
                ' 位' +
                (data.policy.mixed ? '，含字母、数字和符号' : '')
              "
          /></label>
          <div class="checks">
            <label><input type="checkbox" v-model="f.enabled" />启用账号</label>
            <label v-if="supervisor"
              ><input
                type="checkbox"
                v-model="f.emergency"
              />允许执行已分配的应急操作</label
            >
          </div>
          <fieldset>
            <legend>分配角色 · 截止时间留空为长期</legend>
            <div v-for="r in rows('roles')" class="perm spread">
              <label class="inline"
                ><input v-model="f.checked" type="checkbox" :value="r.id" />{{
                  r.name
                }}{{ r.enabled ? '' : '（已停用）' }}</label
              >
              <input
                v-if="f.checked.includes(r.id)"
                type="datetime-local"
                step="1"
                :aria-label="r.name + '截止时间'"
                v-model="f.deadlines[r.id]"
              />
            </div>
          </fieldset>
          <small
            >角色权限合并，数据受所属部门限制。取消全部勾选后无业务访问权。已过期角色不会续期。</small
          >
        </template>
        <template v-else-if="f.kind === 'policy'">
          <label
            >最短密码长度<input
              type="number"
              min="12"
              max="64"
              v-model.number="f.minimum"
              required
          /></label>
          <label
            >连续失败次数<input
              type="number"
              min="3"
              max="10"
              v-model.number="f.attempts"
              required
          /></label>
          <label
            >锁定分钟数<input
              type="number"
              min="1"
              max="120"
              v-model.number="f.lock_minutes"
              required
          /></label>
          <label class="inline"
            ><input
              type="checkbox"
              v-model="f.mixed"
            />新密码必须包含字母、数字和符号</label
          >
        </template>
        <p v-else-if="f.kind === 'disconnect'" class="warning">
          将结束
          {{ f.login }} 的本次会话，并阻止该账号未交账的离线额度继续使用。
        </p>
        <small v-if="f.revision && f.kind !== 'policy'"
          >保存后受影响账号须重新登录，未交账离线额度须核账。</small
        >
        <label
          >变更原因<input v-model.trim="f.note" required maxlength="200"
        /></label>
        <div v-if="fault" class="warning">{{ fault }}</div>
        <div class="tools end">
          <button
            type="button"
            class="btn"
            :disabled="saving"
            @click="dialog?.close()"
          >
            取消</button
          ><button class="primary" :disabled="saving || offline">
            {{
              saving ? '保存中…' : f.kind === 'disconnect' ? '确认下线' : '保存'
            }}
          </button>
        </div>
      </form>
    </dialog>
  </section>
</template>
<style scoped>
.security {
  min-width: 0;
}
p,
.toolbar,
small {
  font-size: 13px;
  color: #607389;
}
small {
  display: block;
  font-weight: 400;
}
.spread,
.tools,
.inline,
.checks {
  gap: 10px;
  flex-wrap: wrap;
}
.summary {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 14px;
  margin: 18px 0;
}
.summary button {
  padding: 17px 20px;
  display: grid;
  grid-template-columns: 1fr auto;
  text-align: left;
  font-size: 13px;
  color: #637488;
}
.summary svg {
  color: #098b78;
  grid-area: 1/2/3/3;
}
.summary strong {
  font-size: 25px;
  color: #183148;
}
.summary button:hover {
  border-color: #0d9681;
}
.tabs {
  display: flex;
  flex-wrap: wrap;
  border-bottom: 1px solid #e4eaf0;
  padding: 0 10px;
}
.tabs button {
  padding: 14px 12px;
  color: #53687c;
  border-bottom: 3px solid transparent;
  font-size: 14px;
}
.tabs .on {
  color: #008a74;
  border-color: #008a74;
  font-weight: 650;
}
.toolbar {
  padding: 15px 18px;
}
.hint {
  padding: 0 18px 12px;
  margin: 0;
}
.wrap {
  white-space: normal;
  max-width: 630px;
  overflow-wrap: anywhere;
}
.badge {
  display: inline-block;
  background: #e9f6f2;
  color: #0b7566;
  border-radius: 6px;
  padding: 4px 9px;
  margin: 3px;
}
.settings,
.pair {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px;
}
.settings {
  padding: 16px;
}
.settings div {
  background: #f4f7fa;
  padding: 18px;
  border-radius: 10px;
}
.settings strong {
  display: block;
  margin-top: 7px;
}
dialog {
  width: min(600px, 95vw);
  max-height: 92dvh;
  border: 0;
  border-radius: 16px;
  padding: 24px;
  color: #20364a;
}
dialog::backdrop {
  background: #0c223880;
}
form,
label {
  display: grid;
  gap: 7px;
  font-size: 13px;
}
form {
  gap: 14px;
}
fieldset {
  min-width: 0;
  border: 1px solid #dce4ec;
  border-radius: 9px;
  padding: 14px;
}
.checks,
.checks label,
.inline {
  display: flex;
  align-items: center;
}
.checks {
  gap: 12px 18px;
}
input[type='checkbox'] {
  margin: 0;
  accent-color: #078975;
  width: 16px;
  height: 16px;
}
.perm {
  padding: 9px 0;
  border-bottom: 1px solid #edf1f4;
}
.perm:last-child {
  border: 0;
}
.perm .checks {
  padding: 10px 0 0 26px;
}
@media (max-width: 720px) {
  .summary {
    grid-template-columns: repeat(2, 1fr);
    gap: 8px;
  }
  .summary button {
    padding: 12px;
  }
  .tabs button {
    padding: 10px 7px;
    font-size: 13px;
  }
  .pair {
    grid-template-columns: 1fr;
  }
  dialog {
    padding: 16px;
  }
  .settings {
    grid-template-columns: 1fr;
  }
}
</style>
