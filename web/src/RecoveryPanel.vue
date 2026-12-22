<script setup lang="ts">
import { computed } from 'vue'
import { CloudCog, Download } from 'lucide-vue-next'
import type { Row } from './api'

const props=defineProps<{status:Row; site:string}>()
const model=computed(()=>props.status.recovery)
const latest=computed(()=>model.value.drill?.last)
const warning=computed(()=>model.value.issues.length>0)
const stamp=(n?:number)=>n?new Date(n*1000).toLocaleString('zh-CN',{hour12:false}):'待验证'
function elapsed(sec?:number) {
  if(sec==null)return '待验证'
  if(sec<60)return sec+' 秒'
  return Math.floor(sec/60)+' 分 '+sec%60+' 秒'
}
const rows=computed(()=>['snapshot','drill'].flatMap(type=>
  (model.value[type]?.history||[]).map((item:Row)=>({...item,type})))
  .sort((a,b)=>b.at-a.at))
function save(){
  const {at,recovery,grants,blocked,recoveryHolds}=props.status
  const data={site:props.site,at,recovery,grants,blocked,recoveryHolds,
    scope:'异地逻辑副本与隔离恢复演练，耗时未包含现场切流、补传和人工核账'}
  const link=document.createElement('a')
  link.href=URL.createObjectURL(new Blob([JSON.stringify(data,null,2)],{type:'application/json'}))
  link.download='MES-容灾演练-'+props.site+'-'+at.slice(0,10)+'.json'
  link.click()
  setTimeout(()=>URL.revokeObjectURL(link.href),1000)
}
</script>
<template>
  <section class="recovery69" aria-label="容灾与业务连续性">
    <header>
      <h2><CloudCog :size="19"/>容灾与业务连续性</h2>
      <b :class="{warn:warning,off:!model.enabled}">{{ !model.enabled?'未接入':warning?'需处理':'近期检查通过' }}</b>
      <button class="btn" @click="save"><Download :size="15"/>下载容灾报告</button>
    </header>
    <div class="figures">
      <div><span>异地恢复点距今 · RPO 目标 {{model.rpoMinutes}} 分钟</span>
        <strong>{{elapsed(model.ageSeconds)}}</strong>
        <small>快照时间　{{stamp(model.snapshot?.last?.point)}}</small></div>
      <div><span>恢复演练耗时 · RTO 目标 {{model.rtoMinutes}} 分钟</span>
        <strong>{{elapsed(latest?.seconds)}}</strong>
        <small>最近成功　{{stamp(latest?.at)}}</small></div>
      <div><span>离线授权待核账</span>
        <strong>{{status.blocked}} <small>/ {{status.grants}} 份有效授权</small></strong>
        <small>未核清前保留已隔离的预留量</small></div>
    </div>
    <p v-if="!model.enabled">尚未接入容灾记录。请配置恢复状态目录，完成异地回读和隔离恢复演练。</p>
    <p v-else-if="warning" role="alert">{{model.issues.join(' · ')}}</p>
    <details v-if="status.blocked">
      <summary>待核账设备 · 按授权到期时间列出前 20 条</summary>
      <div v-for="(x,i) in status.recoveryHolds" :key="i" class="entry">
        <span>{{x.device}} · {{x.batch}}</span><span>{{x.lot}} · 预留 {{x.qty}}</span>
      </div>
    </details>
    <details v-if="model.enabled">
      <summary>备份与演练记录 · {{rows.length}} 条</summary>
      <p>两类各保留最近 12 次结果。耗时仅含异地副本读取、数据库恢复、隔离与核验。切流、终端补传及人工核账另计。</p>
      <div v-for="(x,i) in rows" :key="i" class="entry">
        <span>{{stamp(x.at)}} · {{x.type==='snapshot'?'异地回读':'恢复演练'}}</span>
        <span>{{x.ok?'通过':'失败'}} · {{elapsed(x.seconds)}}</span>
        <small v-if="x.id">{{x.id}}</small>
      </div>
    </details>
  </section>
</template>
<style scoped>
.recovery69{padding:18px;border:1px solid #dce6e6;border-radius:14px;background:white;margin-block:16px;color:#193e3b;overflow-wrap:anywhere}
header,h2,button,.entry{display:flex;align-items:center;gap:8px;flex-wrap:wrap}
h2{margin:0;font-size:16px}
button{margin-left:auto}
b{font-size:12px;padding:4px 9px;border-radius:6px;background:#dcf5ee;color:#106351}
.off{background:#eef2f6;color:#5e6d81}
.warn,p[role=alert]{background:#fff1db;color:#8b460b}
.figures{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(235px,100%),1fr));gap:12px;margin-top:14px}
.figures>div{border-radius:10px;padding:14px;background:#f5f9f9}
span,p,summary{font-size:13px}
small,p{color:#586c7d;font-size:12px}
strong{display:block;margin:7px 0;font-size:21px;font-variant-numeric:tabular-nums}
p{padding:8px;margin:8px 0 0}
summary{padding-top:12px;cursor:pointer}
.entry{justify-content:space-between;border-top:1px solid #edf0f3;padding-block:9px}
@media(max-width:600px){header button{margin:0} .recovery69{padding:12px}}
</style>
