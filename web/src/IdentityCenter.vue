<script setup lang="ts">
import { computed, onMounted, ref, onScopeDispose } from 'vue'
import { ShieldCheck, X, Laptop, KeyRound, History } from 'lucide-vue-next'
import QRCode from 'qrcode'
import { request, type Row } from './api'
const props=defineProps<{session:Row,offline:boolean}>()
const emit=defineEmits<{close:[]}>()
const panel=ref<HTMLDialogElement>()
const info=ref<Row>(), policy=ref<Row>({})
const password=ref(''), code=ref(''), image=ref(''), secret=ref('')
const tab=ref('验证器'), target=ref(''), note=ref(''), busy=ref(false)
const error=ref(''), success=ref('')
const tabs=computed(()=>['验证器','登录设备','访问记录',...(props.session.roleKey==='admin'?['认证策略']:[])])
const editable=computed(()=>props.session.onsite && !props.session.simulation && !props.offline)
let closed=false
function clear(){
  password.value=code.value=image.value=secret.value=note.value=target.value=''
}
onScopeDispose(()=>{closed=true;clear()})
async function load(){
  const details=await request('identity')
  if(closed)return
  info.value=details
  policy.value={admin:details.policy.admin_required,remote:details.policy.remote_required,
    idle:details.policy.idle_minutes,revision:details.policy.revision}
}
async function run(mode:string, extra:Row={}){
  if (busy.value || props.offline) return
  if (['reset','disable','revoke'].includes(mode) && !confirm(mode==='revoke'?'撤销所选设备的登录会话？':mode==='reset'?'重置该账号的验证器并终止其全部登录会话？':'解除验证器并终止其他登录会话？')) return
  busy.value=true
  success.value=error.value=''
  try {
    const result=await request('identity',{mode,...extra})
    if(closed)return
    if(mode==='begin'){
      const uri=await QRCode.toDataURL(result.uri,{width:176,margin:3})
      if(!closed){image.value=uri; secret.value=result.secret}
      return
    }
    clear()
    await load()
    success.value=({confirm:'验证器绑定成功',disable:'已解除绑定',reset:'已重置验证器',policy:'认证策略已保存',revoke:'会话已撤销'} as Row)[mode]
  }catch(e:any){error.value=e.message}
  finally{busy.value=false;code.value=password.value=''}
}
onMounted(async()=>{
  panel.value?.showModal()
  try{await load()}catch(e:any){error.value=e.message}
})
</script>
<template>
<dialog ref="panel" class="id68" aria-label="账号安全" @close="emit('close')">
  <div class="idTitle"><ShieldCheck/><strong>账号安全</strong><small>{{ session.user }}</small>
    <button type="button" class="plain" aria-label="关闭账号安全" @click="panel?.close()"><X :size="18"/></button>
  </div>
  <div class="idTabs">
    <button v-for="t in tabs" :key="t" :disabled="busy" :aria-pressed="tab===t"
      @click="clear();tab=t;success=error=''">{{t}}</button>
  </div>
  <section v-if="info">
    <template v-if="tab==='验证器'">
      <h3><KeyRound :size="18"/>动态验证 · {{info.enrolled?'已绑定':'未绑定'}}</h3>
      <p v-if="session.simulation">演示身份仅供查看。请使用带密码的正式账号在厂内绑定验证器。</p>
      <p v-else-if="!editable">绑定和解除绑定需要使用厂内在线入口。</p>
      <form v-else-if="!info.enrolled && !secret" @submit.prevent="run('begin',{password})">
        <p>绑定后，密码登录和企业登录都需输入验证器的 6 位动态码。绑定时其他设备会退出登录。</p>
        <label>当前账号密码<input v-model="password" type="password" autocomplete="current-password" required maxlength="200"/></label>
        <button class="primary" :disabled="busy">开始绑定</button>
      </form>
      <form v-else @submit.prevent="run(info.enrolled?'disable':'confirm',{code})">
        <template v-if="secret">
          <p>使用验证器扫码，或在验证器中手动输入密钥。请在 5 分钟内验证，切勿转发或截屏。</p>
          <img :src="image" alt="验证器绑定二维码" width="176" height="176"/>
          <details><summary>手动输入密钥</summary><code>{{secret}}</code></details>
        </template>
        <p v-else>每个动态码只能使用一次。丢失设备时，请联系另一位已绑定的管理员。</p>
        <template v-if="!info.enrolled || !(info.policy.admin_required && session.roleKey==='admin')">
          <label>动态验证码<input v-model="code" type="text" inputmode="numeric" autocomplete="one-time-code" pattern="[0-9]{6}" required maxlength="6"/></label>
          <button :class="info.enrolled?'btn':'primary'" :disabled="busy">{{info.enrolled?'解除绑定':'确认绑定'}}</button>
        </template>
        <p v-else>管理员强制验证已开启。</p>
      </form>
    </template>
    <template v-else-if="tab==='登录设备'">
      <h3><Laptop :size="18"/>有效会话</h3>
      <div v-for="s in info.sessions" :key="s.id" class="idRow">
        <div><b>{{s.onsite?'厂内':'远程'}} · {{s.method==='oidc'?'企业登录':s.method==='demo'?'本机演示':'密码登录'}}{{s.factor_verified?' · 已验证':''}}</b>
          <small>最近请求 {{new Date(s.seen).toLocaleString()}}</small></div>
        <small v-if="s.current_session">当前设备</small>
        <button v-else type="button" class="btn" :disabled="busy || offline" @click="run('revoke',{id:s.id})">撤销</button>
      </div>
    </template>
    <template v-else-if="tab==='访问记录'">
      <h3><History :size="18"/>最近 15 条记录</h3>
      <div v-for="a in info.history" :key="a.id" class="idRow"><span>{{a.outcome}}</span>
        <small>{{a.onsite?'厂内':'远程'}} · {{new Date(a.at).toLocaleString()}}</small></div>
    </template>
    <template v-else>
      <h3>强制验证范围</h3>
      <p>默认自愿绑定。未绑定的已启用管理员有 {{info.missing_admins}} 人。启用后，不再符合要求的会话会失效。</p>
      <p v-if="!editable || !info.enrolled">仅限已绑定验证器的正式管理员在厂内修改。</p>
      <fieldset :disabled="busy || !editable || !info.enrolled">
        <form @submit.prevent="run('policy',{...policy,note})">
          <label><input type="checkbox" v-model="policy.admin"/> 管理员强制验证</label>
          <label><input type="checkbox" v-model="policy.remote"/> 远程访问强制验证</label>
          <label>请求空闲时限（分钟）<input type="number" v-model.number="policy.idle" min="0" max="600" required/></label>
          <small>填 0 关闭，或填 5 至 600。后台轮询也算请求，登录最长 10 小时。</small>
          <label>变更原因<input v-model.trim="note" required maxlength="180"/></label>
          <button class="primary">保存策略</button>
        </form>
        <details><summary>丢失设备恢复</summary>
          <form @submit.prevent="run('reset',{login:target,note})">
            <label>待重置账号<input v-model.trim="target" required maxlength="32"/></label>
            <label>重置原因<input v-model.trim="note" required maxlength="180"/></label>
            <button class="btn">重置验证器</button>
          </form>
        </details>
      </fieldset>
    </template>
  </section>
  <p v-if="error" role="alert" class="dangertext">{{error}}</p>
  <p v-if="success" role="status">{{success}}</p>
