import { trialOrder, trialRun } from './trial.mjs'
import { monitor } from './capacity.mjs'
import { photo } from './inspection-photo.mjs'
import assert from 'node:assert/strict'
import { randomUUID,randomBytes,createHash } from 'node:crypto'
import { readFileSync, writeFileSync } from 'node:fs'
const lab = process.env.MES_LAB,
  phase = process.argv[2]
assert.match(lab, /\/\.local\/(drill|auto)-[a-zA-Z0-9_-]+$/)
const saved = lab + '/replay.json'
let requests = 0
const labPort = port => process.env.MES_AUTO_LAB==='1' ? (port===5912?5342:5341) : port
const client = (port, terminal = randomUUID(), cookies = {}, handheld=false) => {
  port = labPort(port)
  const api = async (path, body, expected = 200, bearer = null) => {
    const response = await fetch(
      'https://127.0.0.1:' + port + '/api/v1/' + path,
      {
        method: body ? 'POST' : 'GET',
        signal: AbortSignal.timeout(15000),
        headers: {
          'X-Terminal': terminal,
          ...(bearer?{Authorization:'Bearer '+bearer}:{}),
          ...(handheld?{'User-Agent':'HeguPDA/30600 HeguModel/HA'}:{}),
          'X-Mes': '1',
          'Content-Type': 'application/json',
          Cookie: Object.values(cookies).join('; '),
        },
        body: JSON.stringify(body),
      },
    )
    requests++
    const text = await response.text()
    assert(
      [expected].flat().includes(response.status),
      path + ' ' + response.status + ' ' + text.slice(0, 200),
    )
    for (const raw of response.headers.getSetCookie())
      cookies[raw.split('=')[0]] = raw.split(';')[0]
    return text ? JSON.parse(text) : {}
  }
  return {
    api,
    cookies,
    terminal,
    login: () =>
      api('login', { login: 'admin', password: process.env.MES_PASS_ADMIN }),
    act: (name, p, status) =>
      api(
        'actions/' + name,
        { id: randomUUID(), terminal, device: 'D01', ...p },
        status,
      ),
  }
}
if (phase === 'alert') {
  const admin=client(5911),peer=client(5921)
  await admin.login()
  await peer.login()
  await Promise.all([admin,peer].map(c=>c.api('operations/alerts/scan',{})))
  const cases=await admin.api('operations/alerts?q=worker')
  assert.equal(cases.rows.length,1)
  const {id,revision}=cases.rows[0]
  await peer.api('operations/alerts',{id:randomUUID(),alert:id,revision,action:'认领',note:'演练启动前认领'})
  writeFileSync(lab+'/alert51.txt',String(id))
  console.log('Two application nodes detected just one missing Worker case')
} else if (phase === 'launch') {
  const site=client(5911),review=client(5911)
  await site.login()
  let board=await site.api('launch')
  assert(!board.demo && board.facts.replicas && board.facts.worker)
  // A healthy heartbeat can precede the alert scanner's next run. Keep the
  // launch block until the original source has actually been re-evaluated.
  if(board.facts.urgent) assert(board.blockers.includes('严重运维告警仍在触发'))
  await site.api('operations/alerts/scan',{})
  board=await site.api('launch')
  assert.equal(board.facts.urgent,0)
  assert.deepEqual(board.blockers,[])
  assert.equal(board.items.length,15)
  const officer={login:'accept.40',password:randomUUID()+'!A1'}
  await site.api('accounts',{...officer,fullName:'验收复核',roleKey:'admin',emergency:false,enabled:true,note:'隔离环境'})
  await review.api('login',officer)
  const trainee={login:'owner.70',password:randomUUID()+'!A1'}, owner=client(5911)
  await site.api('accounts',{...trainee,fullName:'培训负责人',roleKey:'admin',emergency:false,enabled:true,note:'隔离演练'})
  await owner.api('login',trainee)
  const register=async (who,item,decision,evidence,extra={})=>
    (await who.api('launch',{id:randomUUID(),item,decision,revision,evidence,...extra})).revision
  let revision=board.revision
  revision=await register(site,'试点产线','通过','隔离演练选择一号线',{line:1})
  const unpaired=await site.api('launch')
  assert(unpaired.blockers.includes('试点产线缺少可用的已配对终端'))
  const device={line:1,target:'D01',note:'试点验收模拟终端'}
  const {code:activation}=await site.api('terminal',{mode:'enroll',...device})
  const station=client(5911,randomUUID(),{...site.cookies})
  await station.api('terminal',{mode:'activate',code:activation})
  const peer=client(5921), inspector=client(5921)
  await peer.login()
  const setting = {id:randomUUID(),factory:'MAIN',revision:0,action:'保存',note:'双机隔离验证',
    profile:{code:'household',mode:'自主生产',unit:'桶',options:['包材相容性']}}
  assert.deepEqual(await peer.api('industry',setting),{revision:1})
  assert.deepEqual(await site.api('industry',setting),{revision:1})
  await review.api('industry',{id:randomUUID(),factory:'MAIN',action:'发布',revision:1,note:'仅发布目标方案'})
  const configured = await peer.api('industry')
  assert.equal(configured.demo,false)
  assert.equal(configured.board.published.profile.code,'household')
  assert.equal(configured.production.code,'food')
  const account={login:'quality.71',password:randomUUID()+'!A1'}
  await site.api('accounts',{...account,fullName:'隔离试点质检',roleKey:'qc',enabled:true,note:'试运行质检'})
  await inspector.api('login',account)
  // Independent lab samples must never advance the physical production batch.
  const labKey={factory:'MAIN',industry:'cosmetics',item:'LAB-HA',stage:'成品',note:'隔离质检演练'}
  const draft79={...labKey,id:randomUUID(),action:'提交',revision:0,basis:'演练文件',keepDays:10,
    points:[{category:'包材相容性',name:'样件外观',method:'外部报告核对',unit:'',expected:'符合',low:'',high:'',day:0,blocking:true}]}
  await site.api('lab/standards',draft79)
  await peer.api('lab/standards',draft79)
  await inspector.api('lab/standards',{...labKey,id:randomUUID(),action:'发布',revision:1})
  const standard79=(await site.api('lab/samples?standard=LAB-HA')).standards[0]
  const labAction=(client,action,revision,extra={})=>client.api('lab/samples',{
    id:randomUUID(),factory:'MAIN',code:'LAB-HA-01',action,revision,note:'专项质检演练',...extra})
  await labAction(inspector,'登记',0,{line:1,lot:'SIM-HA',publication:standard79.operation,location:'隔离室',quantity:'1',unit:'份'})
  await labAction(inspector,'检验',1,{point:1,value:'符合',evidence:'HA-REPORT-79'})
  await labAction(review,'复核',2)
  assert.equal((await labAction(site,'模拟放行',3)).state,'模拟放行')
  assert.equal((await peer.api('lab/samples?code=LAB-HA-01')).current.events.length,4)
  const trialWork=await trialOrder(site,peer)
  const pair={factory:'MAIN',line:1, product:'P71',note:'双节点工艺验证'}
  await site.api('process/routes',{...pair,id:randomUUID(),action:'提交',revision:0,name:'试点混合',
    steps:[{name:'混合',device:'D01',mode:'投料与报工',minimumSeconds:0,
      limits:[{name:'转速',unit:'rpm',min:'80',target:'100',max:'120'}]}]})
  await inspector.api('process/routes',{...pair,id:randomUUID(),action:'发布',revision:1})
  const industryActivation={...pair,id:randomUUID(),action:'提交',revision:0,industry:'food'}
  await site.api('process/industry',industryActivation)
  await peer.api('process/industry',industryActivation)
  await inspector.api('process/industry',{...pair,id:randomUUID(),action:'发布',revision:1})
  assert.equal((await peer.api('process?line=1&product=P71')).activation.live.revision,2)
  for(const item of board.items){
    revision=item===board.items.at(-1)
      ? await register(site,item,'整改','全厂培训待办',{owner:trainee.login,hours:8})
      : await register(site,item,'通过','隔离演练检查')
  }
  await owner.api('launch',{id:randomUUID(),item:'单线试点',decision:'签核',revision,evidence:'责任人不能签核'},403)
  revision=await register(review,'单线试点','签核','仅批准试点一号线')
  const pilot=await site.api('launch')
  assert(pilot.pilotReady && !pilot.ready && pilot.line===1)
  await review.api('launch',{id:randomUUID(),item:'整体验收',decision:'签核',revision,evidence:'不可提前扩大试点'},409)
  revision=await register(owner,board.items.at(-1),'提交复验','附全厂培训签到簿')
  revision=await register(site,board.items.at(-1),'通过','已复核培训结果')
  const batch=await trialRun(site,station,peer,inspector,trialWork,revision)
  revision=await register(site,'试点运行复盘','通过','试点一号线已核对',{batch})
  await review.api('launch',{id:randomUUID(),item:'整体验收',decision:'签核',revision,evidence:'隔离演练复核'})
  const signedBoard=await site.api('launch')
  assert(signedBoard.ready)
  assert(!signedBoard.expansion.admitted && !signedBoard.expansion.qualified)
  assert.deepEqual(signedBoard.facts.assessment.shifts,[])
  await site.api('launch',{id:randomUUID(),revision:signedBoard.revision,item:'扩线准入',decision:'通过',
    assessment:signedBoard.facts.assessment.token,evidence:'仅有单批未完成整班'},409)
  await site.api('launch',{id:randomUUID(),revision:signedBoard.revision,item:'灰度投产',decision:'通过',
    rollout:{action:'建批',wave:0,lines:[2,3]},evidence:'未批准不得绕过准入'},409)
  const afterDenied=await peer.api('launch')
  assert.equal(afterDenied.revision,signedBoard.revision)
  assert(!afterDenied.expansion.admitted)
  writeFileSync(lab+'/assessment.json',JSON.stringify({line:afterDenied.line,
    fullSigned:afterDenied.signed,shifts:afterDenied.facts.assessment.shifts.length,
    admitted:afterDenied.expansion.admitted,deniedWithoutShift:true,revisionUnchanged:true},null,2))
  console.log('未完成整班时正式入口拒绝扩线')
  assert.equal(signedBoard.report.snapshot.trial.batch.code,batch)
  assert.equal(signedBoard.report.snapshot.limit,1)
  assert.equal(signedBoard.report.snapshot.proofs.length,16)
  assert.equal(signedBoard.report.snapshot.urgent,0)
  assert(signedBoard.report.snapshot.scope.usable)
  await site.api('terminal',{mode:'revoke',revision:2,...device})
  const revoked=await site.api('launch')
  assert(!revoked.ready && !revoked.pilotReady && revoked.report.snapshot.scope.usable)
  const outside=client(5912)
  await outside.login()
  await outside.api('lab/samples',{id:randomUUID(),factory:'MAIN',code:'LAB-HA-01',revision:4,action:'处置',note:'远程质检禁止'},403)
  await outside.api('process/bulk',{id:randomUUID(),factory:'MAIN',source:batch,revision:0,action:'入库',minutes:10,note:'禁止远程入库'},403)
  await outside.api('process/clearance',{id:randomUUID(),factory:'MAIN',action:'清场',batch,revision:0,
    photo,device:'D01',terminal:outside.terminal,note:'禁止远程清场',vessel:'T-80',units:1},403)
  await outside.api('process/steps',{id:randomUUID(),factory:'MAIN',action:'开始',batch,revision:0,
    device:'D01',terminal:outside.terminal,note:'远程流转禁止'},403)
  const alert=Number(readFileSync(lab+'/alert51.txt','utf8'))
  await outside.api('operations/alerts/scan',{})
  const restored=(await outside.api('operations/alerts?alert='+alert)).detail
  assert(!restored.active && restored.owner==='admin')
  const handled=await outside.api('operations/alerts',{id:randomUUID(),alert,revision:restored.revision,action:'提交处理',note:'后台服务已启动'})
  await review.api('operations/alerts',{id:randomUUID(),alert,revision:handled.revision,action:'复核关闭',note:'双入口心跳复核'})
  console.log('Remote management of alert and independent closure verified')
  const standard={kind:'物料',code:'HA49',name:'演练物料',category:'基础原料'}
  const request=await outside.api('mdm',{op:'submit',id:randomUUID(),rows:[standard],note:'验证远程资料变更'})
  await site.api('mdm',{op:'approve',id:request.id,note:'禁止同人复核'},403)
  await review.api('mdm',{op:'approve',id:request.id,note:'复核跨版本标准'})
  console.log('Independent master review and remote proposal verified')
  const code='HA46', note='主备切换表单验证'
  const design={title:'设备复核',menu:'设备复核',section:'现场',sort:1,columns:1,prefix:'HA',
    digits:4,cycle:'连续',link:'无',roles:['leader'],share:false,rules:[],
    fields:[{key:'device',label:'设备',kind:'文本',required:true}]}
  const source={...design,title:'复核区域',menu:'复核区域',prefix:'AR',
    fields:[{key:'zone',label:'区域',kind:'文本',required:true}]}
  await outside.api('extensions/design',{op:'save',code:'ZONE48',revision:0,note,design:source})
  await outside.api('extensions/design',{op:'publish',code:'ZONE48',revision:1,note})
  const area=await site.api('extensions/submit',{code:'ZONE48',version:1,id:randomUUID(),values:{zone:'A'}})
  assert.equal(area.number,'AR-0001')
  design.fields.push({key:'area',label:'复核区域',kind:'文本',required:true})
  design.page={style:'卡片',columns:['area','device'],writers:['leader'],groups:[{name:'设备明细',keys:['area','device']}],
    source:{code:'ZONE48',version:1,copies:[{from:'zone',to:'area'}]}}
  await outside.api('extensions/design',{op:'save',code,revision:0,note,design})
  await outside.api('extensions/design',{op:'publish',code,revision:1,note})
  await outside.api('automation',{op:'publish',revision:0,code:'HA47',note,plan:{
    name:'切换后通知核验',trigger:'表单',form:code,formVersion:1,
    condition:{field:'area',op:'等于',value:'A'},
    yes:{steps:[],fork:{condition:{field:'device',op:'等于',value:'D01'},
      yes:{steps:[{kind:'通知',text:'设备一已登记'}]},no:{steps:[{kind:'通知',text:'设备二已登记'}]}}},
    no:{steps:[{kind:'通知',text:'非目标区域'}]}}})
  const input={code,version:1,id:randomUUID(),reference:area.number,values:{device:'D01'}}
  await outside.api('extensions/submit',input,403)
  assert.equal((await site.api('extensions/submit',input)).number,'HA-0001')
  console.log('Remote form design, on-site submission boundary passed')
  await site.api('governance',{op:'archive',note:'主备恢复验证'})
  assert((await site.api('governance')).archives[0].total>0)
  console.log('Isolated TLS launch checks, worker and independent signature passed')
} else if (phase === 'queue') {
  const site=client(5911)
  await site.login()
  const input={code:'HA46',version:1,id:randomUUID(),reference:'AR-0001',values:{device:'D02'}}
  assert.equal((await site.api('extensions/submit',input)).number,'HA-0002')
  console.log('Second form transaction queued while worker stopped')
} else if (phase === 'history') {
  const site = client(5911)
  await site.login()
  let before = '',
    seen = new Set()
  const start = performance.now()
  for (let i = 0; i < 8; i++) {
    const data = await site.api(
      'events?size=100&action=partner&before=' + encodeURIComponent(before),
    )
    assert.equal(data.items.length, 100)
    for (const row of data.items) seen.add(row.id)
    before = data.next
  }
  assert.equal(seen.size, 800)
  const ms = Math.round(performance.now() - start)
  const match = await site.api('events?q=lab-history-100000')
  assert.equal(match.items[0].id, 'lab-history-100000')
  console.log(
    '100000 historic events, 8 pages of 100 with no duplicates, total',
    ms,
    'ms',
  )
} else if (phase === 'load') {
  const site = client(5911),
    remote = client(5912)
  await site.login()
  await remote.login()
  assert.equal((await remote.api('session')).onsite, false)
  assert.equal((await site.api('session')).onsite, true)
  await client(5911, remote.terminal, remote.cookies).api(
    'state',
    undefined,
    401,
  )
  await client(5912, site.terminal, site.cookies).api('state', undefined, 401)
  for (const k of [
    'start',
    'poReceive',
    'ioBind','hrTime','plmTrial','plmRelease','plmRetire','incomingCheck','qInspect','qPlan','qApprove','qExecute','qVerify','qDispose',
    'repairOpen','repairFinish','repairAccept','serviceLog','stopLog','stopEnd','sparePost','oeeSave',
    'wmsTask','wmsCancel','wmsPut','wmsPick','wmsMove','wmsCount',
    'salesReturn',
    'report',
    'receive',
    'move',
    'stageWip',
    'releaseWip',
    'supplierReturn',
    'replacement',
    'count',
    'review',
    'return',
    'remainder',
    'issue',
    'feed',
    'reserve',
    'sync',
    'handover',
    'undoFeed',
    'adjustReport',
    'businessImport',
    'scannerStart',
    'scannerFinish',
    'recallHold',
    'recallClear',
    'recallConfirm',
    'recallNotify',
    'recallIsolate',
    'recallReceive',
    'recallDispose',
    'recallClose',
    'incidentClaim',
    'incidentNote',
    'policy',
    'deviceFault',
    'deviceRestore',
    'trialStart',
    'trialFinish',
    'shiftSubmit',
    'shiftAccept',
    'reconcile',
    'inspect',
    'release',
    'ship',
    'print',
    'printed',
    'printer',
    'groupShip','groupReceive','groupBack','energyRead','energyMeter',
    'future',
  ])
    await remote.act(k, {}, 403)
  await remote.api('terminal', { mode: 'activate' }, 403)
  assert.equal((await remote.api('launch')).demo,false)
  const filters={kind:'stock',q:'',status:'',zone:'',sort:'day',desc:true}
  const workspace={target:'self',revision:0,layout:{widgets:['metrics','views'],links:['orders']},views:[{name:'库龄核对',query:filters,columns:['code','qty']}]}
  await remote.api('desk',workspace)
  assert.equal((await site.api('desk')).views[0].name,'库龄核对')
  await remote.api('lookup',filters)
  await remote.api('analytics',{revision:0,design:{name:'库存核对',query:filters,rows:'place',columns:'status',chart:'bar',metric:'count',frequency:'',hour:8}})
  const personal = await site.api('preferences')
  assert.equal(personal.revision,0)
  const updated=await remote.api('preferences',{...personal,pins:['qc','orders'],density:'compact'})
  assert.deepEqual(await site.api('preferences'),updated)
  await remote.api('launch',{id:randomUUID(),revision:0,item:'整体验收',decision:'签核',evidence:'远程受限'},403)
  await remote.api('business-preview', { items: [] }, 403)
  await remote.api('transfers/upload?id='+randomUUID(),{items:[]},403)
  if(!process.env.MES_AUTO_LAB){
   const blocked=await fetch('https://127.0.0.1:5911/api/v1/transfers/upload?id='+randomUUID(),{method:'POST',headers:{'X-Mes':'1',Cookie:Object.values(site.cookies).join('; ')},body:'bad'})
   assert.equal(blocked.status,200)
   const id=(await blocked.json()).id
   assert(!(await remote.api('transfers')).some(t=>t.id===id))
   await remote.api('transfers/'+id+'/control',{op:'取消',stage:'预检',attempt:0},403)
   await site.api('transfers/'+id+'/control',{op:'取消',stage:'预检',attempt:0})
  }
  const empty = await remote.api('management?from=2024-02-29&to=2024-03-01')
  assert.deepEqual(empty.activity, [])
  await remote.act('schedule', {
    effective: '2090-06-01',
    morning: '07:30',
    evening: '19:30',
    note: '双节点班次验证',
  })
  assert.equal(
    (await site.api('production-day?day=2090-06-01')).morning,
    '07:30',
  )
  await remote.act('material', {
    code: 'M',
    name: '测试物料',
    kind: '主料',
    unit: '袋',
    days: 30,
  })
  await remote.act('product', {
    code: 'P',
    name: '测试成品',
    bom: 'M', rates:'1',
    mode: '手动',
  })
  await remote.act('plmFacts',{material:'M',version:0,energy:1200,protein:10,fat:1,carbs:60,sodium:20,allergens:['小麦'],evidence:'TEST',note:'测试资料'})
  const draft=await remote.act('plmCreate',{product:'PLM-HA',name:'测试新品',packs:10,grams:80,packaging:'A01',life:180,processing:1,process:'试制',parts:[{material:'M',rate:1}],note:'研发验证'})
  await site.act('plmTrial',{product:'PLM-HA',version:draft.version,revision:1,decision:'通过',trial:'TRY-1',inputKg:2,outputKg:1,note:'现场试制'})
  const today = (await remote.api('state')).today
  const forecast = await remote.act('sale',{customer:'排产验证',product:'P',qty:10,due:today})
  assert.equal((await site.api('planning?days=1')).sales[0].code,forecast.sale)
  await remote.act('capacity',{line:1,day:today,boxes:90})
  console.log('Remote sales and capacity management passed')
  const lot = 'LOT-SHARED'
  await site.act('receive', {
    material: 'M',
    qty: 300,
    lot,
    supplier: '测试供应商',
    made: today,
  })
  assert.equal(
    (await site.api('operations')).replicas.filter(
      (x) => x.state === 'streaming',
    ).length,
    2,
  )
  console.log(
    'HTTPS site/management boundaries and two streaming replicas passed',
  )
  await remote.act('product',{code:'APS28',name:'调度测试品',bom:'M',rates:'1',mode:'手动'})
  await remote.act('apsLine',{line:15,revision:0,enabled:true,products:['APS28'],machine:'',start:480,end:1080,speed:60,people:4,required:3,setup:10,clean:30,calendar:[],note:'调度资源演练'})
  const rush=await remote.act('order',{product:'APS28',line:15,qty:5})
  const sim=await remote.api('aps?days=3&urgent='+rush.wo)
  const live=await remote.act('apsPublish',{days:3,urgent:rush.wo,strategy:'交期优先',token:sim.token,acceptWaiting:false,note:'双节点调度演练'})
  assert.equal(live.count,1)
  console.log('Remote APS simulation and publication passed')

  const batches = await Promise.all(
    Array.from({ length: 15 }, async (_, i) => {
      const line = i + 1
      const { wo } = await remote.act('order', { product: 'P', line, qty: 100 })
      const { batch } = await site.act('start', { wo })
      await site.act('inspect', { batch, kind: '清场', passed: true, photo })
      return batch
    }),
  )
  const devices = await Promise.all(
    batches.flatMap((batch, i) =>
      ['D01', 'D02'].map(async (device, j) => {
        const terminal = randomUUID(),
          cookies = { ...site.cookies }
        const station = client(j === 0 ? 5911 : 5921, terminal, cookies)
        const { code } = await site.api('terminal', {
          mode: 'enroll',
          line: i + 1,
          target: device,
          ...(i===0 && j===0 && !process.env.MES_AUTO_LAB?{revision:3}:{}),
          note: '并发演练',
        })
        await station.api('terminal', { mode: 'activate', code })
        await site.act('issue', { batch, lot, qty: 10, target: device })
        return { station, device, batch }
      }),
    ),
  )
  const { day, shift, slots } = await remote.api('production-day')
  const {confirmed:shiftUnits,pending:shiftPending}=slots.find(x=>x.line===1 && x.shift===shift)
  assert([0,10].includes(shiftUnits) && shiftPending===0)
  const submit = {
    line: 1,
    day,
    shift,
    note: '跨节点交班验证',
    snapshot: { batch: batches[0], grants: 0, confirmed: shiftUnits, pending: 0 },
  }
  await devices[0].station.act('shiftSubmit', { ...submit, line: 2 }, 403)
  await devices[0].station.act('shiftSubmit', submit)
  assert.equal(
    (await devices[1].station.api('production-day')).handoffs[0].summary,
    submit.note,
  )
  assert.equal((await remote.api('production-day')).handoffs[0].line, 1)
  const measurePolicy={id:randomUUID(),factory:'MAIN',material:'M',tolerance:'0.2',piece:'瓶',count:20,revision:0,note:'主备计量演练'}
  await remote.api('metrology',measurePolicy)
  const firstDevice=devices[0]
  const query={batch:firstDevice.batch,device:firstDevice.device,lot}
  await remote.api('weighing/preview',query,403)
  const {basis}=await firstDevice.station.api('weighing/preview',query)
  const weighing={stamp:basis.stamp,unit:'瓶',gross:'20',tare:'0',cases:1}
  assert.equal((await firstDevice.station.api('weighing/preview',{...query,reading:weighing})).result.quantity,1)
  const times = []
  const stopBurst = monitor()
  const replay = await Promise.all(
    devices.map(async ({ station, device, batch }) => {
      let first
      for (let k = 0; k < 8; k++) {
        const entry = { id: randomUUID(), device, batch, lot, qty: 1, ...(batch===query.batch && device===query.device && k===0?{weighing}:{}) }
        const start = performance.now()
        await station.act('feed', entry)
        times.push(performance.now() - start)
        first ??= entry
      }
      await station.act('feed', first)
      return {
        terminal: station.terminal,
        cookies: station.cookies,
        entry: first,
      }
    }),
  )
  const burstTiming = stopBurst()
  const state = await site.api('state')
  assert.equal(state.lots.find((x) => x.code === lot).qty, 0)
  const sharedAllocations=state.allocations.filter(x=>x.lot===lot)
  assert.equal(sharedAllocations.length, 30)
  assert(sharedAllocations.every((x) => x.qty === 2))
  assert(state.allocations.filter(x=>x.lot!==lot).every(x=>x.lot==='TRIAL-71' && x.qty===0 && x.reserved===0))
  const traceTimes = await Promise.all(
    batches.map(async (batch) => {
      const start = performance.now()
      const trace = await remote.api('trace/' + batch)
      assert.equal(trace.events.filter((e) => e.action === 'feed').length, 16)
      return performance.now() - start
    }),
  )
  const shared = await site.api('trace/' + lot)
  const ledger = await remote.api('lot-ledger?lot=' + lot)
  assert.deepEqual(ledger.balance.issues, [])
  assert.deepEqual([ledger.balance.received,ledger.balance.warehouse,ledger.balance.line,ledger.balance.consumed],[300,0,60,240])
  assert.equal(ledger.entries.length,30)
  assert(ledger.next)
  console.log('Shared lot balance passed across 15 batches, 30 devices, read-only remote session')
  assert.equal(shared.batches.length, 15)
  assert.equal(shared.events.filter((e) => e.action === 'feed').length, 240)
  times.sort((a, b) => a - b)
  console.log(
    JSON.stringify({
      requests,
      scans: times.length,
      burstTiming,
      p99Ms: Math.ceil(times[Math.ceil(times.length * 0.99) - 1]),
      replays: 30,
      p95Ms: Math.ceil(times[Math.ceil(times.length * 0.95) - 1]),
      maxMs: Math.ceil(times.at(-1)),
      traceMaxMs: Math.ceil(Math.max(...traceTimes)),
    }),
  )
  if (process.env.SOAK_SECONDS && !process.env.MES_AUTO_LAB) {
    const { endurance } = await import('./endurance.mjs')
    await endurance(site, remote, devices, today)
  }
  const supplierLot = 'SUP-LAB'
  await site.act('receive', {lot:supplierLot,material:'M',supplier:'演练供方',made:today,qty:9})
  const order = await site.act('supplierReturn', {lot:supplierLot,mode:'换货',slip:'T-01',note:'规格不符',revision:1,qty:4})
  const inbound = {id:randomUUID(),returnId:order.id,made:today,qty:1,slip:'S-01'}
  const fresh = await devices[0].station.act('replacement',inbound)
  const msgPath='messages?category=stock&q='+encodeURIComponent(fresh.lot)
  const frozenAlert=(await remote.api(msgPath)).items[0]
  assert.equal(frozenAlert.code,fresh.lot)
  await remote.api('messages/read',{tokens:[frozenAlert.token],seen:true})
  assert.ok((await site.api(msgPath)).items[0].seen)
  assert.equal((await remote.api('catalog?kind=supplierReturns&page=0&q=SUP-LAB')).items[0].remaining,3)
  const grant = (kind,body)=>remote.api('security',{kind,note:'采购演练',...body})
  const workshop=(await grant('unit',{name:'烘焙测试组',lines:[1],zones:[]})).id
  await remote.act('overviewRule',{line:1,metric:'pending',threshold:12,enabled:true,revision:0,note:'运营预警演练'})
  const emp={employee:'HR29',note:'人事演练',revision:0}
  await remote.act('hrEmployee',{...emp,name:'演练员工',post:'投料操作员',unit:workshop,joined:day,enabled:true})
  await remote.act('hrSkill',{...emp,line:1,station:'投料岗',validFrom:day,validTo:'2090-01-01',evidence:'演练',grade:'独立',enabled:true})
  await remote.act('hrRoster',{...emp,line:1,station:'投料岗',team:'演练班组',day,shift:'白班'})
  await remote.act('hrRate',{...emp,effective:day,mode:'计时',hourly:25,piece:0})
  console.log('Remote HR management and onsite time boundary passed')
  const unit=(await grant('unit',{name:'采购演练组',lines:[],zones:['原料库']})).id
  const post=(await grant('post',{name:'采购经办',supervisor:false})).id
  const role=(await grant('role',{name:'采购提单员',template:'buyer',menus:['purchase'],actions:['poCreate'],enabled:true})).id
  const person={login:'test.purchaser',password:randomUUID()+'!P2'}
  await grant('member',{...person,fullName:'演练采购员',enabled:true,post,unit,assignments:[{role}]})
  const buyer=client(5912)
  await buyer.api('login',person)
  await buyer.api('planning',undefined,403)
  await buyer.api('sourcing?section=vendors',undefined,403)
  await buyer.api('sales?section=customers',undefined,403)
  await buyer.api('profit?section=orders',undefined,403)
  await buyer.api('wms?section=bins',undefined,403)
  await buyer.api('equipment?section=assets',undefined,403)
  await remote.act('machineSave',{machine:'MA-HA',name:'演练设备',line:1,model:'EM',owner:'演练组',unit:'箱',ideal:8,inspectDays:1,maintainDays:7,instructions:'演练',protocol:'Modbus TCP',point:'IO-HA',revision:0,enabled:true,note:'演练'})
  const ioKey=randomBytes(32).toString('hex')
  await site.act('ioBind',{machine:'MA-HA',protocol:'Modbus TCP',point:'IO-HA',enabled:true,revision:0,timeoutSeconds:60,note:'演练',digest:createHash('sha256').update(ioKey).digest('hex')})
  const ioBody={machine:'MA-HA',protocol:'Modbus TCP',point:'IO-HA',samples:[{id:randomUUID(),observed:new Date().toISOString(),total:123,rejects:3,running:true}]}
  for(const port of [5912,5911]){
    const pushed=await fetch('https://127.0.0.1:'+labPort(port)+'/api/v1/telemetry/push',{method:'POST',headers:{'X-Mes':'1',Authorization:'Bearer '+ioKey,'Content-Type':'application/json'},body:JSON.stringify(ioBody)})
    assert.equal(pushed.status,port===5911?200:403)
  }
  console.log('Telemetry site boundary passed')
  await remote.act('energyRate',{month:'2024-06',kind:'水',normal:3.2,peak:3.2,valley:3.2,hours:'平'.repeat(24),revision:0,note:'能源演练'})
  await site.act('energyMeter',{meter:'WM-HA',workshop:'演练车间',line:1,kind:'水',point:'Water.Total',billing:true,start:'2024-06',limit:10,night:1,gap:2,revision:0,note:'能源演练',digest:createHash('sha256').update(ioKey).digest('hex')})
  for(const port of [5912,5911]){
    const pushed=await fetch('https://127.0.0.1:'+labPort(port)+'/api/v1/energy/push',{method:'POST',headers:{'X-Mes':'1',Authorization:'Bearer '+ioKey,'Content-Type':'application/json'},body:JSON.stringify({meter:'WM-HA',point:'Water.Total',samples:[{id:randomUUID(),observed:'2024-06-01T00:00:00+08:00',value:42}]})})
    assert.equal(pushed.status,port===5911?200:403)
  }
  assert.equal((await remote.api('energy?month=2024-06&meter=WM-HA')).state.samples[0].value,42)
  console.log('Energy entry boundary passed')
  await remote.act('groupCreate',{code:'LAB',parent:'ROOT',name:'集团演练事业部',factory:false,note:'集团入口演练'})
  await remote.act('groupCreate',{code:'PLANT35',parent:'LAB',name:'演练工厂',factory:true,note:'集团建厂演练'})
  assert((await site.api('group')).sites.some(s=>s.code==='PLANT35'))
  console.log('Group entry boundary passed')
  const {activation}=await remote.api('pda/manage',{site:'MAIN',action:'issue',code:'HA-PDA',name:'手持演练',minimum:30600,revision:0,reason:'主备演练'})
  const mobile=client(5911,randomUUID(),{},true),ticket={code:activation,model:'HA'}
  await client(5912,randomUUID(),{},true).api('pda/activate',ticket,403)
  await mobile.api('pda/activate',ticket)
  await mobile.login()
  assert.equal(typeof (await mobile.api('pda/inbox')).pending,'number')
  await client(5912,mobile.terminal,mobile.cookies,true).act('groupReceive',{},[401,403])
  const pdaSession={terminal:mobile.terminal,cookies:mobile.cookies}
  console.log('PDA activation boundary passed')
  assert.equal((await remote.api('decisions',{question:'经营报告'})).sections.length,5)
  console.log('Remote decision report passed')
  const definition={action:'publish',id:randomUUID(),note:'流程切换验收',kind:'内部申请',enabled:true,revision:0,
    branches:[{minimum:0,steps:[{name:'节点验收',mode:'会签',minutes:60,people:['admin']}]}]}
  await remote.api('workflow',definition)
  assert.equal((await site.api('workflow')).board.templates[0].version,1)
  console.log('Workflow remote publish and site access passed')
  const erpConfig={code:'DRILL',name:'高可用测试',scopes:['material','inventory'],adapter:'标准 JSON',action:'create',revision:0,note:'主备验收'}
  await remote.api('integration/clients',erpConfig,403)
  const erpKey=(await site.api('integration/clients',erpConfig)).secret
  const erpInput={topic:'material',reference:'HA-37',data:{code:'PKHA37',name:'演练外箱',kind:'包材',unit:'个',days:360}}
  await remote.api('open/DRILL/submit',erpInput,403,erpKey)
  const erpResult=await client(5911).api('open/DRILL/submit',erpInput,200,erpKey)
  const erpSession={erpKey,erpInput,erpResult}
  console.log('ERP site and remote boundaries passed')
  await remote.act('wmsBin',{bin:'WH-01',warehouse:'演练仓',area:'甲区',rack:'一排',zone:'原料库',slots:3,route:3,cycle:7,enabled:true,revision:0,note:'演练'})
  await remote.act('wmsRule',{bin:'WH-01',material:'M',minimum:2,target:6,enabled:true,revision:0,note:'演练'})
  await remote.api('wms/gateway',{warehouse:'演练仓',channel:'AGV',claim:randomUUID()},403)
  assert.equal((await remote.api('wms?section=supply&q=WH-01')).rows[0].low,true)
  console.log('Smart WMS site boundary and remote rule passed')
  await remote.act('costPool',{month:'2024-06',basis:'产量',revision:0,labor:123.45,depreciation:10,water:4,power:9,note:'双入口演练'})
  await remote.api('erp/cost-vouchers',undefined,403)
  await buyer.api('cost-period?month=2024-06',undefined,403)
  assert.equal((await site.api('cost-period?month=2024-06')).pool.labor,123.45)
  console.log('Monthly costing role and entry boundary passed')
  await remote.act('customerSave',{customer:'演练门店',contact:'演练人员',phone:'000',address:'测试',credit:305.55,days:7,enabled:true,revision:0,note:'演练'})
  await remote.act('vendorSave',{supplier:'演练供方',contact:'演练人员',phone:'000',certificate:'TEST',valid:today,revision:0,enabled:true,note:'演练'})
  const {po}=await buyer.act('poCreate',{material:'M',due:today,supplier:'演练供方',zone:'原料库',qty:3,note:'同城交货'})
  await buyer.act('poApprove',{po,revision:1,note:'拒绝'},403)
  await remote.act('poApprove',{po,revision:1,note:'核对交货'})
  const spec={stage:'IQC',item:'M',version:0,samples:1,accept:0,retention:0,enabled:true,tests:[{name:'重量',unit:'g',low:99,high:101}],note:'检验切换'}
  await remote.act('qSpec',spec)
  await buyer.api('payroll?section=rates',undefined,403)
  await buyer.api('aps',undefined,403)
  await buyer.api('plm?section=designs',undefined,403)
  await buyer.api('qms?section=tasks',undefined,403)
  const delivery={id:randomUUID(),po,revision:2,qty:1,made:today,note:'第一批'}
  assert.ok(!(await remote.api('messages?category=purchase&q='+po)).matched)
  assert.equal((await site.api('messages?category=purchase&q='+po)).items[0].code,po)
  await remote.act('poReceive',delivery,403)
  const received=await devices[0].station.act('poReceive',delivery)
  await site.act('poReceive',delivery,409)
  const inspect={id:randomUUID(),lot:received.lot,report:'QA-21',verdict:'合格',note:'现场核验'}
  assert.equal((await site.api('lot-ledger?lot='+received.lot)).balance.frozen,true)
  await remote.act('incomingCheck',inspect,403)
  await devices[0].station.act('incomingCheck',inspect,422)
  const observation={id:randomUUID(),stage:'IQC',target:received.lot,revision:1,readings:[[100]],note:'实测切换'}
  await remote.act('qInspect',observation,403)
  const verdict=await devices[0].station.act('qInspect',observation)
  assert.ok(verdict.passed)
  await remote.act('qSpec',{...spec,version:1,enabled:false})
  const confirmed=await devices[0].station.act('incomingCheck',inspect)
  assert.equal((await site.api('lot-ledger?lot='+received.lot)).balance.frozen,false)
  assert.equal((await buyer.api('purchases?q='+po)).orders[0].received,1)
  await buyer.api('finance?section=payables',undefined,403)
  const invoicePO=(await buyer.act('poCreate',{material:'M',due:today,supplier:'演练供方',zone:'原料库',qty:1,price:12.35,note:'核算演练'})).po
  const doc={po:invoicePO,note:'演练'}
  await remote.act('poApprove',{...doc,revision:1})
  const delivered=await site.act('poReceive',{...doc,revision:2,qty:1,made:today})
  await site.act('incomingCheck',{lot:delivered.lot,report:'TEST-QA',verdict:'合格',note:'验收'})
  const bill=(await remote.api('sourcing?section=bills&q='+invoicePO)).rows[0]
  await remote.act('matchBill',{...doc,snapshot:bill.snapshot,previous:0,claimed:12.35,reference:'TEST-AP'})
  const balanceFor=async()=> (await remote.api('finance?section=payables&q='+invoicePO)).rows[0]
  const {statement}=await balanceFor()
  await remote.act('postPayable',{...doc,statement,revision:0,due:today})
  const payment={...doc,id:randomUUID(),statement,revision:(await balanceFor()).revision,amount:10,reference:'TEST-PAY',booked:today,kind:'付款'}
  const paid=await devices[0].station.act('payment',payment)
  assert.equal((await balanceFor()).balance,2.35)
  console.log('Remote custom buyer, separate approval and onsite-only receipt passed')
  writeFileSync(saved, JSON.stringify({ ...replay[0], erpSession, pdaSession, day, inbound, fresh,delivery,received,inspect,confirmed,payment,paid,observation,verdict }), { mode: 0o600 })
} else {
  const { terminal, cookies, erpSession, pdaSession, entry, day, inbound, fresh,delivery,received,inspect,confirmed,payment,paid,observation,verdict } = JSON.parse(readFileSync(saved))
  const station = client(5921, terminal, cookies)
  assert((await station.api('group')).sites.some(u=>u.code==='PLANT35'))
  console.log(phase,'group directory passed')
  const mobile=client(5921,pdaSession.terminal,pdaSession.cookies,true)
  assert.equal((await mobile.api('session')).user,'admin')
  assert.equal((await mobile.api('pda/fleet')).devices[0].code,'HA-PDA')
  console.log(phase,'PDA login and device identity passed')
  assert.equal((await station.api('decisions',{question:'近7天产量'})).series.length,7)
  console.log(phase,'decision report passed')
  assert.equal((await station.api('workflow')).board.templates[0].version,1)
  if(!process.env.MES_AUTO_LAB){
    const alert=Number(readFileSync(lab+'/alert51.txt','utf8'))
    const record=(await station.api('operations/alerts?alert='+alert)).detail
    assert.equal(record.state,'已关闭')
    assert.equal(record.history[0].actor,'accept.40')
    assert.deepEqual(record.history.map(e=>e.action),['复核关闭','提交处理','信号恢复','认领','首次触发'])
    console.log(phase,'closed alert and full audit trail verified')
    const config=await station.api('industry')
    assert.deepEqual([config.board.published.revision,config.board.published.profile.code,config.production.code],[2,'household','food'])
    console.log(phase,'industry configuration and production rules verified')
    const launch=await station.api('launch')
    assert(launch.history.length===20 && launch.more)
    assert.equal(launch.report.seq,launch.history[0].seq)
    assert.deepEqual(launch.report.snapshot.proofs.map(e=>e.item).sort(),[...launch.items,'试点运行复盘'].sort())
    assert.equal(launch.history[0].actor,'accept.40')
    if(phase==='promoted')assert(!launch.ready)
    const standard=await station.api('mdm?kind='+encodeURIComponent('物料')+'&code=HA49')
    assert.equal(standard.history[0].actor,'accept.40')
    assert.equal(standard.version,1)
    assert.equal(standard.name,'演练物料')
    console.log(phase,'master data version and approver verified')
    const ledger=await station.api('extensions?code=HA46')
    assert.equal(ledger.items[1].number,'HA-0001')
    assert.equal(ledger.items[1].payload.device,'D01')
    assert.equal(ledger.items[0].number,'HA-0002')
    assert.equal(ledger.items[0].payload.device,'D02')
    console.log(phase,'extension form and ledger verified')
    const run=await station.api('automation?flow=HA47')
    const promoted=phase==='promoted'
    assert.equal(run.runs.length,2)
    assert.deepEqual(run.runs.map(r=>r.route),['YN','YY'])
    assert(ledger.items.every(r=>r.payload.area==='A' && r.reference==='AR-0001' && r.groups[0].name==='设备明细'))
    console.log(phase,'business page, mapped fields and workflow routes verified')
    assert.equal(run.runs[1].state,'已完成')
    assert.equal(run.runs[1].logs.length,2)
    assert.equal(run.runs[0].state,promoted?'已完成':'待执行')
    assert.equal(run.runs[0].logs.length,promoted?2:1)
    assert.equal((await station.api('messages?category=automation')).matched,promoted?2:1)
    console.log(phase,'automation delivery and pending task recovery verified')
    const archive=(await station.api('governance')).archives[0]
    assert.equal((await station.api('governance',{op:'verify',id:archive.id,note:'故障切换后核验'})).detail,'封存校验一致')
    console.log(phase,'audit seal verified')
    console.log(phase,'launch evidence preserved')
  }
  assert.deepEqual((await station.api('preferences')).pins,['qc','orders'])
  const desk=await station.api('desk')
  assert.equal(desk.views[0].name,'库龄核对')
  assert.deepEqual(desk.layout.widgets,['metrics','views'])
  assert((await station.api('lookup',desk.views[0].query)).items.length)
  const reportTemplate=(await station.api('analytics')).designs[0].design
  assert.equal(reportTemplate.name,'库存核对')
  assert((await station.api('analytics/preview',reportTemplate)).cells.length)
  console.log(phase,'desk layout, report and query preserved')
  console.log(phase,'personal menu order preserved')
  console.log(phase,'workflow version passed')
  const erp=client(5921)
  assert.deepEqual(await erp.api('open/DRILL/submit',erpSession.erpInput,200,erpSession.erpKey),erpSession.erpResult)
  const board=await station.api('integration?client=DRILL')
  assert.equal(board.received,1)
  assert(board.messages.some(m=>m.topic==='inventory'))
  console.log(phase,'ERP key, receipt replay and outbound queue passed')
  const energy=(await station.api('energy?month=2024-06&meter=WM-HA')).state
  assert.equal(energy.samples[0].value,42)
  assert.equal(energy.rates[0].normal,3.2)
  console.log(phase,'energy meter and tariff passed')
  assert.equal(
    (await station.api('production-day?day=' + day)).handoffs[0].summary,
    '跨节点交班验证',
  )
  assert.deepEqual(await station.act('replacement',inbound),fresh)
  assert.deepEqual(await station.act('poReceive',delivery),received)
  assert.deepEqual(await station.act('qInspect',observation),verdict)
  assert.equal((await station.api('qms?section=records&q='+received.lot)).rows[0].readings[0][0],100)
  assert.equal((await station.api('plm?section=designs&q=PLM-HA')).rows[0].status,'试制通过')
  assert.equal((await station.api('plm?section=history&q=TRY-1')).rows[0].output_kg,1)
  assert.equal((await station.api('overview?line=1')).rules.find(r=>r.metric==='pending').threshold,12)
  console.log(phase,'overview rule passed')
  assert.equal((await station.api('payroll?section=rates&q=HR29')).rows[0].hourly,25)
  assert.equal((await station.api('hr?section=roster&q=HR29&from='+day)).rows[0].team,'演练班组')
  console.log(phase,'HR roster and rate passed')
  const record=await station.api('aps?revision=1')
  assert.equal(record.plan.slots[0].job.product,'APS28')
  assert.equal(record.plan.slots[0].job.code,record.urgent)
  console.log(phase,'APS schedule and priority passed')
  console.log(phase,'PLM design and trial passed')
  console.log(phase,'QMS original measurement and receipt replay passed')
  assert.deepEqual(await station.act('incomingCheck',inspect),confirmed)
  assert.equal((await station.api('lot-ledger?lot='+received.lot)).balance.frozen,false)
  assert.deepEqual(await station.act('payment',payment),paid)
  assert.equal((await station.api('finance?section=payables&q='+payment.po)).rows[0].balance,2.35)
  assert.equal((await station.api('sales?section=customers&q='+encodeURIComponent('演练门店'))).rows[0].credit,305.55)
  assert.equal((await station.api('wms?section=bins&q=WH-01')).rows[0].free,3)
  assert.equal((await station.api('wms?section=supply&q=WH-01')).rows[0].target,6)
  console.log(phase,'smart WMS rule passed')
  assert.equal((await station.api('cost-period?month=2024-06')).pool.labor,123.45)
  console.log(phase,'monthly cost pool passed')
  assert.equal((await station.api('telemetry?machine=MA-HA')).samples[0].total,123)
  console.log(phase,'telemetry sample passed')
  assert.equal((await station.api('equipment?section=assets&q=MA-HA')).rows[0].ideal,8)
  console.log(phase,'machine schedule and cycle time passed')
  console.log(phase,'WMS bin capacity passed')
  console.log(phase,'sales customer credit passed')
  console.log(phase,'AP payment replay and outstanding balance passed')
  console.log(phase,'incoming inspection replay passed')
  assert.equal((await station.api('purchases?q='+delivery.po)).orders[0].remaining,2)
  console.log(phase,'purchase receipt replay and remaining quantity passed')
  const balance = (await station.api('lot-ledger?lot=SUP-LAB')).balance
  assert.deepEqual([balance.warehouse,balance.supplierReturned,balance.difference],[5,4,0])
  assert.equal((await station.api('lot-ledger?lot='+fresh.lot)).balance.frozen,true)
  assert.ok((await station.api('messages?category=stock&q='+encodeURIComponent(fresh.lot))).items[0].seen)
  console.log(phase,'message receipts preserved')
  console.log(phase, 'supplier exchange receipt and frozen stock verified')
  const replayed = await station.act('feed', entry)
  assert.equal(replayed.weighing.net,20)
  const measured = await station.api('weighing/preview',{batch:entry.batch,lot:entry.lot,device:entry.device})
  assert.equal(measured.history.length,phase==='standby'?1:2)
  assert.equal(measured.history[0].evidence.quantity,1)
  console.log(phase,'measurement replay and quantities preserved')
  const qty = async () =>
    (await station.api('state')).allocations.find(
      (x) =>
        x.batch === entry.batch &&
        x.device === entry.device &&
        x.lot === entry.lot,
    ).qty
  assert.equal(await qty(), phase === 'standby' ? 2 : 1)
  await station.act('feed', { ...entry, id: randomUUID() })
  assert.equal(await qty(), phase === 'standby' ? 1 : 0)
  console.log(phase, 'session, device, replay and new stock transaction passed')
  if (
    phase === 'promoted' &&
    process.env.MES_RELEASE &&
    !process.env.MES_AUTO_LAB
  ) {
    // Use the surviving application, the original station and a distinct named reviewer.
    const { batch, lot } = entry
    const qa = client(5921),
      password = randomUUID(),
      login = 'recall.lab',
      note = '试验凭证'
    await station.api('accounts', {
      login,
      password,
      roleKey: 'qc',
      fullName: '演练复核员',
      note,
      enabled: true,
    })
    await qa.api('login', { login, password })
    await station.act('return', { batch, lot, target: 'D02', qty: 2 })

    await qa.act('inspect', { batch, kind: '首袋喷码', photo, passed: true })
    await qa.act('inspect', {
      batch,
      kind: '巡检',
      grams: 80,
      metal: true,
      seal: true,
      weightOk: true,
    })
    await station.act('report', { batch, qty: 10 })
    const qty = (await station.api('state')).batches.find(
      (b) => b.code === batch,
    ).qty
    assert.equal(qty, process.env.SHIFT_REPLAY === '1' ? 58 : 10)
    const job = (await station.act('print', { batch, qty })).id
    await station.act('printed', { batch, job, qty })
    await station.act('label', { batch, qty })
    await station.act('close', { batch })
    await station.act('stock', { batch })
    await qa.act('inspect', { batch, kind: '终检', passed: true })
    await qa.act('release', { batch, qty: 1 })
    const ship = { batch, qty: 2, customer: '演练客户甲' }
    await station.act('ship', ship)
    await station.act('ship', { ...ship, customer: '演练客户乙' })
    const [hold, other] = await Promise.all([
      qa.act('recallHold', { batch, note }),
      station.act('ship', { ...ship, customer: '并发出货样本' }, [200, 422]),
    ])
    const impacted = (await qa.api('recalls')).find((r) => r.id === hold.id)
    assert.equal(impacted.deliveries.length, other.ok ? 3 : 2)
    assert.equal(impacted.shipped, 2 * impacted.deliveries.length)
    await station.act('ship', ship, 422)
    let rev = 1
    const progress = (who, action, extra = {}) =>
      who.act(action, {
        batch,
        note,
        recall: hold.id,
        revision: rev++,
        ...extra,
      })
    await progress(station, 'recallConfirm')
    await progress(station, 'recallIsolate', { qty: impacted.onsite })
    for (const { slip, qty } of impacted.deliveries) {
      await progress(station, 'recallNotify', { slip })
      await progress(station, 'recallReceive', { slip, qty })
    }
    await progress(qa, 'recallClose')
    // Exercise production-only paths on the promoted database. The original line is free.
    await station.act('material',{code:'W-A',name:'暂存样本',kind:'半成品',unit:'袋',kg:1,days:2})
    await station.act('product',{code:'W-P',name:'调味试验',bom:'M',mode:'手动',wipMaterial:'W-A',unitsPerCase:2})
    const next = await station.act('order',{line:1,product:'W-P',qty:1})
    const processBatch = (await station.act('start',{wo:next.wo})).batch
    const work = {batch:processBatch}
    await qa.act('inspect',{...work,kind:'清场',photo,passed:true})
    await station.act('issue',{...work,lot:'SUP-LAB',qty:1,target:'D01',overrideReason:'演练'})
    await station.act('feed',{...work,lot:'SUP-LAB',qty:1})
    await station.act('report',{...work,qty:1})
    await station.act('close',work)
    const wip = await station.act('stageWip',{...work,zone:'冷库'})
    await qa.act('inspect',{...work,kind:'巡检',grams:100,metal:true,seal:true,weightOk:true})
    await qa.act('inspect',{...work,kind:'终检',passed:true})
    await qa.act('releaseWip',{...work,lot:wip.lot,qty:1})
    const wipBalance = (await station.api('lot-ledger?lot='+wip.lot)).balance
    assert.deepEqual([wipBalance.frozen,wipBalance.warehouse,wipBalance.difference],[false,2,0])
    assert.equal((await station.api('trace/'+wip.lot)).processes[0].inputs[0],'SUP-LAB')
    console.log('Promoted database WIP production, custody, QA and ancestry passed')
    const mrp = await station.api('planning?days=1')
    const demand = mrp.sales.find(row=>row.customer==='排产验证')
    await station.act('planOrder',{sale:demand.code,product:'P',line:1,qty:6,day:mrp.today})
    assert.equal((await station.api('planning?days=1')).sales[0].remaining,4)
    console.log('Promoted sales plan and remaining demand passed')
    await station.act('ship', ship, 422)
    console.log(
      'Named reviewer, simultaneous hold and shipment, multi-customer recovery and permanent dispatch block passed',
      impacted.deliveries.length,
      'slips',
    )
  }
}
