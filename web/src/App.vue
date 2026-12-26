<script setup lang="ts">
import { computed, nextTick, onMounted, onScopeDispose, ref, toRaw, watch } from 'vue';
import { SnapshotReads } from './workspace/snapshot';
import { useLiveWorkspace } from './workspace/useLiveWorkspace';
import ReportActions from './production/ReportActions.vue';
import { useInspectionPhoto } from './quality/useInspectionPhoto';
import { reportDenial } from './production/offlinePolicy';
import QRCode from 'qrcode';
import { BookOpenCheck, ScanLine, ShieldCheck, Search, ChevronRight, Menu, RefreshCw, Plus, LogOut, Clock3, Download, WifiOff, Building2, Factory, CheckCircle2, ChevronDown, TriangleAlert, ArrowRight, Star, BadgeCheck, MonitorSmartphone } from 'lucide-vue-next';
import AuditBoard from './AuditBoard.vue';
import { defineAsyncComponent } from 'vue';
const EbrDesk = defineAsyncComponent(() => import('./EbrDesk.vue'));
const ProcessDesk = defineAsyncComponent(() => import('./ProcessDesk.vue'));
const SopDesk = defineAsyncComponent(() => import('./SopDesk.vue'));
const AndonDesk = defineAsyncComponent(() => import('./AndonDesk.vue'));
const Wallboard = defineAsyncComponent(() => import('./Wallboard.vue'));
const WorkflowDesk = defineAsyncComponent(() => import('./WorkflowDesk.vue'));
const DecisionDesk = defineAsyncComponent(() => import('./DecisionDesk.vue'));
const ErpDesk = defineAsyncComponent(() => import('./ErpDesk.vue'));
const PdaDesk = defineAsyncComponent(() => import('./PdaDesk.vue'));
const GroupDesk = defineAsyncComponent(() => import('./GroupDesk.vue'));
const EnergyDesk = defineAsyncComponent(() => import('./EnergyDesk.vue'));
const TelemetryDesk = defineAsyncComponent(() => import('./TelemetryDesk.vue'));
const OverviewDesk = defineAsyncComponent(() => import('./OverviewDesk.vue'));
const WorkforceDesk = defineAsyncComponent(() => import('./WorkforceDesk.vue'));
const ScheduleDesk = defineAsyncComponent(() => import('./ScheduleDesk.vue'));
const DevelopmentDesk = defineAsyncComponent(() => import('./DevelopmentDesk.vue'));
const QualityDesk = defineAsyncComponent(() => import('./QualityDesk.vue'));
const EquipmentDesk = defineAsyncComponent(() => import('./EquipmentDesk.vue'));
const StorageDesk = defineAsyncComponent(() => import('./StorageDesk.vue'));
const SalesDesk = defineAsyncComponent(() => import('./SalesDesk.vue'));
const FinanceDesk = defineAsyncComponent(() => import('./FinanceDesk.vue'));
const Sourcing = defineAsyncComponent(() => import('./Sourcing.vue'));
const Purchasing = defineAsyncComponent(() => import('./Purchasing.vue'));
import InventoryTools from './InventoryTools.vue';
const MasterDesk = defineAsyncComponent(() => import('./MasterDesk.vue'));
const AutomationDesk = defineAsyncComponent(() => import('./AutomationDesk.vue'));
const AutomationEditor=ref<{canLeave:()=>boolean}>();
const ExtensionStudio = defineAsyncComponent(() => import('./ExtensionStudio.vue'));
import Security from './Security.vue';
import ScopedDesk from './ScopedDesk.vue';
import AdminBoard from './AdminBoard.vue';
import ProcessTrace from './ProcessTrace.vue';
import { exportProduction } from './production/exportProduction';
import StockBoard from './StockBoard.vue';
import BatchUsage from './BatchUsage.vue';
import Shipments from './Shipments.vue';
import QualityBoard from './QualityBoard.vue';
import InspectionHistory from './InspectionHistory.vue';
import RecallDesk from './RecallDesk.vue';
import Incidents from './Incidents.vue';
import Pager from './Pager.vue';
import TransferCenter from './TransferCenter.vue';
import LineCaseDesk from './LineCaseDesk.vue';
import FreezeDesk from './FreezeDesk.vue';
import MessageCenter from './MessageCenter.vue';
import Planning from './Planning.vue';
import Management from './Management.vue';
import ScannerTrial from './ScannerTrial.vue';
import BusinessImport from './BusinessImport.vue';
import WorkspaceNav from './WorkspaceNav.vue';
import Dashboard from './Dashboard.vue';
import QueryStudio from './QueryStudio.vue';
import DeskStrip from './DeskStrip.vue';
import Production from './Production.vue';
const Corrections = defineAsyncComponent(()=>import('./Corrections.vue'));
import { example, parse } from './excel';
import {
  terminal,
  actions,
  request,
  db,
  fmt,
  date,
  jpeg,
  ApiError,
  setActor,
  type Row,
} from './api';
import { shellWaiting, shellFailed } from './offlineShell';
import BatchHistory from './BatchHistory.vue';
import { firstPage, readWorkspace, offlineState, type HistoryPage } from './workspaceRefresh';
import { capGrants, rememberGrants, stopGrant } from './offlineLedger';
import { nav } from './workspace/navigation';
import { useWorkspaceAccess } from './workspace/useWorkspaceAccess';
import { useOfflineProduction } from './production/useOfflineProduction';
import { useFeed } from './production/useFeed';
import FeedPanel from './production/FeedPanel.vue';
const fallback: Row = {
  materials: [],
  products: [],
  orders: [],
  batches: [],
  allocations: [],
  reports: [],
  jobs: [],
  shipments: [],
  checks: [],
  events: [],
  lines: [],
  lots: [],
  grants: [],
};
const shortcut=ref<Row>();
const handheld=/\bHeguPDA\//.test(navigator.userAgent);
const locked=ref(''), enrollment=ref(''), activating=ref(false);
const inbox=ref<Row>({});
const page = ref(location.hash.slice(1) || (handheld?'pda':'home')),
  current = computed(() => nav.find((n) => n.k === page.value) ?? nav[0]);
const state = ref<Row>({ ...fallback }),
  s = state;
const IdentityCenter = defineAsyncComponent(()=>import('./IdentityCenter.vue'))
const showIdentity = ref(false)
const loginCode = ref('')
const session = ref<Row>({}),
  sessionReady = ref(false),
  logged = ref(false),
  login = ref('admin'),
  password = ref(''),
  mobile = ref(false),
  query = ref(''),
  error = ref(''),
  busy = ref(false),
  offline = ref(false),
  last = ref(''),
  clock = ref(new Date());
const { onsite, managed, accessTime, liveRoles, purchaseRead, purchaseWrite, visibleNav, hasMenu, workSession, allowed, canManage, canScan, canTransfer, canImport, canReconcile, canCleanQueue } = useWorkspaceAccess({session,s});
const purchaseProposal = ref<Row>();
const focusNeeds = ref(false);
const adminTab = ref('lines');
const desk=ref<Row>({})
const studio=ref<InstanceType<typeof QueryStudio>>()
function showStudio(mode:string,name?:string){studio.value?.show(mode,name)}
function browseResult(r:Row){
  if(offline.value)return;
  go(r.kind,{scan:r.code,message:crypto.randomUUID()})
  if(['stock','orders','qc'].includes(r.kind))query.value=r.code
}
const workspaceNav=ref<InstanceType<typeof WorkspaceNav>>()
const narrow=ref(false),density=ref('standard')
watch(()=>session.value.user,()=>{adminTab.value='lines';desk.value={}});
const paired = computed(() => rows('terminals').find((t) => t.local));
const device = ref(localStorage.getItem('device') || 'D01'),
  form = ref<Row>({}),
  modal = ref(''),
  errForm = ref(''),
  notice = ref(''),
  selected = ref(localStorage.getItem('currentBatch') || ''),
  trace = ref<Row>(),
  qr = ref(''),
  codeSearch = ref('');
const rows = (k: string): Row[] => s.value[k] || [];
const batch = (code: string) => rows('batches').find((b) => b.code === code);
const material = (code: string) =>
  rows('materials').find((m) => m.code === code)?.name || code;
const product = (code: string) =>
  rows('products').find((m) => m.code === code)?.name || code;
const lot = (code: string) => rows('lots').find((m) => m.code === code);
const orders = computed(() => {
  // Batches arrive newest first. Index once per refresh, including split orders.
  const production=new Map<string,{done:number;batch:string}>()
  for(const b of rows('batches')){
    const v=production.get(b.wo)
    if(v)v.done+=b.qty
    else production.set(b.wo,{done:b.qty,batch:b.code})
  }
  const products=new Map(rows('products').map(x=>[x.code,x.name]))
  return rows('orders').map((o): Row => {
    const summary=production.get(o.code)
    const done=o.done??summary?.done??0
    return {...o,name:products.get(o.product)??o.product,done,
      percent:Math.round((done*100)/o.plan),batch:o.latest??summary?.batch}
  })
});
const running = computed(() =>
  rows('batches').filter((b) => b.state === '生产中'),
);
const orderOf = (b: Row) => orders.value.find((o) => o.code === b.wo);
const active = computed(() => batch(selected.value));
const wrongLine = computed(
  () =>
    !!paired.value &&
    !!active.value &&
    paired.value.line !== orderOf(active.value)?.line,
);
const lots = computed(() =>
  rows('lots').map((l): Row => {
    const diff = (Date.parse(l.expires) - Date.parse(s.value.today)) / 86400000;
    return {
      ...l,
      name: material(l.material),
      diff,
      warning: diff <= (s.value.policy?.warning ?? 30),
      critical: diff <= (s.value.policy?.critical ?? 7),
      status: l.wip_pending
        ? '冻结待检'
        : l.upstream
          ? '上游冻结'
          : l.frozen
            ? '已冻结'
            : diff < 0
              ? '已过期'
              : diff <= (s.value.policy?.warning ?? 30)
                ? diff + ' 天到期'
                : '正常',
      danger: l.frozen || l.upstream || diff < 0,
    };
  }),
);
const alerts = computed(() =>
  lots.value.filter((l) => l.status !== '正常' && l.qty + l.on_line > 0),
);
const alloc = computed(() =>
  rows('allocations').filter((a) => a.batch === selected.value && a.qty > 0),
);
const openRecalls = computed(() =>
  rows('batches').filter((b) => ['隔离中', '召回中'].includes(b.recall)),
);
const qcBatches = computed(() =>
  filtered(
    rows('batches').map(
      (b): Row => ({ ...b, line: orderOf(b)?.line, name: product(b.product) }),
    ),
  ),
);
const deviceFault = computed(
  () =>
    active.value &&
    rows('faults').find(
      (f) =>
        f.line === orderOf(active.value!)?.line && f.device === device.value,
    ),
);
const lineDesk=ref<InstanceType<typeof LineCaseDesk>>()
const pausedLines=ref<number[]>([])
const activeLine=computed(()=>active.value?orderOf(active.value)?.line:undefined)
const qualityWarning = computed(() => {
  if(pausedLines.value.includes(activeLine.value))return '该产线已停线，需独立复产审批后方可投料';
  const records = rows('checks').filter((c) => c.batch === selected.value);
  if (records.some((c) => !c.passed && !c.recheck))
    return '质检异常，暂停本批生产，请先整改复验';
  if (active.value?.industry) return active.value.industry.cleared ? '' : '请在工艺路线完成清场和容器确认';
  if (!records.some((c) => c.kind === '清场' && c.passed && c.photo))
    return '投料前请先完成清场检查并拍照';
  return '';
});
const reminder = computed(() => {
  const b = active.value;
  if (!b) return '';
  const now = clock.value.getTime();
  if (
    (b.due && Date.parse(b.due) <= now) ||
    (b.rules.mode === '数量' && b.qty >= Number(b.rules.limit))
  )
    return b.rules.strict
      ? '已达到严格分批条件，请结批'
      : '已达到弹性分批条件，建议切换批次';
  if (
    now - Date.parse(b.last_report || b.started) >=
    Number(b.config.interval || 60) * 60000
  )
    return '已到报工时间，请核对本次新增箱数';
  return '';
});
const { queue, pending, stopped, allGrants, myGrants, cleaning, clearReviewed, stopLocalLine, stopLot, refreshQueue, flush } = useOfflineProduction({
  session, device, selected, offline, onsite, error, rows, reload, logged, activeLine,
  canCleanQueue, batch, orderOf, toast,
});
const feedController = useFeed({
  session, device, selected, offline, onsite, error, rows, reload, s, page, busy,
  wrongLine, deviceFault, qualityWarning, active, myGrants, stopped, queue, refreshQueue,
  allowed, lot, material,
});
const { barcode, scan, feedMsg, largeScan, toggleLarge, scanClock, uncertain,
  remaining, verifyScan, feed } = feedController;
const cfg = (line: number) =>
  rows('lines').find((l) => l.id === line)?.config || {};
const filtered = (list: Row[]) =>
  list.filter(
    (o) =>
      !query.value ||
      JSON.stringify(o).toLowerCase().includes(query.value.toLowerCase()),
  );
const listPage = ref<Row[]>([]);
const listKind = computed(
  () =>
    (
      ({
        base: 'partners',
        orders: 'orders',
        ship: 'shipments',
        print: 'jobs',
      }) as Row
    )[page.value] || '',
);
const usePages = computed(
  () => listKind.value && s.value.paged?.[listKind.value],
);
const show = (k: string) =>
  usePages.value && listKind.value === k ? listPage.value : filtered(rows(k));