</dialog>
</template>
<style scoped>
.id68{width:min(550px,94vw);max-height:88dvh;border:0;border-radius:16px;color:#173b35;padding:20px;overflow:auto;margin:auto}
.id68::backdrop{background:#102e3b70}
.idTitle,.idRow,.idTabs,.id68 h3{display:flex;gap:10px;align-items:center}
.idTitle strong{font-size:19px}.idTitle button{margin-left:auto}
.idTabs{margin:16px 0;border-bottom:1px solid #dce6e0;gap:4px}
.idTabs button{flex:1;padding:10px 0;color:#58706d;border:0;background:transparent;border-bottom:3px solid transparent;font-size:13px}
.idTabs [aria-pressed=true]{border-color:#097363;color:#086955;font-weight:700}
.id68 p,.id68 small{font-size:13px;line-height:1.6}.id68 small{display:block;color:#526865}
.id68 form,.id68 section,.id68 fieldset{display:grid;gap:12px;min-width:0;padding:0;border:0}
.id68 img{margin:auto}.id68 code{overflow-wrap:anywhere}.id68 summary{padding:8px 0;cursor:pointer}
.id68 input:not([type=checkbox]){width:100%;display:block;margin-top:6px}
.id68 input[type=checkbox]{width:16px;height:16px;vertical-align:middle}
.idRow{justify-content:space-between;flex-wrap:wrap;padding-bottom:8px;border-bottom:1px solid #e3ebe7}
</style>
