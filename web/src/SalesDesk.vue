<script setup lang="ts">
import {ref,computed,watch,onBeforeUnmount,nextTick} from 'vue';
import {RefreshCw,Search,X,Plus,ArrowRight} from 'lucide-vue-next';
import {actions,request,terminal,date,type Row} from './api';
const p=defineProps<{menu:string,session:Row,device:string,onsite:boolean,offline:boolean}>();
const emit=defineEmits(['reload','toast']);
const menus:Record<string,string[][]>={
 sales:[['orders','销售订单'],['customers','客户档案'],['prices','销售价格']],
 delivery:[['orders','待交与已交'],['shipments','出货明细'],['returns','退换与补发']],
 receivables:[['balances','应收台账'],['credit','信用预警'],['history','收退款记录']],
 profit:[['products','产品毛利'],['customers','客户毛利'],['orders','订单毛利']]
};
const titles:Row={sales:'销售管理',delivery:'销售交付',receivables:'应收管理',profit:'经营驾驶舱'};
const lead:Row={sales:'按客户和产品定价，确认销售单后可在生产计划中排产。',delivery:'厂内联网交付。退回成品须单独隔离，不恢复可售库存。',receivables:'首笔发货起算账期，正余额待收，负余额待退。仅登记已发生的收退款。',profit:'累计已关联出货 · 以最新批次核算结果估算销售毛利 · 人民币'};
const tabs=menus[p.menu],tab=ref(tabs[0][0]),q=ref(''),page=ref(0),data=ref<Row>({}),loading=ref(false),error=ref('');
const rows=computed<Row[]>(()=>data.value.rows||[]);
const busy=ref(false),dialog=ref<HTMLDialogElement>(),op=ref(''),form=ref<Row>({}),target=ref<Row>({}),failure=ref(''),retry=ref<Row>();
const current=computed(()=>data.value.prices?.find((x:Row)=>x.customer===form.value.customer&&x.product===form.value.product));
const cash=(n:number,d=2)=>n==null?'待核算':'¥'+n.toLocaleString('zh-CN',{minimumFractionDigits:d,maximumFractionDigits:d});
function may(k:string){
 if(p.session.can)return p.session.can(k);
 const role=p.session.roleKey;
 if(['ship','salesReturn'].includes(k))return p.onsite&&['admin','warehouse'].includes(role);
 return role==='admin'||(role==='leader'&&['customerSave','salesPrice','sell'].includes(k))
}
let token=0,timer=0;
async function read(){
 clearTimeout(timer);const n=++token;
 if(p.offline)return;
 loading.value=true;
 try{
 const response=await request(p.menu+'?'+new URLSearchParams({section:tab.value,q:q.value,page:String(page.value)}));
 if(n===token){data.value=response;error.value=''}
 }catch(e:any){if(n===token){error.value=e.message;data.value={}}}
 finally{if(n===token)loading.value=false}
}
watch(q,()=>{++token;clearTimeout(timer);page.value=0;timer=window.setTimeout(read,200)},{flush:'sync'});
watch(()=>p.offline,read,{immediate:true});
onBeforeUnmount(()=>{++token;clearTimeout(timer)});
function go(section:string,filter=''){q.value=filter;page.value=0;tab.value=section;data.value={};read()}
function open(k:string,r:Row={}){
 if(p.offline||busy.value||!may(k))return;
 const today=data.value.today;
 const fields:Row={
 customerSave:{customer:r.name||'',contact:r.contact,phone:r.phone,address:r.address,days:r.days??30,credit:r.credit??0,enabled:r.enabled??true,revision:r.revision||0},
 salesPrice:{customer:r.customer||'',product:r.product||'',valid:r.valid||today,price:r.price},
 sell:{customer:r.customer||'',product:r.product||'',qty:r.qty,due:r.due||today,sale:r.code},
 ship:{customer:r.customer,sale:r.sale||r.code,exchange:r.sale?r.code:undefined,qty:r.pending??r.remaining},
 salesReturn:{batch:r.batch,slip:r.slip,kind:'退货',qty:r.eligible},
 collection:{sale:r.code,revision:r.revision,kind:r.balance>0?'收款':'退款',booked:today,amount:Math.abs(r.balance)}
 };
 target.value=r;form.value={id:crypto.randomUUID(),terminal,device:p.device,note:'',...fields[k]};
 failure.value='';retry.value=undefined;op.value=k;nextTick(()=>dialog.value?.showModal())
}
function close(){if(busy.value)return;dialog.value?.close();op.value='';retry.value=undefined}
async function save(){
 const k=op.value;if(!may(k)||p.offline||busy.value)return;
 const payload=retry.value||{...form.value};
 if(!retry.value&&['salesPrice','sell'].includes(k))payload.version=current.value?.version||0;
 busy.value=true;failure.value='';
 try{
 const res=await request('actions/'+k,payload);
 if(!res.ok||res.id!==payload.id)throw Error('未收到确认');
 busy.value=false;close();
 emit('toast',actions[k]+'成功 '+(res.returnCode||res.slip||res.sale||''));
 if(k==='ship')go('shipments',res.slip);
 else if(k==='salesReturn')go('returns',res.returnCode);
 else if(k==='sell')go('orders',res.sale);
 else if(k==='collection')go('history',payload.reference);
 else await read();
 emit('reload')
 }catch(e:any){
 if(!e.status||e.status>=500){retry.value=payload;failure.value='回执未确认，请使用原操作号重试。'}
 else {failure.value=e.message;retry.value=undefined}
 }finally{busy.value=false}
}
</script>
<template>
<section class="fin salesdesk">
<div class="spreadline"><div><h1>{{titles[menu]}}</h1><p>{{lead[menu]}}</p></div>
<div class="inlineops"><a v-if="menu==='profit'&&(!session.menu||session.menu('overview'))" class="link" href="#overview">查看产线趋势与预警</a><button class="btn" @click="read" :disabled="offline||loading"><RefreshCw :size="15"/>刷新</button>
<template v-if="menu==='sales'">
<button v-if="tab==='orders'&&may('sell')" class="primary" @click="open('sell')" :disabled="offline||loading"><Plus :size="15"/>新建销售单</button>
<button v-if="tab==='customers'&&may('customerSave')" class="primary" @click="open('customerSave')" :disabled="offline||loading"><Plus :size="15"/>新增客户</button>
<button v-if="tab==='prices'&&may('salesPrice')" class="primary" @click="open('salesPrice')" :disabled="offline||loading"><Plus :size="15"/>新增价格</button>
</template></div></div>
<div class="switcher"><button v-for="[id,name] in tabs" :key="id" :class="{chosen:id===tab}" @click="go(id)">{{name}}</button></div>
<div class="spreadline"><label class="filterbox"><Search :size="16"/><input type="search" v-model="q" maxlength="100" :placeholder="['customers','credit'].includes(tab)&&menu!=='profit'?'客户名称':'客户、单号或产品编码'"/></label><small>第 {{page+1}} 页</small></div>
<p v-if="error||offline" class="warning">{{offline?'已断网，请联网后再操作。':error}}</p>
<template v-if="menu==='profit'&&data.rows">
<div class="metrics">
<div>销售净额<b>{{cash(data.revenue)}}</b><small>{{data.orders}} 张已发货订单</small></div>
<div>销售毛利<b>{{cash(data.profit)}}</b><small>{{data.missing}} 单缺成本</small></div>
<div>待收款<b>{{cash(data.outstanding)}}</b><small>逾期 {{cash(data.overdue)}}</small></div>
</div>
<p>核算版本 {{data.run||'暂无'}} · 全厂逾期未交 {{data.lateorders}} 单 · 未关联出货 {{data.unlinked}} 笔未计入。退货扣减收入，隔离品与补发均保留成本。</p>
</template>
<div v-if="!rows.length&&!error" class="blank">{{loading?'读取中…':'暂无匹配记录'}}</div>
<article v-for="r in rows" :key="r.label||r.code||r.operation||r.slip||(r.customer&&r.version?r.customer+r.product+r.version:r.name)">
<template v-if="menu==='profit'">
<div class="spreadline"><b>{{r.label}} {{tab==='customers'?'':'· '+r.names}}</b>
<strong :class="{warn:r.profit<0||r.missing}">毛利 {{cash(r.profit)}}</strong></div>
<p>{{r.orders}} 单 · 发货 {{r.sent}} 箱 · 退货 {{r.returned}} 箱 · 补发 {{r.replaced}} 箱 {{r.missing?' · 缺成本 '+r.missing+' 单':''}}</p>
<div class="figures"><div>销售净额<b>{{cash(r.revenue)}}</b></div><div>出货成本<b>{{cash(r.cost)}}</b></div><div>毛利率<b>{{r.margin==null?'—':r.margin+'%'}}</b></div></div>
<div class="meter" v-if="r.revenue>0"><div :style="{width:100*r.revenue/data.revenue+'%'}"/></div>
<div class="spreadline"><small>{{data.revenue?'占筛选收入 '+(100*r.revenue/data.revenue).toFixed(1)+'%':'无销售净额'}}</small>
<button v-if="tab!=='orders'" class="link" @click="go('orders',r.label)">查看订单<ArrowRight :size="14"/></button><span v-else>{{r.customer}}</span></div>
</template>
<template v-else-if="tab==='customers'||tab==='credit'">
<div class="spreadline"><b>{{r.name}}</b><strong :class="{warn:r.excess||r.late||r.enabled===false}">{{r.enabled===false?'已停用':r.excess?'超额 '+cash(r.excess):r.late?'存在逾期':'额度内'}}</strong></div>
<p v-if="tab==='customers'">{{r.contact}} · {{r.phone}} · {{r.address}}</p>
<div class="figures"><div>信用额度<b>{{cash(r.credit)}}</b></div><div>账期<b>{{r.days}} 天</b></div><div>待收<b>{{cash(r.outstanding)}}</b></div><div>逾期<b>{{cash(r.late)}}</b></div><div>待退款<b>{{cash(r.refunds)}}</b></div></div>
<div class="inlineops"><button v-if="tab==='customers'&&may('customerSave')" class="btn" :disabled="offline" @click="open('customerSave',r)">编辑档案</button>
<button class="link" @click="go(tab==='credit'?'balances':'orders',r.name)">查看明细</button></div>
</template>
<template v-else-if="tab==='prices'">
<div class="spreadline"><b>{{r.customer}} · {{r.name}}</b><strong>{{cash(r.price,4)}} / 箱</strong></div>
<p>{{r.product}} · 第 {{r.version}} 版 · 有效至 {{r.valid}} · {{!r.latest?'历史价':!r.enabled||r.valid<data.today?'失效':'当前价'}} · {{r.actor}} · {{r.note}}</p>
<button class="link" v-if="r.latest&&r.enabled&&may('salesPrice')" :disabled="offline" @click="open('salesPrice',r)">调整价格</button>
</template>
<template v-else-if="tab==='orders'">
<div class="spreadline"><b>{{r.customer}} · {{r.code}}</b>
<strong :class="{warn:!r.cancelled&&r.remaining+r.exchange_due>0&&r.due<data.today}">{{r.cancelled?'已取消':menu==='sales'&&r.price==null?'待定价':r.exchange_due?'待补发':!r.remaining?'交付完结':r.due<data.today?'已逾期':r.sent?'部分交付':'待发货'}}</strong></div>
<p>{{r.product}} · {{r.name}} · 交期 {{r.due}} {{r.price!=null?' · 锁定单价 '+cash(r.price,4)+' · 销售净额 '+cash(r.revenue):''}}</p>
<p class="warn" v-if="r.excess||r.late">客户超额 {{cash(r.excess)}} · 逾期 {{cash(r.late)}}</p>
<div class="figures"><div>订购<b>{{r.qty}} 箱</b></div><div>已发<b>{{r.sent}} 箱</b></div><div>退货<b>{{r.returned}} 箱</b></div><div>待交<b>{{r.cancelled?0:r.remaining}} 箱</b></div><div>待补发<b>{{r.exchange_due}} 箱</b></div></div>
<button class="btn" v-if="menu==='sales'&&r.price==null&&!r.cancelled&&may('sell')" :disabled="offline" @click="open('sell',r)">按现价确认</button>
<div class="inlineops" v-if="menu==='delivery'"><button v-if="r.remaining&&may('ship')" class="primary" :disabled="offline" @click="open('ship',r)">按单发货</button><button class="link" @click="go('shipments',r.code)">出货明细</button><button class="link" v-if="r.exchange_due" @click="go('returns',r.code)">查看补发</button></div>
</template>
<template v-else-if="tab==='shipments'">
<div class="spreadline"><b>{{r.customer}} · {{r.slip}}</b><strong>{{r.qty}} 箱{{r.exchange?' · 补发':''}}</strong></div>
<p>{{r.sale||'历史或未关联出货'}} · {{r.batch}} · {{date(r.at)}} {{r.blocked?' · 召回隔离':''}}</p>
<p v-if="r.sale">可退换 {{r.eligible}} 箱 · 已退 {{r.returned}} 箱 · 已换 {{r.exchanged}} 箱</p>
<button v-if="r.eligible&&!r.blocked&&may('salesReturn')" class="btn" :disabled="offline" @click="open('salesReturn',r)">登记退换货</button>
</template>
<template v-else-if="tab==='returns'">
<div class="spreadline"><b>{{r.customer}} · {{r.code}}</b><strong>{{r.kind}}隔离 {{r.qty}} 箱</strong></div>
<p>{{r.sale}} · {{r.slip}} · {{r.batch}} · 凭证 {{r.reference}} · {{r.actor}} · {{r.note}}</p>
<button v-if="r.pending&&may('ship')" class="primary" :disabled="offline" @click="open('ship',r)">补发 {{r.pending}} 箱</button>
</template>
<template v-else-if="tab==='balances'">
<div class="spreadline"><b>{{r.customer}} · {{r.code}}</b><strong :class="{warn:r.balance<0||r.balance>0&&r.overdue>0}">{{!r.balance?'已结清':r.balance<0?'待退款 '+cash(-r.balance):'待收 '+cash(r.balance)}}</strong></div>
<p>{{r.name}} · 净额 {{cash(r.revenue)}} · 净收 {{cash(r.paid)}} · 到期 {{r.maturity}} {{r.balance>0&&r.overdue>0?' · 逾期 '+r.overdue+' 天':''}}</p>
<div class="inlineops"><button class="btn" v-if="r.balance&&may('collection')" :disabled="offline" @click="open('collection',r)">{{r.balance>0?'登记收款':'登记退款'}}</button><button class="link" @click="go('history',r.code)">查看记录</button></div>
</template>
<template v-else><div class="spreadline"><b>{{r.customer}} · {{r.kind}} · {{r.reference}}</b><strong>{{cash(r.amount)}}</strong></div><p>{{r.sale}} · {{r.booked}} · {{r.actor}} · {{r.note}}</p></template>
</article>
<div class="spreadline"><button class="btn" :disabled="!page||loading" @click="page--;read()">上一页</button><button class="btn" :disabled="!data.more||loading" @click="page++;read()">下一页</button></div>
<dialog ref="dialog" @cancel.prevent="close"><form v-if="op" @submit.prevent="save">
<div class="spreadline"><h2>{{actions[op]}}</h2><button type="button" class="btn" @click="close" :disabled="busy" aria-label="关闭"><X :size="16"/></button></div>
<fieldset :disabled="busy||!!retry">
<template v-if="op==='customerSave'">
<label>客户全称<input v-model.trim="form.customer" :readonly="!!form.revision" required maxlength="120"/></label>
<label>联系人<input v-model="form.contact" required maxlength="80"/></label>
<label>电话<input v-model="form.phone" required maxlength="40"/></label>
<label>收货地址<input v-model="form.address" required maxlength="200"/></label>
<label>信用额度（元）<input type="number" min="0" step="0.01" v-model="form.credit" required/></label>
<label>账期（天）<input type="number" min="0" max="3650" v-model="form.days" required/></label>
<label>合作状态<select v-model="form.enabled"><option :value="true">启用</option><option :value="false">停用</option></select></label>
</template>
<template v-if="op==='salesPrice'||op==='sell'">
<label>客户<select required v-model="form.customer" :disabled="!!form.sale"><option value="">请先建档</option><option v-for="c in data.customers" :key="c">{{c}}</option></select></label>
<label>销售产品<select required v-model="form.product" :disabled="!!form.sale"><option value="">请选择成品</option><option v-for="m in data.products" :key="m.code" :value="m.code">{{m.code}} · {{m.name}}</option></select></label>
<p>{{current?'第 '+current.version+' 版 · '+cash(current.price,4)+' / 箱 · 有效至 '+current.valid:'暂无报价，请先维护销售价格'}}</p>
<template v-if="op==='salesPrice'">
<label>每箱单价（元）<input required type="number" v-model="form.price" step="0.0001" min="0.0001"/></label>
<label>价格有效至<input required type="date" :min="data.today" v-model="form.valid"/></label>
</template>
<template v-else><label>订单数量（箱）<input type="number" min="1" required v-model="form.qty" :readonly="!!form.sale"/></label>
<label>交货日期<input type="date" v-model="form.due" :min="form.sale?undefined:data.today" :readonly="!!form.sale" required/></label>
<p v-if="form.sale">确认前核对有无历史未关联出货，防止重复发货。</p></template>
</template>
<template v-if="op==='ship'||op==='salesReturn'">
<p>{{target.customer}} · {{target.product}} · {{target.sale||target.code}}</p>
<label v-if="op==='ship'">已放行批号<input v-model.trim="form.batch" required placeholder="扫码或输入成品批号"/></label>
<template v-else><label>退换类型<select v-model="form.kind"><option>退货</option><option>换货</option></select></label><p>确认实物已回厂并单独隔离。退货冲减货款，换货须另行补发。</p></template>
<label>本次数量（箱）<input type="number" required min="1" :max="target.eligible??target.pending??target.remaining" v-model="form.qty"/></label>
</template>
<template v-if="op==='collection'">
<p>{{target.customer}} · {{target.code}} · {{form.kind}}</p>
<label>金额（元）<input required type="number" min="0.01" step="0.01" :max="Math.abs(target.balance)" v-model="form.amount"/></label>
<label>业务日期<input type="date" required :max="data.today" v-model="form.booked"/></label>
</template>
<label v-if="op==='collection'||op==='salesReturn'">凭证号<input v-model.trim="form.reference" maxlength="80" required/></label>
<label>操作说明<input v-model.trim="form.note" maxlength="200" required/></label>
</fieldset>
<p class="warning" v-if="failure">{{failure}}</p>
<button class="primary wide" :disabled="offline||busy||op==='sell'&&(!current||current.valid<data.today)">{{retry?'重试原操作':actions[op]}}</button>
</form></dialog>
</section>
</template>
<style scoped src="./desk.css"></style>
<style scoped>
.metrics{display:grid;grid-template-columns:repeat(3,1fr);gap:14px;margin:18px 0 12px}
.metrics>div{display:grid;gap:6px;border:1px solid #dee6ed;padding:18px;border-radius:12px;background:white;font-size:13px;color:#65758a;min-width:0}
.metrics b{font-size:24px;color:#19354a}
.metrics>div:first-child{background:#0b665b;color:#d4f0e9;border-color:#0b665b}
.metrics>div:first-child b{color:white}
.meter{height:7px;border-radius:4px;background:#e6edf1;overflow:hidden;margin:10px 0}
.meter div{height:100%;background:#0f9b86}
article .inlineops,article p+button{margin-top:12px}
@media(max-width:650px){.metrics{gap:8px;grid-template-columns:1fr 1fr}.metrics>div{padding:12px}.metrics>div:first-child{grid-column:1/-1}.metrics b{font-size:18px}}
</style>