const freezeDesk=ref<InstanceType<typeof FreezeDesk>>()
const freezeVisible=computed(()=>managed.value ?
  ['freeze','feed','reconcile'].some(k=>s.value.access?.actions?.includes(k) && liveRoles.value.some(r=>r.actions.includes(k))) :
  ['admin','leader','worker','operator','qc'].includes(session.value.roleKey))
const lineVisible=computed(()=>freezeVisible.value || session.value.roleKey==='warehouse' ||
  managed.value && ['lineStop','lineResume'].some(k=>s.value.access?.actions?.includes(k) && liveRoles.value.some(r=>r.actions.includes(k))))
watch(()=>[session.value.user,lineVisible.value],()=>{pausedLines.value=[]})
function openMessage(item:Row){
  if(item.category==='ebr')return go('ebr',{batch:item.code,review:true})
  if(item.category==='sop')return go('sop',item.code.startsWith('doc/')?{doc:Number(item.code.slice(4))}:{tab:'first'})
  if(item.category==='eam')return go('equipment',{section:item.code.startsWith('job/')?'repairs':'plans',q:item.code.slice(item.code.indexOf('/')+1)});
  if(item.category==='andon')return go('andon',{ticket:Number(item.code)});
  if(item.category==='linecase')return lineDesk.value?.show(Number(item.code));
  if(item.category==='freeze') return freezeDesk.value?.show(Number(item.code));
  if(offline.value)return;
  if(item.category==='operations'){
    go('config',{alert:Number(item.code),message:item.token})
    if(page.value==='config')adminTab.value='alerts'
    return
  }
  if(item.category==='automation'){
    const [form,number]=item.code.split('/')
    return number?go('extensions',{form,number,message:item.token}):go('automation',{flow:form,message:item.token})
  }
  if(item.category==='analytics')return showStudio('analytics',item.code);
  if(item.category==='result')go('workflow',{scan:item.code, message:item.token, tab:'我发起的'});
  else go(item.category,{scan:item.code, message:item.token});
  if(page.value==='stock')query.value=item.code;
}
const extensionEditor=ref<{canLeave:()=>boolean}>()
function go(k: string, jump?: Row) {
  if(page.value==='automation' && (k!=='automation'||jump?.message) && AutomationEditor.value && !AutomationEditor.value.canLeave()){
    location.hash='automation'
    return
  }
  if(page.value==='extensions' && (k!=='extensions'||jump?.message) && extensionEditor.value && !extensionEditor.value.canLeave()){
    location.hash='extensions'
    return
  }
  shortcut.value=jump;
  if(k==='feed' && jump?.scan)barcode.value=jump.scan;
  if (managed.value && !hasMenu(k) && visibleNav.value.length)
    k = visibleNav.value[0].k;
  page.value = k;
  location.hash = k;
  mobile.value = false;
  query.value = '';
  modal.value = '';
  error.value = '';
  if (k === 'feed') nextTick(() => scan.value?.focus());
}
window.onhashchange = () => {
  const key = location.hash.slice(1) || 'home';
  if (page.value !== key) go(key);
};
function openAlert(key: string, code?: string) {
  if (key === 'launch-freezes') return freezeDesk.value?.show();
  if (key === 'launch-pauses') return lineDesk.value?.show();
  if (key === 'launch-alerts') {adminTab.value='alerts';return}
  if (key === 'launch-repairs') return go('equipment',{section:'repairs'});
  if (key === 'launch-stops') return go('equipment',{section:'stops'});
  if (key === 'launch-firsts') return go('sop',{tab:'first'});
  go(key);
  if (code && key === 'reports') selected.value = code;
  else if (code) query.value = code;
}
let toastTimer = 0;
function toast(t: string) {
  notice.value = t;
  clearTimeout(toastTimer);
  toastTimer = window.setTimeout(() => (notice.value = ''), 3200);
}
const historyPage = ref(firstPage());
const historyLoading = ref(false);
function changeHistory(next:HistoryPage) {
  historyPage.value = next;
  historyLoading.value = true;
  void reload();
}
watch(page, (next) => {
  const {search,status,anchors}=historyPage.value;
  if (search || status || anchors.length) changeHistory(firstPage());
  else if(next==='home' && logged.value && !managed.value && !offline.value) void reload();
});
const reads = new SnapshotReads();
let readVersion = 0;
async function reload():Promise<boolean|undefined> {
  const version = ++readVersion;
  if (!logged.value) return;
  const readSignal = reads.begin();
  try {
    const current = toRaw(state.value);
    const data = await readWorkspace(current,historyPage.value,page.value==="home" && !managed.value, readSignal);
    if (version !== readVersion) return;
    if(data.batchPage?.invalid && historyPage.value.anchors.length){
      toast('分页位置已变化，已返回首页');
      historyPage.value=firstPage();
      return await reload();
    }
    for (const k in fallback) data[k] ??= [];
    if (onsite.value && data.grants !== current.grants) {
      await rememberGrants(data.grants);
      if (version !== readVersion) return;
    }
    state.value = data;
    if (managed.value && !visibleNav.value.some((n) => n.k === page.value))
      go(visibleNav.value[0]?.k || 'home');
    if (paired.value) device.value = paired.value.device;
    // An isolated factory LAN can reach MES while the browser reports no Internet.
    offline.value = false;
    last.value = new Date(data.now).toLocaleTimeString('zh-CN', {
      hour12: false,
    });
    if (!active.value || active.value.state !== '生产中')
      selected.value = running.value[0]?.code || '';
    if (onsite.value && (!data.partial || ['access','lines','products','materials','orders','batches','lots','grants','allocations','checks','reports','terminals','faults','minutes','supervisor','inputs','policy','today','productionDay'].some(k => data[k] !== current[k])))
      await (
        await db
      ).put(
        'cache',
        offlineState(data,session.value),
        'state',
      );
    return true;
  } catch (e: any) {
    if (version !== readVersion) return;
    if (e instanceof ApiError && ![502, 503, 504].includes(e.status)) {
      if (e.status === 401) {
        localStorage.setItem('mesManual', '1');
        logged.value = false;
        password.value = '';
        modal.value = '';
        await (await db).delete('cache', 'session');
        await (await db).delete('cache', 'state');
        await (await db).delete('cache','sopCopies');
      }
      error.value = e.message;
      return;
    }
    offline.value = true;
    const cached = onsite.value && (await (await db).get('cache', 'state'));
    if (
      cached &&
      cached.owner === session.value.user &&
      cached.roleKey === session.value.roleKey &&
      !state.value.cursor
    ) {
      await capGrants(cached.grants || []);
      if (version !== readVersion) return;
      state.value = cached;
    }
    if (!active.value) selected.value = running.value[0]?.code || '';
  } finally {
    reads.finish(readSignal);
    if (version === readVersion) historyLoading.value = false;
  }
}
async function signin() {
  try {
    await request('login', session.value.ssoPending
      ? {login:'company',sso:true,code:loginCode.value}
      : {login:login.value,password:password.value,code:loginCode.value});
    if(location.search.includes('auth=')) history.replaceState({},'',location.pathname);
    localStorage.setItem('mesManual', '1');
    localStorage.setItem('mesUserChange', crypto.randomUUID());
    location.reload();
  } catch (e: any) {
    loginCode.value='';
    if(session.value.ssoPending) session.value.ssoPending=false;
    error.value = e.message;
  }
}
async function logout() {
  if (busy.value || pending.value) {
    error.value = '正在处理业务，请稍后退出';
    return;
  }
  await refreshQueue();
  if (
    (queue.value.length || uncertain.value) &&
    !confirm(
      '本机有待处理记录。退出会保留原始记录，仅原账号可补传或核对扫码回执。确定退出并交给主管核账？',
    )
  )
    return;
  try {
    await request('logout', {});
    sessionReady.value = false;
    logged.value = false;
    ++readVersion;
    reads.cancel();
    localStorage.setItem('mesManual', '1');
    const local = await db;
    if(handheld)window.prompt('hegu-notice','');
    await local.delete('cache', 'session');
    await local.delete('cache', 'state');
    await local.delete('cache','sopCopies');
    localStorage.setItem('mesUserChange', crypto.randomUUID());
    location.reload();
  } catch {
    sessionReady.value = true;
    error.value = '退出未完成，请确认网络后再试';
  }
}
function retryDevice(){location.reload()}
async function activateMobile(){
  if(activating.value)return;
  activating.value=true;
  try{
    await request('pda/activate',{code:enrollment.value, model:navigator.userAgent.match(/HeguModel\/([A-Za-z0-9_.-]+)/)?.[1] || 'Android PDA'});
    localStorage.setItem('mesManual','1');
    if(handheld)window.prompt('hegu-bound','');
    location.hash='pda';location.reload();
  }catch(e:any){locked.value=e.message}finally{activating.value=false}
}
const lifetime = new AbortController();
const { signal } = lifetime;
onScopeDispose(() => {
  lifetime.abort();
  ++readVersion;
  reads.cancel();
  clearTimeout(toastTimer);
});
window.addEventListener('pda-lock',async e=>{
  ++readVersion;
  reads.cancel();
  if(handheld)window.prompt('hegu-notice','');
  locked.value=(e as CustomEvent).detail;
  logged.value=false; modal.value=''; sessionReady.value=true;
  const local=await db;
  await local.delete('cache','session');
  await local.delete('cache','state');
  await local.delete('cache','sopCopies');
}, { signal });
let lastMessage='';
async function refreshInbox(){
  if(!logged.value || offline.value || !hasMenu('pda') || (!handheld && page.value!=='pda' && !visibleNav.value.some(n=>n.k==='workflow')))return;
  try{
    const d=await request('pda/inbox');
    if(!logged.value)return;
    inbox.value=d;
    const text=[d.workflows?'流程待审 '+d.workflows+' 笔':'',d.overdue?'已超时 '+d.overdue+' 笔':'',d.pending?'采购待审批 '+d.pending+' 笔':'',d.arriving && onsite.value?'待收货 '+d.arriving+' 笔':'',queue.value.length?'待补传 '+queue.value.length+' 笔':''].filter(Boolean).join(' · ');
    if(handheld && text!==lastMessage)window.prompt('hegu-notice',text);
    lastMessage=text;
  }catch{inbox.value={unavailable:true}}
}
watch(page,()=>{if(page.value==='pda')refreshInbox()})
const startLive = useLiveWorkspace({
  logged, offline, reload,
  tick() {
    if (managed.value) accessTime.value = Date.now();
    if (offline.value && page.value === 'feed') scanClock.value = Date.now();
  },
  async poll() {
    clock.value = new Date();
    if (busy.value) return;
    await reload();
    if (signal.aborted || !logged.value) return;
    void refreshInbox();
    if (queue.value.length && !offline.value) await flush();
  },
  async reconnect() {
    const refreshed = await reload();
    if (signal.aborted || !logged.value) return;
    if (!refreshed || offline.value || pending.value) return false;
    await flush();
    return true;
  },
  onError(message) { error.value = message; },
});
onMounted(async () => {
  window.addEventListener('hegu-scanner',()=>{
    const field=document.querySelector<HTMLInputElement>('dialog[open] input:not([disabled]):not([type=hidden]),.pdaDesk .scanBox input,.sop-scan');
    (field||scan.value)?.focus();
  }, { signal });
  window.addEventListener('storage', (e) => {
    if (e.key === 'mesUserChange') location.reload();
  }, { signal });
  const local = await db;
  uncertain.value = await local.get('cache', 'scan-pending');
  try {
    session.value = await request('session');
    if(location.search==='?auth=failed') error.value='企业身份验证失败，请联系管理员核对账号映射';
    if (
      !handheld && session.value.demo &&
      !session.value.user &&
      !localStorage.getItem('mesManual')
    ) {
      await request('login', { login: 'admin' });
      session.value = await request('session');
    }
    if(handheld && session.value.handheld)window.prompt('hegu-bound','');
    if (!session.value.user || !onsite.value)
      await local.delete('cache', 'session');
    const sopCache=await local.get('cache','sopCopies');
    if(sopCache && (!onsite.value || !session.value.user || session.value.offlineScope!==sopCache.scope))
      await local.delete('cache','sopCopies');
    if (session.value.user && onsite.value)
      await local.put('cache', toRaw(session.value), 'session');
  } catch (e) {
    if(locked.value)return;
    if(e instanceof ApiError && ![502,503,504].includes(e.status)){
      sessionReady.value=true;error.value=e.message;return;
    }
    session.value = (await local.get('cache', 'session')) || {};
    offline.value = true;
  }
  if (signal.aborted) return;
  setActor(session.value.user);
  logged.value = !!session.value.user;
  sessionReady.value = true;
  if (!logged.value) return;
  if (onsite.value) await refreshQueue();
  await reload();
  if (queue.value.length && !offline.value) await flush();
  refreshInbox();
  startLive();
});
const f = form;
const labels: Record<string, string> = {
  kg: '每计量单位净重（kg，可选）',
  wipMaterial: '产出类型及半成品编码',
  unitsPerCase: '每箱含半成品包装数（整数）',
  caseKg: '每箱成品净重（kg，可选）',
  scrap: '本次报废（kg，可选）',
  loose: '本次散料（kg，可选）',
  zone: '仓区',
  partnerKind: '客商类型',
  decision: '复核意见',
  stations: '工位与设备（工位=设备1,设备2 | 工位=设备3）',
  rates: '每箱标准用量（与配方编码顺序一致，逗号分隔）',
  weight: '新净重（kg）',
  code: '编码',
  name: '名称',
  kind: '类别',
  days: '保质期（天）',
  unit: '计量单位',
  line: '生产线',
  product: '产品',
  material: '物料',
  made: '生产日期',
  supplier: '供应商',
  lot: '物料批号',
  qty: '数量',
  target: '领用设备号',
  dest: '接替设备号',
  batch: '成品批号',
  note: '备注 / 原因',
  customer: '收货客户',
  sale: '销售单号（已建档客户须关联）',
  exchange: '换货单号（仅补发填写）',
  printer: '默认打印机',
  backup: '备用打印机',
  minutes: '全厂离线时限（分钟）',
  interval: '报工提醒间隔（分钟）',
  report: '报工模式',
  printing: '标签打印方式',
  failure: '打印故障处理',
  allocation: '工位领用模式',
  bom: '配方物料编码（逗号分隔）',
  mode: '分批规则',
  limit: '批量上限 / 小时',
  photo: '现场照片',
  passed: '检验结果',
  grams: '实测净重（克）',
  metal: '金属检测',
  seal: '封口检测',
  weightOk: '克重判定',
  strict: '分批限制',
  device: '本机设备号',
};
const fields: Record<string, string[]> = {
  undoFeed: ['note'],
  adjustReport: ['qty', 'note'],
  count: ['qty', 'note'],
  review: ['decision', 'note'],
  move: ['zone', 'note'],
  partner: ['partnerKind', 'name'],
  weight: ['weight', 'note'],
  caseWeight: ['weight', 'note'],
  remainder: ['qty', 'note'],
  import: [],
  pack: ['qty'],
  reconcile: ['qty', 'note'],
  order: ['line', 'product', 'qty'],
  start: [],
  report: ['qty', 'scrap', 'loose', 'note'],
  confirm: [],
  close: [],
  split: ['mode', 'product'],
  material: ['code', 'name', 'kind', 'unit', 'days', 'kg'],
  product: [
    'code',
    'name',
    'bom',
    'rates',
    'wipMaterial',
    'unitsPerCase',
    'caseKg',
    'mode',
    'limit',
    'strict',
  ],
  receive: ['material', 'lot', 'supplier', 'zone', 'made', 'qty'],
  issue: ['batch', 'lot', 'target', 'qty'],
  freeze: ['note'],
  return: ['qty'],
  correct: ['qty', 'note'],
  handover: ['dest', 'note'],
  reserve: ['qty'],
  settle: [],
  supervisor: ['note'],
  remedy: ['note'],
  inspect: ['kind', 'passed', 'photo', 'note'],
  recheck: ['passed', 'photo', 'note'],
  release: ['qty'],
  stageWip: ['zone'],
  releaseWip: ['lot', 'qty'],
  stock: [],
  ship: ['customer', 'qty', 'sale', 'exchange'],
  print: ['batch', 'qty', 'note'],
  printed: ['qty'],
  reroute: ['note'],
  label: ['qty'],
  configure: [
    'stations',
    'report',
    'interval',
    'allocation',
    'printing',
    'printer',
    'backup',
    'failure',
    'minutes',
  ],
};
const inspection = computed(() => ['inspect', 'recheck'].includes(modal.value));
const visibleFields = computed(() => {
  if (inspection.value && form.value.kind === '巡检')
    return [
      ...(modal.value === 'inspect' ? ['kind'] : []),
      'metal',
      'seal',
      'grams',
      'weightOk',
      'photo',
      'note',
    ];
  if (modal.value === 'material' && f.value.kind === '包材')
    return fields.material.filter((k) => k !== 'kg');
  if (modal.value === 'product')
    return fields.product.filter(
      (k) => k !== (f.value.wipMaterial ? 'caseKg' : 'unitsPerCase'),
    );
  return fields[modal.value] || [];
});
const results = [
  ['', '请选择'],
  ['true', '合格'],
  ['false', '异常'],
];
const allowedPrinters = computed(() =>
  rows('printers')
    .filter(
      (p) => !p.exclusive_line || p.exclusive_line === Number(form.value.line),
    )
    .map((p) => p.name),
);
const options = computed<Record<string, any[]>>(() => ({
  printer: allowedPrinters.value,
  backup: allowedPrinters.value,
  partnerKind: ['供应商', '客户'],
  wipMaterial: [
    ['', '成品 · 入成品库'],
    ...rows('materials')
      .filter((m) => m.kind === '半成品')
      .map((m) => [m.code, m.code + ' · ' + m.name + '（' + m.unit + '）']),
  ],
  zone: (modal.value === 'stageWip'
    ? ['原料库', '冷库']
    : modal.value === 'move'
      ? [form.value.previous === '冷库' ? '原料库' : '冷库']
      : ['自动分库', '原料库', '冷库', '包材库']
  ).filter((z) => !managed.value || s.value.access?.zones.includes(z)),
  decision: form.value.stale ? ['驳回'] : [['', '请选择'], '通过', '驳回'],
  metal: results,
  seal: results,
  weightOk: results,
  line: rows('lines').map((l) => [l.id, l.name]),
  product: rows('products').filter((x)=>!x.rules?.plmStopped).map((x) => [x.code, x.name+(x.rules?.plmVersion?' · 配方 V'+x.rules.plmVersion:'')]),
  material: rows('materials')
    .filter((m) => modal.value !== 'receive' || m.kind !== '半成品')
    .map((x) => [x.code, x.code + ' · ' + x.name]),
  batch: (modal.value === 'issue'
    ? running.value
    : rows('batches').filter(
        (b) =>
          !['pack', 'label', 'print'].includes(modal.value) ||
          !b.rules.wipMaterial,
      )
  ).map((x) => [x.code, x.code + ' · ' + product(x.product)]),
  kind:
    modal.value === 'inspect'
      ? batch(f.value.batch)?.rules.wipMaterial
        ? ['清场', '巡检', '终检']
        : ['清场', '首袋喷码', '巡检', '终检']
      : ['主料', '辅料', '包材', '半成品', '成品'],
  passed: [
    ['', '请选择'],
    ['true', '合格'],
    ['false', '异常'],
  ],
  strict: [
    ['false', '弹性'],
    ['true', '严格'],
  ],
  mode:
    modal.value === 'split'
      ? ['同版分批', '原单换版', '拆分工单']
      : ['手动', '数量', '时间', '班次'],
  allocation: ['预分配数量', '指定设备'],
  report: ['线长统一', '工位独立', '线长确认'],
  printing: ['按需打印', '提前打印', '报工打印', '整批打印'],
  failure: ['暂停装箱', '继续装箱后补贴'],
}));
function fieldLabel(k: string) {
  if (k === 'lot' && modal.value === 'releaseWip')
    return '扫描或输入实物半成品批号';
  if (k === 'qty' && modal.value === 'releaseWip') return '留样数量（份）';
  if (k === 'qty' && modal.value === 'count')
    return '实盘数量（仅仓内，不含线边）';
  if (k === 'zone' && modal.value === 'move') return '移入仓区';
  if (k === 'note' && modal.value === 'remedy') return '整改措施及隔离处置记录';
  if (k === 'note' && modal.value === 'supervisor') return '授权变更原因';
  if (k === 'lot' && modal.value === 'receive')
    return '内部批号（留空自动生成）';
  if (k === 'qty')
    return (
      (
        {
          reconcile: '预留中未上传的实际消耗量（可为 0）',
          order: '计划箱数',
          report: '本次新增箱数',
          release: '留样数量（份）',
          printed: '核实可用张数',
          label: '新增实贴箱数',
          reserve: '离线可投整包数',
          correct: '补扣数量',
          ship: '发货箱数',
        } as Row
      )[modal.value] || '数量'
    );
  if (k === 'mode' && modal.value === 'split') return '切换方式';
  return labels[k] || k;
}
function open(k: string, extra: Row = {}) {
  if (!allowed(k)) {
    error.value = '请通过厂内入口操作';
    return;
  }
  modal.value = k;
  errForm.value = '';
  form.value = {
    terminal,
    stations: '投料岗=D01|包装岗=D02',
    id: crypto.randomUUID(),
    device: device.value,
    qty: 1,
    line: managed.value ? rows('lines')[0]?.id : 1,
    days: 365,
    unit: '袋',
    kind: '主料',
    limit: 1000,
    strict: 'false',
    target: device.value,
    batch: selected.value,
    minutes: s.value.minutes,
    interval: 60,
    allocation: '预分配数量',
    report: '工位独立',
    printing: '按需打印',
    failure: '暂停装箱',
    printer: '包装区 01',
    backup: '包装区 02',
    made: s.value.today,
    mode: '手动',
    ...extra,
  };
  if (
    ![
      'undoFeed',
      'adjustReport',
      'remainder',
      'reconcile',
      'pack',
      'report',
      'close',
      'split',
      'confirm',
      'return',
      'correct',
      'handover',
      'reserve',
      'settle',
      'remedy',
      'recheck',
      'inspect',
      'release',
      'stageWip',
      'releaseWip',
      'stock',
      'ship',
      'print',
      'printed',
      'reroute',
      'label',
      'issue',
    ].includes(k)
  )
    delete form.value.batch;
  if (inspection.value) {
    form.value.kind = extra.kind || '清场';
    form.value.metal = form.value.seal = form.value.weightOk = '';
    form.value.passed = '';
  }
  if (k === 'product') form.value.unitsPerCase = 1;
  if (k === 'split') {
    form.value.mode = '同版分批';
    form.value.product = orderOf(batch(form.value.batch)!)?.product;
  }
  for (const key of fields[k] || []) {
    if (options.value[key] && form.value[key] == null) {
      const val = options.value[key][0];
      form.value[key] = Array.isArray(val) ? val[0] : val;
    }
  }
}
const { loadingPhoto, photo } = useInspectionPhoto(form, modal, jpeg, error => {
  errForm.value = error === undefined ? '' :
    error instanceof ApiError ? error.message : '无法读取图片，请重新拍摄';
});
async function submit() {
  if (managed.value && !allowed(modal.value)) {
    errForm.value = '当前授权已失效，请刷新';
    return;
  }
  const k = modal.value;
  if (busy.value || loadingPhoto.value) return;
  if (inspection.value && form.value.kind !== '巡检' && !form.value.passed) {
    errForm.value = '请选择检验结果';
    return;
  }
  if (
    k === 'settle' &&
    (queue.value.some((ev) => ev.grant === form.value.grant) ||
      stopped.value.includes(form.value.grant))
  ) {
    errForm.value = '还有离线记录未上传';
    return;
  }
  busy.value = true;
  errForm.value = '';
  try {
    if (offline.value && k === 'report') {
      if (deviceFault.value) throw new ApiError('该设备已停用');
      if (qualityWarning.value) throw new ApiError(qualityWarning.value);
      const now = Date.now();
      const g = myGrants.value.find(
        (g) =>
          !g.blocked &&
          !stopped.value.includes(g.id) &&
          Date.parse(g.expires) > now &&
          Date.parse(g.issued) <= now,
      );
      if (!g) throw new ApiError('当前设备没有有效离线授权');
      const denial = reportDenial(form.value, active.value?.config.report, session.value.roleKey);
      if (denial) throw new ApiError(denial);
      await (
        await db
      ).put('queue', {
        ...toRaw(form.value),
        action: 'report',
        grant: g.id,
        occurred: new Date().toISOString(),
        user: session.value.user,
      });
      await refreshQueue();
      modal.value = '';
      toast('报工已暂存，联网后以服务器确认为准');
      return;
    }
    if (k === 'freeze' && form.value.signMinutes === '') delete form.value.signMinutes;
    if (k === 'material' && form.value.kind === '包材') delete form.value.kg;
    const r = await request('actions/' + k, form.value);
    if (k === 'settle' || k === 'reconcile') await stopGrant(form.value.grant);
    await reload();
    if (k === 'freeze' && r.ticket) freezeDesk.value?.show(Number(r.ticket));
    if (r.batch) selected.value = r.batch;
    toast(actions[k] + '成功 ' + (r.slip || r.batch || r.lot || r.wo || ''));
    modal.value = '';
  } catch (e: any) {
    errForm.value =
      e instanceof ApiError
        ? e.message
        : '网络异常，结果未知。请核对流水或原单重试。';
  } finally {
    busy.value = false;
  }
}
const formDialog=ref<HTMLFormElement>()
let opener: HTMLElement | null=null
watch(modal,async (name,previous)=>{
  if(name&&!previous)opener=document.activeElement as HTMLElement|null
  await nextTick()
  if(name)formDialog.value?.focus({preventScroll:true})
  else if(opener?.isConnected)opener.focus({preventScroll:true})
})
function trapForm(e:KeyboardEvent){
  const form=formDialog.value
  if(!form)return
  const controls=[...form.querySelectorAll<HTMLElement>('button:enabled,input:enabled,select:enabled,textarea:enabled,a[href]')].filter(el=>el.offsetWidth>0)
  const edge=e.shiftKey?controls[0]:controls.at(-1)
  if(document.activeElement===edge||document.activeElement===form){
    e.preventDefault()
    const next=e.shiftKey?controls.at(-1):controls[0]
    next?.focus()
  }
}
function viewOrder(o: Row) {
  if (o.batch) selected.value = o.batch;
  go(o.state === '生产中' ? 'feed' : 'orders');
  if (o.state !== '生产中') query.value = o.code;
}
const currentMetrics = computed(() =>
  rows('totals').find((t) => t.batch === selected.value),
);
const stockLots = computed(() => {
  const eligible = lots.value.filter((l) => !l.danger && l.qty > 0);
  return lots.value.map(
    (l): Row => ({
      ...l,
      unit: rows('materials').find((m) => m.code === l.material)?.unit,
      preferred:
        l.preferred_code === l.code &&
        !l.danger &&
        l.qty > 0 &&
        eligible.some((a) => a.material === l.material && a.code !== l.code),
    }),
  );
});
const firstLot = computed(
  () =>
    f.value.recommended ||
    stockLots.value.find(
      (l) =>
        l.code === lot(f.value.lot)?.preferred_code && !l.danger && l.qty > 0,
    ),
);
async function lookup(code: string) {
  go('trace');
  codeSearch.value = code.trim();
  trace.value = undefined;
  if (!codeSearch.value) return;
  try {
    trace.value = await request(
      'trace/' + encodeURIComponent(codeSearch.value),
    );
  } catch {
    error.value = '追溯需要连接服务器';
  }
}
async function stockLabel(code: string, name: string, item: Row) {
  qr.value = await QRCode.toDataURL(code, { width: 260, margin: 1 });
  open('preview', { code, name, stockLabel: item?.wip_batch ? item : null });
}
async function preview(code: string, name: string, job?: Row) {
  qr.value = await QRCode.toDataURL(code, { width: 260, margin: 1 });
  open('preview', { code, name, job });
}
async function printNow() {
  if (!onsite.value) return;
  if (busy.value) return;
  const job = f.value.job;
  if (job && modal.value === 'preview') {
    busy.value = true;
    try {
      await request('actions/printcheck', {
        id: crypto.randomUUID(),
        job: job.id,
        batch: job.batch,
        revision: job.revision,
        terminal,
        device: device.value,
      });
      if (f.value.job !== job || modal.value !== 'preview') return;
    } catch (e: any) {
      errForm.value =
        e instanceof ApiError ? e.message : '无法联网核对打印任务，请稍后重试';
      return;
    } finally {
      busy.value = false;
    }
  }
  if (handheld) {
    if(modal.value==='slip' && !offline.value){
      try{if((await request('session')).user!==session.value.user)throw new Error()}
      catch{toast('请重新联网登录后打印');return}
      window.prompt('hegu-slip','');return
    }
    if (offline.value || modal.value!=='preview') {errForm.value='打印需要联网并核对标签';return}
    if (!job) {
      try { if((await request('session')).user!==session.value.user)throw new Error() } catch {errForm.value='无法核对终端授权';return}
    }
    window.prompt('hegu-print',JSON.stringify({code:f.value.code,title:f.value.name,qr:qr.value}))
  } else window.print();
}
function changeUser() {
  if (session.value.demo) signin();
}
const linesForSelect = computed(() =>
  running.value.map((b) => ({
    code: b.code,
    title: orderOf(b)?.line + ' 号线 · ' + orderOf(b)?.name + ' / ' + b.code,
  })),
);
const tabTitle: Row = {
  orders: 'order',
  stock: 'receive',
  base: 'material',
  print: 'print',
};
const quickActions=computed(()=>{
  const labels:Record<string,string>={}
  if(!offline.value)for(const [menu,role] of [['orders','leader'],['stock','warehouse']]){
    const action=tabTitle[menu]
    if(hasMenu(menu) && allowed(action) && (managed.value || ['admin',role].includes(session.value.roleKey)))
      labels[menu]=actions[action]
  }
  return labels
})
function quickCreate(key:string){
  if(quickActions.value[key])open(tabTitle[key])
}
const account = ref(false);
function details(o: Row) {
  return [
    o.wo,
    o.batch,
    o.lot,
    o.source_device && o.source_device !== o.device
      ? '来源 ' + o.source_device
      : '',
    o.note,
  ]
    .filter(Boolean)
    .join(' · ');
}
async function upload(e: Event) {
  const input = e.target as HTMLInputElement,
    file = input.files?.[0];
  if (!file) return;
  try {
    open('import', { items: await parse(file) });
  } catch (ex: any) {
    error.value = ex.message;
  } finally {
    input.value = '';
  }
}
function exportCsv() {
  if (page.value === 'orders' && usePages.value) {
    go('transfers');
    return;
  }
  exportProduction(page.value, s.value, trace.value, codeSearch.value,
    page.value === 'orders' ? filtered(orders.value) : [], material);
}
</script>
<template>
  <div v-if="locked" class="login"><form class="card" @submit.prevent="activateMobile">
    <img src="/logo.svg" width="48"><h1>激活手持终端</h1><p role="alert">{{ locked }}</p>
    <input aria-label="整机激活码" autocomplete="off" placeholder="输入 20 位整机激活码" v-model.trim="enrollment" required maxlength="20"/>
    <button class="primary" :disabled="activating">激活本机</button>
    <button type="button" class="btn" @click="retryDevice">重新核对授权</button>
  </form></div>
  <div v-else-if="!sessionReady" class="login" role="status">正在切换工作台…</div>
  <div v-else-if="!logged" class="login entry-screen">
    <div class="entry-intro"><div><img width="42" src="/logo.svg" alt=""/>禾谷 MES</div>
      <h2>从原料到成品<br>每一批都有迹可循</h2>
      <p><Factory :size="18"/> 生产执行 <BadgeCheck :size="18"/> 质量追溯 <MonitorSmartphone :size="18"/> 移动协同</p>
    </div>
    <form class="card" @submit.prevent="signin">
      <img src="/logo.svg" width="48" />
      <h1>禾谷 MES</h1>
      <p>{{ session.demo ? '本机演示 · 生产管理系统' : session.onsite ? '厂内生产入口' : '远程管理入口' }}</p>
      <template v-if="!session.ssoPending"><input aria-label="账号" autocomplete="username" placeholder="账号" v-model="login" required /><input
        type="password"
        v-model="password"
        placeholder="密码" aria-label="密码" autocomplete="current-password"
        required
      /></template>
      <p v-else>企业身份已确认，请完成本地登录。</p>
      <input v-model.trim="loginCode" aria-label="登录动态验证码" autocomplete="one-time-code" inputmode="numeric" maxlength="6" pattern="[0-9]{6}" placeholder="已绑定时输入 6 位动态码"/>
      <a v-if="session.sso && !session.ssoPending && !handheld" href="/auth/company" class="btn">企业单点登录</a>
      <button class="primary">登录工作台</button
      ><button
        v-if="session.demo"
        class="btn"
        type="button"
        @click="
          login = 'admin';
          password = '';
          signin();
        "
      >
        进入本地演示
      </button>
      <p class="dangertext">{{ error }}</p>
    </form>
  </div>
  <div v-else class="app" :class="{ mobile, narrow, compact: density==='compact' }">
    <div class="shade" v-if="mobile" @click="mobile = false"></div>
    <WorkspaceNav ref="workspaceNav" :key="session.user" :menus="visibleNav" :page="page"
      :session="session" :onsite="onsite" :offline="offline" :managed="managed" :alerts="s.warnings?.total ?? alerts.length"
      :workflows="inbox.workflows || 0" v-model:mobile="mobile" v-model:narrow="narrow" v-model:density="density"
      @go="go" @settings="adminTab=$event" @toast="toast" />
    <IdentityCenter v-if="showIdentity" :session="session" :offline="offline" @close="showIdentity=false"/>
    <main>
      <header>
        <div class="crumb">
          <button class="mobilebtn plain" aria-label="打开导航" @click="mobile = true">
            <Menu :size="21" /></button
          ><Building2 :size="18" />{{ session.factoryName || '禾谷食品一厂' }}<ChevronRight
            :size="14"
          /><strong>{{
            (
              {
                planning: '生产计划',
                management: '管理报表',
                business: '业务数据导入',
                transfers: '任务中心',
                scanner: '扫码联调',
              } as Row
            )[page] || current.name
          }}</strong>
        </div>
        <div class="header-right">
          <span class="signal" :class="{ bad: offline }"
            ><i></i>{{ offline ? '离线模式' : '系统在线' }}</span
          ><span class="clock"
            ><Clock3 :size="15" />{{ s.today }} {{ last }}</span
          ><button v-if="handheld && page!=='pda' && hasMenu('pda')" class="plain" aria-label="移动工作台" @click="go('pda')"><ScanLine :size="18"/></button>
          <QueryStudio :key="JSON.stringify([session.factoryCode,session.user,session.simulation,visibleNav.map(m=>m.k)])" ref="studio" v-model:desk="desk" :menus="visibleNav" :all="nav" :lines="rows('lines')" :offline="offline" :page="page" @visit="browseResult" @toast="toast" @open="account=false"/>
          <button class="plain quick-settings" aria-label="个人工作台" title="个人工作台" @click="account=false;workspaceNav?.edit()"><Star :size="18"/></button>
          <button class="plain" title="刷新" @click="reload">
            <RefreshCw :size="17" /></button
          ><MessageCenter :key="session.user" :offline="offline"
            :attention="!!(inbox.workflows || inbox.pending || (!managed && (s.warnings?.total ?? alerts.length)))"
            @open="account=false" @go="openMessage" />
          <button class="user" @click="account = !account">
            <b>{{ session.role?.slice(0, 1) }}</b
            ><span>{{ session.displayName }}</span
            ><ChevronDown :size="14" />
          </button>
        </div>
        <div v-if="account" class="account card">
          <b>{{ session.role }} · {{ session.user }}</b>
          <template v-if="session.simulation"
            ><small>演示账号切换</small
            ><select
              :disabled="offline"
              :value="session.user"
              @change="
                login = ($event.target as HTMLSelectElement).value;
                changeUser();
              "
            >
              <option v-for="(v, k) in session.roles" :value="k">
                {{ v }}
              </option>
            </select></template
          >
          <label
            >当前设备号<input
              v-model.trim="device"
              :disabled="
                busy || !!queue.length || !!paired || !session.simulation
              "
              maxlength="32" /></label
          ><button :disabled="offline" class="btn" @click="account=false;showIdentity=true"><ShieldCheck :size="16"/>账号安全</button>
          <button :disabled="offline" class="btn" @click="logout">
            <LogOut :size="16" />退出</button
          ><button class="primary" @click="account = false">完成</button>
        </div>
      </header>
      <div class="content" @click="account = false">
        <button v-if="['feed','reports','pda'].includes(page) && hasMenu('process')" class="btn" style="margin:0 8px 12px 0" @click="go('process',{batch:selected})">批次工艺与参数</button>
        <button v-if="['feed','reports','pda'].includes(page) && hasMenu('sop')" class="btn" style="margin-bottom:12px" @click="go('sop',{tab:'work',batch:selected,device:paired?.device||device})">
          <BookOpenCheck :size="16" />{{offline?'离线指导书':'本工位作业指导书'}}
        </button>
        <AndonDesk v-if="['feed','pda'].includes(page) && hasMenu('andon') && onsite &&
            (managed ? allowed('andonCall') : ['admin','leader','operator','worker'].includes(session.roleKey))"
          quick :key="'call-'+session.user" :offline="offline" :onsite="onsite" :session="workSession"
          :line="paired?.line || (session.demo ? activeLine : 0)" :device="paired?.device || device"
          @open="jump=>go('andon',jump)" @toast="toast" />
        <LineCaseDesk v-if="lineVisible" :key="'line-'+session.user" ref="lineDesk" :page="page"
          :offline="offline" :onsite="onsite" :user="session.user" :clock="s.now" :freeze-visible="freezeVisible"
          :local-grants="myGrants.some(g=>!g.blocked && !stopped.includes(g.id))"
          @paused="pausedLines=$event" @changed="reload" @hold="stopLocalLine" @freeze="freezeDesk?.show()" />
        <FreezeDesk v-if="freezeVisible" ref="freezeDesk" :key="session.user"
          :onsite="onsite" :offline="offline" :clock="s.now" :page="page" :device="device" :user="session.user"
          @changed="reload" />
        <div v-if="shellWaiting" class="warning" role="status">
          新版已就绪。{{ queue.length || uncertain ? '请先联网补传并核对扫码回执。' : '' }}当班操作完成后，关闭本机所有 MES 页签再重新打开。
        </div>
        <div v-else-if="onsite && shellFailed && !offline" class="warning" role="status">
          离线资源更新未完成。请保持联网，核对设备空间和网络后重试，勿清除站点数据。
        </div>
        <div v-if="!onsite" class="warning">
          <ShieldCheck :size="18" />远程管理 ·
          {{
            offline
              ? '连接中断，数据可能已过期'
              : '可查看数据及管理档案、账号、工单和产线参数。现场操作须在厂内完成。'
          }}
        </div>
        <div v-if="onsite && (offline || queue.length)" class="warning">
          <WifiOff :size="17" />
          {{ offline ? '网络中断，仅授权设备可离线投料和暂存报工' : '待同步' }}
          · {{ queue.length }} 笔本地记录<button
            class="btn"
            @click="reload().then(flush)"
          >
            检查并同步</button
          ><button
            v-if="queue.length && !offline && canCleanQueue"
            :disabled="cleaning"
            class="btn"
            @click="clearReviewed"
          >
            清理已核账记录
          </button>
        </div>
        <details v-if="queue.length" class="pending-list card padded">
          <summary>查看本机待处理记录</summary>
          <div class="tracerow spread" v-for="e in queue.filter(q => !managed || q.user === session.user ||
            (allowed('reconcile') && rows('grants').some(g => g.id === q.grant)))" :key="e.id">
            <span
              >{{ date(e.occurred) }} · {{ e.user }} / {{ e.device }} ·
              {{ e.batch }} · {{ actions[e.action || 'sync'] }} {{ e.lot }}
              {{ e.qty }}</span
            >
            <strong>{{
              e.action === 'hold'
                ? '等待上报停用'
                : stopped.includes(e.grant) ||
                    rows('grants').some((g) => g.id === e.grant && g.blocked)
                  ? '停用待核账'
                  : e.user !== session.user
                    ? '请切换至原账号'
                    : '等待确认'
            }}</strong>
          </div>
        </details>
        <div v-if="uncertain && !busy" class="warning fail">
          <TriangleAlert :size="17" /> 扫码回执未确认 ·
          {{ uncertain.ev.batch }} / {{ uncertain.ev.lot }} · 请勿重复投料
          <button class="btn" :disabled="offline" @click="verifyScan">
            核对原操作
          </button>
        </div>
        <div v-if="error" class="warning fail">
          {{ error
          }}<button class="plain" @click="error = ''"><X :size="16" /></button>
        </div>
        <div
          v-if="openRecalls.length && page === 'home' && hasMenu('recalls')"
          class="warning spread"
        >
          <b>成品停发 · {{ openRecalls.length }} 批隔离或召回处理中</b
          ><button class="link" @click="go('recalls')">查看召回清单</button>
        </div>
        <BatchHistory v-if="hasMenu(page) && (['qc','reports','stock','print','ship','recalls'].includes(page) || (managed && page==='orders')) && s.batchPage && (s.batchPage.next || historyPage.anchors.length || historyPage.status || historyPage.search)"
          :page="historyPage" :info="s.batchPage" :disabled="offline || busy || historyLoading" @change="changeHistory" />
        <WorkflowDesk v-if="page==='workflow' && visibleNav.some(n=>n.k===page)" :key="session.user + (shortcut?.message || '')" :offline="offline" :shortcut="shortcut" @done="refreshInbox" />
        <DecisionDesk v-else-if="page==='decisions' && visibleNav.some(n=>n.k===page)" :key="session.user" :offline="offline" @go="go" />
        <ErpDesk v-else-if="page==='erp' && visibleNav.some(n=>n.k===page)" :session="workSession" :onsite="onsite" :offline="offline" :key="session.user" />
        <PdaDesk v-else-if="page==='pda' && hasMenu('pda')" :key="session.user" :session="workSession" :offline="offline" :onsite="onsite" :paired="paired" :device="device" :pending="queue.length" :inbox="inbox" :menus="visibleNav.map(n=>n.k)" @go="go" @toast="toast" @reload="reload" />
        <EbrDesk v-else-if="page==='ebr' && hasMenu('ebr')" :key="session.user+session.factoryCode" :session="workSession"
          :onsite="onsite" :offline="offline" :shortcut="shortcut" @toast="toast" @trace="lookup" />
        <ProcessDesk v-else-if="page==='process' && hasMenu('process')" :key="session.user+session.factoryCode"
          :onsite="onsite" :offline="offline" :device="paired?.device||device" :initial="shortcut?.batch||''" />
        <SopDesk v-else-if="page==='sop' && hasMenu('sop')" :key="session.user+session.factoryCode" :session="workSession"
          :onsite="onsite" :offline="offline" :shortcut="shortcut" :device="paired?.device||device" :paired-line="paired?.line" @toast="toast" @back="go('feed')"/>
        <AndonDesk v-else-if="page==='andon' && hasMenu('andon')" :equipment="hasMenu('equipment')" @equipment="jump=>go('equipment',jump)" :key="'andon-'+session.user"
          :session="workSession" :offline="offline" :onsite="onsite" :clock="s.now"
          :line="paired?.line || (session.demo ? activeLine : 0)" :device="paired?.device || device"
          :shortcut="shortcut" @toast="toast" @open="jump=>go('andon',jump)" />
        <GroupDesk :shortcut="shortcut" v-else-if="page==='group' && visibleNav.some(n=>n.k===page)" :key="session.user"
          :session="workSession" :onsite="onsite" :offline="offline" :device="device" @toast="toast" @reload="reload"/>
        <EnergyDesk v-else-if="page==='energy' && visibleNav.some(n=>n.k===page)"
          :key="session.user" :session="workSession" :onsite="onsite" :offline="offline" :device="device"
          @toast="toast" @reload="reload" />
        <TelemetryDesk v-else-if="page==='telemetry' && visibleNav.some(n=>n.k===page)"
          :key="session.user" :session="workSession" :onsite="onsite" :offline="offline" :device="device" />
        <OverviewDesk v-else-if="page==='overview' && visibleNav.some(n=>n.k===page)"
          :key="session.user" :session="workSession" :offline="offline" :device="device" />
        <template v-else-if="['hr','performance','payroll'].includes(page) && visibleNav.some(n=>n.k===page)">
          <WorkforceDesk v-if="s.today" :key="page + session.user" :session="workSession"
            :menu="page" :offline="offline" :device="device" :onsite="onsite"
            :today="s.productionDay || s.today" @reload="reload" @toast="toast" />
          <p v-else>正在读取工厂日期…</p>
        </template>
        <ScheduleDesk v-else-if="page==='aps' && visibleNav.some(n=>n.k===page)"
          :key="page + session.user" :session="workSession" :offline="offline" :device="device"
          @reload="reload" @toast="toast" />
        <DevelopmentDesk
          v-else-if="page==='plm' && visibleNav.some(n=>n.k===page)"
          :key="page + session.user" :session="workSession" :onsite="onsite"
          :offline="offline" :device="device" @reload="reload" @toast="toast"
        />
        <QualityDesk
          v-else-if="['qms','qstandards','qanalysis'].includes(page) && visibleNav.some(n=>n.k===page)"
          :key="page + session.user + session.factoryCode" :menu="page" :session="workSession" :onsite="onsite"
          :offline="offline" :device="device" @reload="reload" @toast="toast"
        />
        <EquipmentDesk
          v-else-if="['equipment','oee','spares'].includes(page) && visibleNav.some(n=>n.k===page)"
          :key="page + session.user" :shortcut="shortcut" :menu="page" :session="workSession" :onsite="onsite"
          :andon-visible="hasMenu('andon')" @andon="ticket=>go('andon',{ticket})"
          :offline="offline" :device="device" @label="preview" @reload="reload" @toast="toast"
        />
        <StorageDesk :shortcut="shortcut"
          v-else-if="page === 'wms' && visibleNav.some(n=>n.k===page)"
          :key="page + session.user" :session="workSession" :onsite="onsite"
          :offline="offline" :device="device" @label="preview" @reload="reload" @toast="toast"
        />
        <SalesDesk
          v-else-if="
            ['sales', 'delivery', 'receivables', 'profit'].includes(page) &&
            visibleNav.some((n) => n.k === page)
          "
          :key="page + session.user"
          :menu="page"
          :session="workSession"
          :onsite="onsite"
          :offline="offline"
          :device="device"
          @reload="reload"
          @toast="toast"
        />
        <FinanceDesk
          v-else-if="
            ['finance', 'costing'].includes(page) &&
            visibleNav.some((n) => n.k === page)
          "
          :key="page + session.user"
          :costing="page === 'costing'"
          :session="workSession"
          :offline="offline"
          :device="device"
          @reload="reload"
          @toast="toast"
        />
        <Sourcing
          v-else-if="
            ['incoming', 'sourcing'].includes(page) &&
            visibleNav.some((n) => n.k === page)
          "
          :key="page + session.user"
          :incoming="page === 'incoming'"
          :session="workSession"
          :onsite="onsite"
          :offline="offline"
          :device="device"
          :clock="s.now"
          @reload="reload"
          @toast="toast"
          @purchase="go('purchase')"
        />
        <Purchasing :key="shortcut?.message" :shortcut="shortcut" @workflow="(scan:string)=>go('workflow',{scan})" :workflows="hasMenu('workflow')"
          v-else-if="page === 'purchase' && purchaseRead"
          :session="workSession"
          :device="device"
          :offline="offline"
          :clock="s.now"
          :today="s.today"
          :proposal="purchaseProposal"
          @used="purchaseProposal = undefined"
          @label="preview"
          @reload="reload"
          @toast="toast"
          @planning="
            focusNeeds = true;
            go('planning');
          "
        />
        <p class="warning" v-else-if="page === 'purchase'">
          当前账号没有采购管理权限
        </p>
        <InventoryTools
          :key="page"
          v-else-if="
            managed && hasMenu(page) && ['supplier', 'ledger'].includes(page)
          "
          :page="page"
          :s="s"
          :allowed="allowed"
          :offline="offline"
          :device="device"
          @reload="reload"
          @lookup="lookup"
          :menu="hasMenu"
        />
        <ScopedDesk :key="shortcut?.message" :widgets="desk.layout?.widgets" :focus="shortcut?.message && shortcut.scan"
          v-else-if="
            managed &&
            (!hasMenu(page) ||
              [
                'orders',
                'stock',
                'feed',
                'reports',
                'qc',
                'ship',
                'home',
              ].includes(page))
          "
          :page="visibleNav.some((n) => n.k === page) ? page : ''"
          :roles="liveRoles"
          :s="s"
          :allowed="allowed"
          :device="device"
          :offline="offline"
          :grants="myGrants"
          :selected="selected"
          :feedback="feedMsg"
          :warning="
            wrongLine
              ? '设备未绑定本产线'
              : deviceFault
                ? '设备故障'
                : qualityWarning || ''
          "
          :busy="busy || !!uncertain"
          @open="open"
          @pick="selected = $event"
          @weigh="barcode = $event.lot;feed($event)"
          @scan="
            barcode = $event;
            feed();
          "
          @stop="stopLot"
        >
          <DeskStrip :quick="quickActions" @create="quickCreate" :desk="desk" :menus="visibleNav" @go="go" @studio="showStudio"/>
        </ScopedDesk>
        <MasterDesk v-else-if="page==='mdm' && visibleNav.some(n=>n.k===page)" :shortcut="shortcut" :key="session.user+(shortcut?.message||'')" :offline="offline" />
        <AutomationDesk v-else-if="page==='automation' && session.roleKey==='admin'" ref="AutomationEditor" :offline="offline" :shortcut="shortcut" :key="session.user+(shortcut?.message||'')" @go="go" />
        <ExtensionStudio :shortcut="shortcut" ref="extensionEditor" v-else-if="page === 'extensions' && visibleNav.some(n=>n.k===page)" :key="session.user+(shortcut?.message||'')" :onsite="onsite" :offline="offline" :admin="session.roleKey === 'admin'" />
        <Security
          v-else-if="page === 'security' && session.roleKey === 'admin'"
          :session="workSession"
          :lines="rows('lines')"
          :offline="offline"
          @reload="reload"
          @toast="toast"
          @legacy="
            adminTab = 'people';
            go('config');
          "
        />
        <p v-else-if="page === 'security'">仅管理员可查看系统管理。</p>
        <Dashboard
          v-else-if="page === 'home'"
          :widgets="desk.layout?.widgets"
          :can-manage="canManage"
          :can-transfer="canTransfer"
          :today="s.productionDay || s.today"
          :rows="orders"
          :alerts="alerts"
          :alert-count="s.warnings?.total"
          :summary="s.orderSummary || []"
          :lines="rows('lines')" :pending="visibleNav.some(n=>n.k==='workflow')&&!offline?inbox.workflows||0:0"
          :late="inbox.overdue || 0"
          :paged="s.paged?.orders"
          :checks="s.batchPage?.pending ?? rows('batches').filter((b) => b.state === '待放行').length"
          @go="go"
          @order="viewOrder"
        >
          <DeskStrip :quick="quickActions" @create="quickCreate" :desk="desk" :menus="visibleNav" @go="go" @studio="showStudio"/>
        </Dashboard>
        <TransferCenter
          v-else-if="page === 'transfers' && (managed || canTransfer)"
          :key="session.user + (shortcut?.message || '')"
          :focus="shortcut?.message && shortcut.scan"
          :today="s.today"
          :session="workSession"
          :can-import="managed ? allowed('importTask') : canImport"
          :offline="offline"
          @back="go('home')"
        />
        <Planning
          v-else-if="page === 'planning' && (managed || canTransfer)"
          :key="session.login"
          :role="session.roleKey"
          :allowed="managed ? allowed : undefined"
          :buy="purchaseWrite"
          :focus-needs="focusNeeds"
          @started="focusNeeds = false"
          @buy="
            purchaseProposal = $event;
            go('purchase');
          "
          :lines="rows('lines')"
          :device="device"
          :offline="offline"
          @reload="reload"
          @back="go('orders')"
          @toast="toast"
        />
        <Management
          v-else-if="page === 'management' && (managed || canManage)"
          :today="s.productionDay || s.today"
          :offline="offline"
          @back="go('home')"
        />
        <BusinessImport
          v-else-if="
            page === 'business' &&
            (managed ? allowed('businessImport') : canImport)
          "
          :today="s.today"
          :offline="offline"
          :device="device"
          @back="go('base')"
          @large="go('transfers')"
          @reload="reload"
        />
        <ScannerTrial
          v-else-if="
            page === 'scanner' && (managed ? allowed('scannerStart') : canScan)
          "
          :key="paired?.revision + '-' + paired?.line + '-' + paired?.device"
          :paired="paired"
          :offline="offline"
          :last="
            rows('scanners').find(
              (t) => t.line === paired?.line && t.device === paired?.device,
            )
          "
          @back="go('feed')"
          @reload="reload"
        />
        <p
          class="warning"
          v-else-if="
            [
              'planning',
              'management',
              'business',
              'scanner',
              'transfers',
            ].includes(page)
          "
        >
          当前入口或岗位无访问权限
        </p>
        <RecallDesk
          v-else-if="page === 'recalls'"
          :session="workSession"
          :device="device"
          :batches="rows('batches')"
          :shipments="rows('shipments')"
          :paged="s.paged?.shipments"
          :offline="offline"
          :clock="s.now"
          :initial="query"
          @lookup="lookup"
          @back="go('qc')"
          @reload="reload"
          @toast="toast"
        />
        <Incidents
          v-else-if="page === 'incidents'"
          :key="session.user"
          :session="workSession"
          :device="device"
          :clock="s.now"
          :offline="offline"
          @go="openAlert"
        />
        <Wallboard v-else-if="page==='screen'||page==='command'" :key="session.user+'-'+page"
          :factory="session.factoryName" :demo="session.demo" :clock="s.now" :offline="offline"
          :warnings="page==='screen'?s.warnings:undefined" :can-handle="lineVisible && onsite" :can-andon="hasMenu('andon')" @andon="line=>go('andon',{line})"
          :exit-only="managed && !visibleNav.some(n=>!['screen','command'].includes(n.k))"
          @handle="(id:number,line:number)=>lineDesk?.show(id,line)" @logout="logout"
          @exit="go(managed ? visibleNav.find(n=>!['screen','command'].includes(n.k))?.k || 'home' : 'home')"
          @retry="reload" />
        <Production
          v-else-if="['daily', 'shifts'].includes(page)"
          :key="page"
          :mode="page"
          :state="s"
          :session="workSession"
          :device="device"
          :paired="paired"
          :onsite="onsite"
          :offline="offline"
          :orders="orders"
          :lots="lots"
          @go="go"
          @reload="reload"
          @toast="toast"
        />
        <template v-else>
          <div class="heading">
            <div>
              <h1>{{ current.name }}</h1>
              <p>
                {{ session.demo ? '演示数据 · ' : '' }}{{ session.factoryName || '禾谷食品一厂' }} /
                {{ device }}
              </p>
            </div>
            <div class="tools">
              <button
                v-if="
                  canTransfer &&
                  [
                    'base',
                    'orders',
                    'stock',
                    'logs',
                    'ship',
                    'reports',
                    'qc',
                  ].includes(page)
                "
                class="btn"
                @click="go('transfers')"
              >
                任务中心
              </button>
              <button
                v-if="canTransfer && page === 'orders'"
                class="btn"
                @click="go('planning')"
              >
                <Factory :size="16" />生产计划
              </button>
              <button
                v-if="canImport && ['base', 'stock', 'orders'].includes(page)"
                class="btn"
                @click="go('business')"
              >
                业务导入
              </button>
              <button
                v-if="canScan && page === 'feed'"
                class="btn"
                @click="go('scanner')"
              >
                扫码联调
              </button>
              <button
                v-if="canScan && page === 'feed'"
                class="btn"
                :aria-pressed="largeScan"
                @click="toggleLarge"
              >
                {{ largeScan ? '标准字号' : '大字模式' }}
              </button>
              <button
                v-if="
                  hasMenu('recalls') && ['qc', 'ship', 'trace'].includes(page)
                "
                class="btn"
                @click="go('recalls')"
              >
                成品召回
              </button>
              <button
                v-if="['trace', 'orders', 'reports'].includes(page)"
                class="btn"
                @click="exportCsv"
              >
                <Download :size="16" />导出 Excel{{ page==='reports' && s.batchPage ? '（当前页及常驻批次）' : '' }}
              </button>
              <template v-if="page === 'base'"
                ><button
                  v-if="allowed('partner')"
                  class="btn"
                  @click="open('partner')"
                >
                  新增客商</button
                ><button class="btn" @click="example">下载模板</button
                ><label v-if="allowed('import')" class="btn"
                  >导入 Excel<input
                    hidden
                    type="file"
                    accept=".xlsx"
                    @change="upload" /></label
              ></template>
              <button
                class="btn"
                v-if="page === 'base' && allowed('product')"
                @click="open('product')"
              >
                新建配方
              </button>
              <button
                class="primary"
                v-if="tabTitle[page] && allowed(tabTitle[page])"
                @click="open(tabTitle[page])"
              >
                <Plus :size="17" />{{ actions[tabTitle[page]] }}
              </button>
            </div>
          </div>
          <section
            v-if="['feed', 'reports'].includes(page)"
            class="card padded"
            :class="{ 'large-scan': page === 'feed' && largeScan }"
          >
            <div class="spread">
              <h2>当前批次</h2>
              <button class="link" @click="go('orders')">
                查看工单 <ChevronRight :size="14" />
              </button>
            </div>
            <select
              v-model="selected"
              :disabled="busy"
              class="wide"
              aria-label="选择批次"
            >
              <option v-if="!running.length" value="">请先开工</option>
              <option v-for="b in linesForSelect" :value="b.code">
                {{ b.title }}
              </option>
            </select>
            <template v-if="active"
              ><div class="tags">
                <span>{{ active.wo }} · V{{ active.version }}</span
                ><span>已报 {{ fmt(active.qty) }} 箱</span>
                <span v-if="active.rules.wipMaterial"
                  >半成品 · {{ material(active.rules.wipMaterial) }} ·
                  {{ active.rules.unitsPerCase
                  }}{{ active.rules.outputUnit }}/箱</span
                ><span v-for="m in active.bom">{{ material(m) }}</span>
              </div>
              <div class="warning fail" v-if="deviceFault">
                设备 {{ device }} 已停用 · {{ deviceFault.reason }} ·
                请联系主管核账或交接
              </div>
              <div class="warning fail" v-if="qualityWarning">
                {{ qualityWarning
                }}<button class="btn" @click="go('qc')">前往质检</button>
              </div>
              <div class="warning" v-if="reminder">{{ reminder }}</div>
              <div
                class="warning fail"
                v-if="
                  alloc.some((a) => lot(a.lot)?.frozen || lot(a.lot)?.upstream)
                "
              >
                已冻结，立即停用
                {{
                  alloc
                    .filter((a) => lot(a.lot)?.frozen || lot(a.lot)?.upstream)
                    .map((a) => a.lot)
                    .join('、')
                }}
              </div>
              <p v-if="page === 'feed' && wrongLine" class="warning fail">
                本机已绑定 {{ paired?.line }} 号线，请选择对应产线批次。
              </p>
              <FeedPanel v-if="onsite && page === 'feed'" :controller="feedController" :batch="selected"
                :camera-key="selected + device + session.user" :device="device"
                :busy="busy" :wrong-line="wrongLine" :device-fault="!!deviceFault"
                :quality-warning="qualityWarning" :offline="offline" :can-scan="canScan"
                :pending-count="queue.length" :my-grants="myGrants" :stopped="stopped"
                @report="go('reports')" />
              <div v-if="onsite && page === 'reports'" class="tools">
                <button
                  class="primary"
                  :disabled="!!qualityWarning || !!deviceFault"
                  @click="open('report', { qty: '' })"
                >
                  新增报工</button
                ><button class="btn" @click="open('split')">分批 / 换版</button
                ><button class="btn" @click="open('close')">完工结批</button>
              </div>
            </template>
          </section>
          <div
            class="search"
            v-if="!['feed', 'reports', 'trace'].includes(page) && !(page==='config' && ['launch','industry','measure'].includes(adminTab))"
          >
            <Search :size="17" /><input
              v-model.trim="query"
              placeholder="按编号、名称或状态筛选"
            /><button v-if="query" class="plain" @click="query = ''">
              清除
            </button>
          </div>
          <Pager
            v-if="usePages"
            :kind="listKind"
            :query="query"
            :revision="s[listKind]"
            :offline="offline"
            @data="listPage = $event"
          />
          <Corrections
            v-if="page === 'reports' && active && canReconcile"
            :key="active.code"
            :batch="active"
            :offline="offline"
            :device="device"
            :cursor="s.cursor"
            @updated="reload"
          />
          <BatchUsage
            v-if="page === 'reports' && currentMetrics"
            :total="currentMetrics"
            :usage="rows('usage')"
          />
          <section v-if="page === 'print'" class="card padded">
            <h2>外箱进度</h2>
            <div
              class="tracerow spread"
              v-for="b in show('batches').filter((x) => x.qty > x.labeled)"
            >
              <span
                >{{ b.code }} {{ b.recall ? ' · 已停用' : '' }} · 已装
                {{ b.packed }} / {{ b.qty }} 箱 · 待补贴
                {{ b.packed - b.labeled }} 箱</span
              ><button
                v-if="allowed('pack') && !b.recall && b.qty > b.packed"
                class="link"
                @click="open('pack', { batch: b.code, qty: b.qty - b.packed })"
              >
                装箱
              </button>
            </div>
          </section>
          <section v-if="page === 'trace'" class="card padded">
            <h2>双向批次查询</h2>
            <form class="row trace" @submit.prevent="lookup(codeSearch)">
              <Search :size="19" /><input
                v-model="codeSearch"
                placeholder="输入物料批号、成品批号、工单号或出货单号"
                required
              /><button class="primary">查询</button>
            </form>
            <div v-if="trace">
              <div class="tags">
                <span>来源物料 {{ trace.lots?.length || 0 }} 批</span
                ><span>关联生产批次 {{ trace.batches?.length || 0 }} 批</span
                ><span>出货 {{ trace.shipments?.length || 0 }} 笔</span>
              </div>
              <p v-if="!trace.lots && !trace.batches">未找到匹配的批次或工单</p>
              <div class="tracerow" v-for="l in trace.lots">
                <button class="link" @click="lookup(l.code)">
                  {{ l.code }}
                </button>
                {{ material(l.material) }} · {{ l.supplier }} · 有效期至
                {{ l.expires }}
              </div>
              <template v-if="trace.supplierLinks?.length">
                <h3>供应商退换货</h3>
                <div
                  class="tracerow"
                  v-for="r in trace.supplierLinks"
                  :key="r.id"
                >
                  {{ r.slip }} ·
                  {{ r.replacement ? '换货到货' : r.mode + '出库' }}
                  {{ fmt(r.qty) }} · 原批号
                  <button class="link" @click="lookup(r.lot)">
                    {{ r.lot }}
                  </button>
                  <template v-if="r.replacement">
                    · 送货单 {{ r.delivery }} · 新批号
                    <button class="link" @click="lookup(r.replacement)">
                      {{ r.replacement }}
                    </button>
                  </template>
                </div>
              </template>
              <ProcessTrace
                v-if="trace.processes?.length"
                :steps="trace.processes"
                :totals="trace.totals || []"
                @lookup="lookup"
              />
              <div class="tracerow" v-for="b in trace.batches">
                <button class="btn" v-if="hasMenu('ebr')" @click="go('ebr',{batch:b.code})">电子批记录</button>
                <button class="link" @click="lookup(b.code)">
                  {{ b.code }}
                </button>
                {{ b.line }} 号线 · {{ product(b.product) }} · {{ b.wo }} · V{{
                  b.version
                }}
                · {{ b.qty }} 箱 · {{ b.state }} · 已发 {{ b.shipped }} 箱
                <span v-if="b.rules.plmVersion" class="pill info">配方 V{{b.rules.plmVersion}} · 包装 {{b.rules.packRevision}} · 过敏原 {{b.rules.allergens?.join('、') || '未申报已知项'}}</span>
                <button
                  v-if="b.state !== '生产中' && !b.rules.wipMaterial"
                  class="link"
                  @click="openAlert('recalls', b.code)"
                >
                  隔离与召回
                </button>
                <small
                  v-for="r in (trace.recalls || []).filter(
                    (x: Row) => x.batch === b.code,
                  )"
                  class="dangertext"
                  >{{ r.status }} · {{ r.reason }}</small
                >
                <InspectionHistory
                  :checks="
                    (trace.checks || []).filter((c: Row) => c.batch === b.code)
                  "
                />
              </div>
              <BatchUsage
                v-for="t in trace.totals"
                :key="t.batch"
                :total="t"
                :usage="trace.usage || []"
              />
              <div class="tracerow" v-for="h in trace.shipments">
                <button class="link" @click="open('slip', { shipment: h })">
                  {{ h.slip }}
                </button>
                · {{ h.customer }} · {{ h.batch }} · {{ h.qty }} 箱 ·
                {{ date(h.at) }}
              </div>
            </div>
          </section>
          <InventoryTools
            v-if="page === 'config' && managed && allowed('policy')"
            :page="page"
            :s="s"
            :device="device"
            :offline="offline"
            :allowed="allowed"
            :menu="hasMenu"
            @reload="reload"
          />
          <AdminBoard
            @go="openAlert"
            v-if="page === 'config'"
            v-model="adminTab"
            :shortcut="shortcut"
            :s="s"
            :session="workSession"
            :offline="offline"
            :device="device"
            :query="query"
            @reload="reload"
          />
          <section
            v-if="
              page === 'config' && adminTab === 'lines' && session.simulation
            "
            class="card padded"
          >
            <div class="spread tracerow">
              <div>
                <h2>演示主管权限</h2>
                <p>
                  应急核账、故障停用与恢复、设备交接、库存和报工纠正、盘点复核 ·
                  {{ s.supervisor ? '已授权' : '未授权' }}
                </p>
              </div>
              <button
                v-if="session.roleKey === 'admin'"
                class="btn"
                :disabled="offline"
                @click="open('supervisor', { value: !s.supervisor })"
              >
                {{ s.supervisor ? '撤销授权' : '授予权限' }}
              </button>
            </div>
          </section>
          <AuditBoard
            v-if="page === 'logs'"
            :query="query"
            :offline="offline"
            :recent="rows('events')"
          />
          <StockBoard :key="shortcut?.message"
            v-else-if="page === 'stock'"
            :batches="rows('batches')"
            :lots="stockLots"
            :paged="s.paged"
            :revision="s.lots"
            @transfer="go('transfers')"
            :policy="s.policy"
            :device="device"
            @reload="reload"
            @toast="toast"
            :counts="rows('counts')"
            :query="query"
            :can-review="canReconcile"
            :user="onsite ? session.roleKey : 'viewer'"
            :offline="offline"
            :running="running"
            @lookup="lookup"
            @action="open"
            @preview="stockLabel"
          />
          <QualityBoard
            v-else-if="page === 'qc'"
            :batches="qcBatches"
            :checks="rows('checks')"
            :user="onsite ? session.roleKey : 'viewer'"
            :clock="clock"
            :offline="offline"
            @action="open"
            @lookup="lookup"
          />
          <section
            v-else-if="
              (page !== 'trace' || trace) &&
              (page !== 'config' || adminTab === 'lines')
            "
            class="card tablecard"
          >
            <div class="cardhead spread">
              <h2>
                {{
                  ['feed', 'reports'].includes(page)
                    ? '线边物料'
                    : page === 'base'
                      ? '物料档案'
                      : page === 'trace'
                        ? '追溯流水'
                        : page === 'print'
                          ? '打印任务'
                          : current.name
                }}
              </h2>
              <button v-if="page === 'feed'" class="link" @click="go('stock')">
                仓库发料 <ArrowRight :size="15" />
              </button>
            </div>
            <div class="scroll">
              <table>
                <template v-if="page === 'orders'"
                  ><thead>
                    <tr>
                      <th>工单编号</th>
                      <th>计划日</th>
                      <th>产线</th>
                      <th>产品</th>
                      <th>已报 / 计划</th>
                      <th>状态</th>
                      <th>操作</th>
                    </tr>
                  </thead>
                  <tbody>
                    <tr v-for="o in usePages ? listPage : filtered(orders)">
                      <td>
                        <button class="link" @click="lookup(o.code)">
                          {{ o.code }}
                        </button>
                      </td>
                      <td>{{ o.day }}</td>
                      <td>{{ o.line }} 号线</td>
                      <td>{{ o.name }}</td>
                      <td>{{ fmt(o.done) }} / {{ fmt(o.plan) }}</td>
                      <td>
                        <span
                          class="pill"
                          :class="{ warn: o.state === '待开工' }"
                          >{{ o.state }}</span
                        >
                      </td>
                      <td>
                        <button
                          v-if="onsite && o.state === '待开工'"
                          class="link"
                          @click="open('start', { wo: o.code })"
                        >
                          确认开工
                        </button>
                        <div
                          class="tools"
                          v-else-if="onsite && o.state === '生产中'"
                        >
                          <button class="link" @click="viewOrder(o)">
                            投料</button
                          ><button
                            class="link"
                            @click="
                              selected = o.batch;
                              go('reports');
                            "
                          >
                            报工
                          </button>
                        </div>
                        <button v-else class="link" @click="lookup(o.code)">
                          追溯
                        </button>
                      </td>
                    </tr>
                  </tbody></template
                >
                <template v-if="['feed', 'reports'].includes(page)"
                  ><thead>
                    <tr>
                      <th>批号</th>
                      <th>物料名称</th>
                      <th>设备</th>
                      <th>可用</th>
                      <th>离线预留</th>
                      <th>操作</th>
                    </tr>
                  </thead>
                  <tbody>
                    <tr v-for="a in alloc">
                      <td>{{ a.lot }}</td>
                      <td>{{ material(lot(a.lot)?.material) }}</td>
                      <td>{{ a.device }}</td>
                      <td>{{ fmt(a.qty - a.reserved) }}</td>
                      <td>{{ a.reserved }}</td>
                      <td>
                        <div v-if="onsite" class="tools">
                          <template v-if="page === 'feed'"
                            ><button
                              class="link"
                              @click="
                                barcode = a.lot;
                                scan?.focus();
                              "
                            >
                              填入批号</button
                            ><button
                              class="link"
                              v-if="a.device === device && !deviceFault"
                              @click="open('reserve', { lot: a.lot })"
                            >
                              离线预留
                            </button></template
                          >
                          <template v-else
                            ><button
                              class="link"
                              @click="
                                open('return', {
                                  target: a.device,
                                  lot: a.lot,
                                  qty: a.qty - a.reserved,
                                })
                              "
                            >
                              退料</button
                            ><button
                              class="link"
                              v-if="canReconcile"
                              @click="
                                open('correct', {
                                  target: a.device,
                                  lot: a.lot,
                                })
                              "
                            >
                              补扣</button
                            ><button
                              class="link"
                              v-if="canReconcile"
                              @click="
                                open('handover', {
                                  target: a.device,
                                  lot: a.lot,
                                  qty: a.qty,
                                })
                              "
                            >
                              交接
                            </button></template
                          >
                        </div>
                      </td>
                    </tr>
                    <tr v-if="!alloc.length">
                      <td colspan="6" class="empty">当前批次暂无剩余物料</td>
                    </tr>
                  </tbody></template
                >
                <template v-if="page === 'ship'"
                  ><thead>
                    <tr>
                      <th>成品批号</th>
                      <th>工单 / 版本</th>
                      <th>已贴 / 已报</th>
                      <th>已发箱数</th>
                      <th>状态</th>
                      <th>操作</th>
                    </tr>
                  </thead>
                  <tbody>
                    <tr
                      v-for="b in show('batches').filter(
                        (x) => !x.rules.wipMaterial,
                      )"
                    >
                      <td>
                        <button class="link" @click="lookup(b.code)">
                          {{ b.code }}
                        </button>
                      </td>
                      <td>{{ b.wo }} / V{{ b.version }}</td>
                      <td>{{ b.labeled }} / {{ b.qty }}</td>
                      <td>{{ b.shipped }}</td>
                      <td>
                        <span :class="['pill', b.recall ? 'danger' : '']">{{
                          b.recall || b.state
                        }}</span>
                      </td>
                      <td>
                        <div v-if="onsite" class="tools">
                          <template v-if="page === 'ship'"
                            ><button
                              class="link"
                              v-if="b.state === '已结批' && !b.recall"
                              @click="open('stock', { batch: b.code })"
                            >
                              入库</button
                            ><button
                              class="link"
                              @click="open('ship', { batch: b.code })"
                              :disabled="b.state !== '已放行' || !!b.recall"
                            >
                              发货
                            </button></template
                          >
                        </div>
                      </td>
                    </tr>
                  </tbody></template
                >
                <template v-if="page === 'print'"
                  ><thead>
                    <tr>
                      <th>时间</th>
                      <th>成品批号</th>
                      <th>打印机</th>
                      <th>核实 / 申请</th>
                      <th>状态</th>
                      <th>操作</th>
                    </tr>
                  </thead>
                  <tbody>
                    <tr v-for="j in show('jobs')">
                      <td>{{ date(j.at) }}</td>
                      <td>
                        {{ j.batch
                        }}<small
                          class="dangertext"
                          v-if="batch(j.batch)?.recall"
                          >召回停印</small
                        >
                      </td>
                      <td>
                        {{ j.printer }} <small v-if="j.origin">补打</small>
                      </td>
                      <td>{{ j.actual }} / {{ j.qty }}</td>
                      <td>
                        {{ j.state
                        }}<small v-if="j.dispatch_note">{{
                          j.dispatch_note
                        }}</small>
                      </td>
                      <td>
                        <div
                          class="tools"
                          v-if="
                            onsite &&
                            (managed ||
                              [
                                'admin',
                                'operator',
                                'leader',
                                'worker',
                              ].includes(session.roleKey))
                          "
                        >
                          <button
                            v-if="
                              !batch(j.batch)?.recall &&
                              allowed('printcheck') &&
                              j.state === '待打印' &&
                              rows('printers').some(
                                (p) => p.name === j.printer && p.available,
                              )
                            "
                            :disabled="offline"
                            class="link"
                            @click="
                              preview(
                                j.batch,
                                product(batch(j.batch)?.product),
                                j,
                              )
                            "
                          >
                            预览打印</button
                          ><button
                            v-if="
                              allowed('printed') &&
                              ['待打印', '待核实', '待核对'].includes(j.state)
                            "
                            :disabled="offline"
                            class="link"
                            @click="
                              open('printed', {
                                batch: j.batch,
                                job: j.id,
                                revision: j.revision,
                                qty: j.state === '待打印' ? j.qty : '',
                                jobState: j.state,
                                requested: j.qty,
                              })
                            "
                          >
                            核实张数</button
                          ><button
                            v-if="
                              !batch(j.batch)?.recall &&
                              allowed('reroute') &&
                              ['待打印', '待恢复'].includes(j.state)
                            "
                            class="link"
                            :disabled="offline"
                            @click="
                              open('reroute', {
                                batch: j.batch,
                                job: j.id,
                                revision: j.revision,
                              })
                            "
                          >
                            改派打印</button
                          ><button
                            v-else-if="
                              !batch(j.batch)?.recall &&
                              allowed('label') &&
                              j.state === '已核对' &&
                              j.actual > 0
                            "
                            class="link"
                            @click="
                              open('label', { batch: j.batch, qty: j.actual })
                            "
                          >
                            贴标确认
                          </button>
                        </div>
                      </td>
                    </tr>
                    <tr v-if="!show('jobs').length">
                      <td class="empty" colspan="6">
                        暂无任务，点击右上角申请打印
                      </td>
                    </tr>
                  </tbody></template
                >
                <template v-if="page === 'base'"
                  ><thead>
                    <tr>
                      <th>编码</th>
                      <th>物料</th>
                      <th>分类</th>
                      <th>单位</th>
                      <th>保质期</th>
                      <th
                        v-if="
                          managed
                            ? allowed('weight')
                            : session.roleKey === 'admin'
                        "
                      >
                        净重维护
                      </th>
                    </tr>
                  </thead>
                  <tbody>
                    <tr v-for="m in show('materials')">
                      <td>{{ m.code }} <button v-if="visibleNav.some(n=>n.k==='mdm')" class="link" @click="go('mdm',{kind:'物料',local:m.code})">主数据</button></td>
                      <td>{{ m.name }}</td>
                      <td>{{ m.kind }}</td>
                      <td>
                        {{ m.unit }}{{ m.kg ? ' · ' + m.kg + ' kg' : '' }}
                      </td>
                      <td>{{ m.days }} 天</td>
                      <td
                        v-if="
                          managed
                            ? allowed('weight')
                            : session.roleKey === 'admin'
                        "
                      >
                        <button
                          type="button"
                          class="link"
                          v-if="
                            m.kind !== '包材' && !(m.kind === '半成品' && m.kg)
                          "
                          @click="
                            open('weight', {
                              code: m.code,
                              name: m.name,
                              unit: m.unit,
                              previousKg: m.kg,
                            })
                          "
                        >
                          维护净重
                        </button>
                      </td>
                    </tr>
                  </tbody></template
                >
                <template v-if="page === 'trace'"
                  ><thead>
                    <tr>
                      <th>时间</th>
                      <th>操作</th>
                      <th>关联信息</th>
                      <th>数量</th>
                      <th>账号 / 设备</th>
                    </tr>
                  </thead>
                  <tbody>
                    <tr v-for="e in trace?.events">
                      <td>{{ date(e.at) }}</td>
                      <td>{{ actions[e.action] }}</td>
                      <td>{{ details(e) }}</td>
                      <td>{{ e.qty }}</td>
                      <td>
                        {{
                          e.full_name && e.full_name !== e.actor
                            ? e.full_name + ' (' + e.actor + ')'
                            : e.actor
                        }}
                        · {{ e.device }}
                      </td>
                    </tr>
                  </tbody></template
                >
                <template v-if="page === 'config'"
                  ><thead>
                    <tr>
                      <th>产线</th>
                      <th>报工方式</th>
                      <th>打印方式</th>
                      <th>默认打印机</th>
                      <th>离线模式</th>
                      <th>操作</th>
                    </tr>
                  </thead>
                  <tbody>
                    <tr v-for="l in show('lines')">
                      <td>{{ l.name }}</td>
                      <td>{{ l.config.report || '工位独立' }}</td>
                      <td>{{ l.config.printing || '按需打印' }}</td>
                      <td>{{ l.config.printer || '包装区 01' }}</td>
                      <td>{{ l.config.allocation || '预分配数量' }}</td>
                      <td>
                        <button
                          class="link"
                          v-if="
                            managed
                              ? allowed('configure')
                              : session.roleKey === 'admin'
                          "
                          :disabled="offline"
                          @click="
                            open('configure', { line: l.id, ...cfg(l.id) })
                          "
                        >
                          配置
                        </button>
                      </td>
                    </tr>
                  </tbody></template
                >
              </table>
            </div>
          </section>
          <Shipments
            v-if="page === 'ship'"
            :items="show('shipments')"
            :paged="s.paged?.shipments"
            @transfer="go('transfers')"
            @open="open"
            @lookup="lookup"
          />
          <ReportActions
            v-if="page === 'reports'"
            :selected="selected"
            :active="!!active"
            :onsite="onsite"
            :can-reconcile="canReconcile"
            :allocations="rows('allocations')"
            :all-grants="allGrants"
            :reports="rows('reports')"
            :material-name="code => material(lot(code)?.material)"
            @action="open"
          />
          <section
            v-if="page === 'feed' && myGrants.length"
            class="card padded"
          >
            <h2>本机离线授权</h2>
            <div class="spread tracerow" v-for="g in myGrants">
              <span
                >{{ g.a.lot }} · 剩余
                {{ remaining(g) }}
                {{ g.cutoff ? '· 授权已截止，停止投料' : '' }}
                · 至 {{ date(g.expires) }}
                <small v-if="g.receiptGap" class="dangertext">恢复账面比本机回执多 {{g.receiptGap}}，请核对实耗和补传记录。</small></span
              ><button
                class="link dangertext"
                v-if="!stopped.includes(g.id) && !g.blocked"
                @click="stopLot(g)"
              >
                现场停用</button
              ><strong v-else>待主管核账</strong
              ><button
                class="link"
                :disabled="g.blocked || stopped.includes(g.id)"
                @click="open('settle', { grant: g.id })"
              >
                交账并释放余量
              </button>
            </div>
          </section>
          <section v-if="page === 'base'" class="card padded">
            <h2>客商档案</h2>
            <div class="tags">
              <span v-for="p in show('partners')"
                >{{ p.kind }} · {{ p.name }} <button v-if="visibleNav.some(n=>n.k==='mdm')" class="link" @click="go('mdm',{kind:p.kind,local:p.name})">主数据</button></span
              >
            </div>
            <h2>产品配方</h2>
            <div class="tracerow" v-for="p in show('products')">
              <strong>{{ p.name }}</strong> · {{ p.code }}
              <button v-if="visibleNav.some(n=>n.k==='mdm')" class="link" @click="go('mdm',{kind:'产品',local:p.code})">主数据</button>
              <span v-if="p.rules.wipMaterial" class="pill info"
                >产出 {{ material(p.rules.wipMaterial) }} ·
                {{ p.rules.unitsPerCase }}{{ p.rules.outputUnit }}/箱</span
              >
              · 每箱 {{ p.rules.caseKg ?? '—' }} kg
              <span v-if="p.rules.plmVersion" class="pill info">配方 V{{p.rules.plmVersion}} · 包装 {{p.rules.packRevision}} {{p.rules.plmStopped?'已停用':''}}</span>
              <button
                v-if="
                  (managed
                    ? allowed('caseWeight')
                    : session.roleKey === 'admin') && !p.rules.wipMaterial && !p.rules.plmVersion
                "
                class="link"
                @click="
                  open('caseWeight', {
                    code: p.code,
                    name: p.name,
                    unit: '箱',
                    previousKg: p.rules.caseKg,
                  })
                "
              >
                维护每箱净重
              </button>
              <div class="tags">
                <span v-for="m in p.bom"
                  >{{ m }} · {{ material(m) }} ·
                  {{ p.rules.rates?.[m] ?? '—' }}
                  {{ rows('materials').find((x) => x.code === m)?.unit }} /
                  箱</span
                >
              </div>
            </div>
          </section>
        </template>
      </div>
    </main>
    <div class="overlay" v-if="modal" @click.self="modal = ''">
      <form class="dialog card" ref="formDialog" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="operation-title"
          @keydown.esc.prevent="!busy && (modal='')" @keydown.tab="trapForm" @submit.prevent="submit">
        <div class="spread">
          <h2 id="operation-title">
            {{ actions[modal] || '标签预览'
            }}{{ modal === 'configure' ? ' · ' + f.line + ' 号线' : '' }}
          </h2>
          <button type="button" class="plain" aria-label="关闭表单" @click="modal = ''">
            <X :size="20" />
          </button>
        </div>
        <template v-if="modal === 'slip'">
          <div class="sticker waybill">
            <h2>{{ session.factoryName || '禾谷食品一厂' }} · 成品出货单</h2>
            <p>{{ f.shipment.slip }}</p>
            <div>
              客户 <b>{{ f.shipment.customer }}</b>
            </div>
            <div>
              成品 <b>{{ f.shipment.product_name }}</b>
            </div>
            <div>
              成品批号 <b>{{ f.shipment.batch }}</b>
            </div>
            <div>
              工单 <b>{{ f.shipment.wo }} / V{{ f.shipment.version }}</b>
            </div>
            <div>
              数量 <b>{{ fmt(f.shipment.qty) }} 箱</b>
            </div>
            <div>
              出货时间
              <b>{{
                new Date(f.shipment.at).toLocaleString('zh-CN', {
                  timeZone: 'Asia/Shanghai',
                  hour12: false,
                })
              }}</b>
            </div>
            <div>
              经手人 <b>{{ f.shipment.actor }}</b>
            </div>
            <p>收货人签字 __________________</p>
            <small v-if="session.demo">本机演示 · 非正式凭证</small>
          </div>
          <button v-if="onsite" type="button" class="primary" @click="printNow">
            打印出货单
          </button>
        </template>
        <template v-else-if="modal === 'preview'"
          ><div class="sticker">
            <img :src="qr" />
            <div>
              <h2>{{ f.name }}</h2>
              <p>{{ f.code }}</p>
              <small v-if="f.stockLabel"
                >自制半成品 · {{ f.stockLabel.material }}<br />来源
                {{ f.stockLabel.wip_batch }}<br />生产 {{ f.stockLabel.made }} ·
                到期 {{ f.stockLabel.expires }}</small
              >
            </div>
          </div>
          <p>
            {{
              f.job ? '请选择「' + f.job.printer + '」。' : ''
            }}请在打印对话框设置份数 {{ f.job?.qty || 1 }}，实际出标后核实张数。
          </p>
          <p class="dangertext" v-if="errForm">{{ errForm }}</p>
          <button
            type="button"
            class="primary"
            :disabled="busy || offline"
            @click="printNow"
          >
            打印标签
          </button></template
        >
        <template v-else
          ><p v-if="modal === 'import'">
            共 {{ f.items.length }} 条，首条为
            {{ f.items[0].name }}。仅新增，任一行有误会取消整个导入。
          </p>
          <div v-if="f.context" class="warning">
            {{ f.kind === '主料' ? '原异常' : f.kind }} · {{ f.context }}
          </div>
          <div v-if="modal === 'printed'">
            <p class="warning">
              申请
              {{ f.requested }}
              张。请清点可用实物，先取消原队列未出标部分。{{
                batch(f.batch)?.recall
                  ? '本批已隔离，核实后不补打。'
                  : '确认后将按缺额生成补打任务。'
              }}
            </p>
            <input
              v-model="f.note"
              maxlength="200"
              placeholder="核实说明（零出标、自动打印缺额或结果未知时必填）"
              :required="
                f.jobState === '待核实' ||
                Number(f.qty) === 0 ||
                (f.jobState === '待核对' && Number(f.qty) < f.requested)
              "
            />
          </div>
          <p v-if="modal === 'reroute'" class="warning">
            请确认原机未出标且已取消打印。若已部分出标，请返回核实实际张数，系统会另建剩余任务。
          </p>
          <p v-if="modal === 'supervisor'">
            {{
              f.value ? '授予' : '撤销'
            }}生产主管的核账、交接、补扣与盘点复核权限，提交后立即生效。
          </p>
          <div v-if="modal==='freeze' && f.value">
            <p class="warning">涉及在产或离线授权时自动下发停投指令，请同时电话或现场通知。</p>
            <label><input type="checkbox" v-model="f.emergency" />无在产任务也发起紧急冻结，须双人解冻</label>
            <label>签收时限（分钟）<input type="number" v-model.number="f.signMinutes" min="1" max="30" placeholder="默认 5 分钟" /></label>
          </div>
          <p v-if="modal === 'reconcile'" class="warning">
            请先确保原机已停用，核对未上传记录与现场余量，提交后原授权立即失效。
          </p>
          <p>
            {{
              [
                f.wo,
                f.batch,
                f.lot,
                modal === 'freeze' && f.value === false ? '解除冻结' : '',
              ]
                .filter(Boolean)
                .join(' · ')
            }}
          </p>
          <p v-if="modal === 'weight' || modal === 'caseWeight'">
            {{ f.code }} · {{ f.name }} · 原净重 {{ f.previousKg ?? '未知' }} kg
            / {{ f.unit }}。请填写修改原因，仅对新开的成品批次生效。
          </p>
          <p v-if="modal === 'count'">
            仓内账面 {{ f.book }}
            {{ f.unit }}。数量不符时须填写原因，待复核后才调整库存。
          </p>
          <p v-if="modal === 'review'" class="warning">
            账面 {{ f.book }} · 实盘 {{ f.counted }} · 差异
            {{ fmt(f.counted - f.book) }}。{{
              f.stale ? '已发生其他变动，请驳回重盘。' : '通过后同步调整库存。'
            }}
          </p>
          <p v-if="modal === 'move'">
            从{{ f.previous }}转出全部在库数量 {{ f.book }}
            {{ f.unit }}，线边领用数量保持不变。
          </p>
          <p v-if="modal === 'product' && f.wipMaterial">
            自制半成品按箱报工，按包装数入库。每箱净重由物料单位净重乘包装数计算，请先在物料档案中维护净重。
          </p>
          <p v-if="modal === 'stageWip'">
            {{
              f.description
            }}。系统从开工日计算效期，入库后冻结待检。请从库存行打印物料标签。
          </p>
          <p v-if="modal === 'releaseWip'">
            核实清场、巡检、终检及实物标签后放行。留样按份登记，不从合格包装数中扣减。
          </p>
          <p v-if="modal === 'report'">
            仅录入本次新增量。重量未填表示未知，确认无损耗请填 0。
          </p>
          <p
            v-if="modal === 'issue' && firstLot && firstLot.code !== f.lot"
            class="warning"
          >
            优先使用 {{ firstLot.code }}，有效期至
            {{ firstLot.expires }}。请核对现场批号。
            <input
              v-model="f.overrideReason"
              maxlength="200"
              :required="s.policy?.mandatory"
              :placeholder="
                s.policy?.mandatory ? '偏离原因（必填）' : '偏离原因（选填）'
              "
            />
          </p>
          <p v-if="modal === 'receive'">
            此处为无单收货，不会核销采购单。已有采购单请在「采购管理」按单入库。自动分库时包材进入包材库，其余默认原料库。冷藏物料请手动选择冷库。
          </p>
          <datalist id="partner-list">
            <option
              v-for="p in rows('partners').filter(
                (p) => p.kind === (modal === 'ship' ? '客户' : '供应商'),
              )"
              :value="p.name"
            />
          </datalist>
          <label
            v-for="k in visibleFields"
            :key="k === 'photo' ? f.kind + 'photo' : k"
            v-show="
              !(modal === 'split' && k === 'product' && f.mode === '同版分批')
            "
            >{{ fieldLabel(k) }}
            <select
              v-if="options[k]"
              v-model="f[k]"
              :required="k !== 'wipMaterial'"
            >
              <option
                v-for="v in options[k]"
                :value="Array.isArray(v) ? v[0] : v"
              >
                {{ Array.isArray(v) ? v[1] : v }}
              </option>
            </select>
            <input
              v-else-if="k === 'photo'"
              type="file"
              accept="image/*"
              capture="environment"
              @change="photo"
            />
            <input
              v-else
              v-model="f[k]"
              :name="k"
              :list="
                k === 'customer' || k === 'supplier'
                  ? 'partner-list'
                  : undefined
              "
              :type="
                k === 'made'
                  ? 'date'
                  : [
                        'qty',
                        'weight',
                        'grams',
                        'kg',
                        'caseKg',
                        'unitsPerCase',
                        'scrap',
                        'loose',
                        'days',
                        'limit',
                        'interval',
                        'minutes',
                      ].includes(k)
                    ? 'number'
                    : 'text'
              "
              :min="
                ['kg', 'caseKg', 'weight'].includes(k)
                  ? 0.000001
                  : ['scrap', 'loose'].includes(k) ||
                      ['count', 'reconcile', 'printed'].includes(modal)
                    ? 0
                    : 0.001
              "
              step="any"
              :readonly="k === 'lot' && modal === 'issue'"
              :required="
                modal === 'releaseWip' ||
                ![
                  'lot',
                  'sale',
                  'exchange',
                  'note',
                  'rates',
                  'kg',
                  'caseKg',
                  'scrap',
                  'loose',
                ].includes(k)
              "
              maxlength="200"
            />
          </label>
          <p v-if="inspection">
            {{
              f.kind === '巡检'
                ? '三项均合格才算通过，任一异常请填写原因。'
                : '清场与首袋喷码须拍照，异常请填写原因。'
            }}
          </p>
          <p v-if="errForm" class="warning fail" role="alert">{{ errForm }}</p>
          <div class="tools end">
            <button type="button" class="btn" @click="modal = ''">取消</button
            ><button
              class="primary"
              :disabled="
                busy || loadingPhoto || (offline && modal !== 'report')
              "
            >
              {{ busy ? '处理中…' : '确认' + actions[modal] }}
            </button>
          </div></template
        >
      </form>
    </div>
    <div class="toast" v-if="notice">
      <CheckCircle2 :size="19" />{{ notice }}
    </div>
  </div>
</template>

<style>
dialog.challenge68{margin:auto;border:0;width:min(390px,92vw);padding:22px}
dialog.challenge68::backdrop{background:#102e3b70}
.challenge68 form{display:grid;gap:13px}.challenge68 p{line-height:1.6}
</style>
