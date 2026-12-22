import { openDB } from 'idb';
export const terminal = localStorage.getItem('terminal') || crypto.randomUUID();
localStorage.setItem('terminal', terminal);
export type Row = Record<string, any>;
export const db = openDB('hegu-v1', 1, {
  upgrade(d) {
    d.createObjectStore('cache');
    d.createObjectStore('queue', { keyPath: 'id' });
  },
});
export class ApiError extends Error {
  constructor(
    message: string,
    readonly status = 0,
    readonly code = '',
    readonly traceId = '',
    readonly fields: Record<string, string[]> = {},
  ) {
    super(message);
  }
}
// A shared browser cookie can change while a different tab still shows the old operator.
let actor = '';
export function setActor(login?: string) {
  actor = login || '';
}
export async function request(path: string, p?: Row, since?: string, cancel?: AbortSignal) {
  const body=p ? JSON.stringify(p) : undefined
  const owner=actor
  const res=await send(path,body,since,cancel,!!p?.media)
  if(res.status===428 && body && owner && !(path==='identity' && p?.mode==='verify')){
    const code=await (await import('./stepUp')).challenge()
    if (!code || owner!==actor || cancel?.aborted) throw new ApiError('已取消操作')
    await readResponse(await send('identity',JSON.stringify({mode:'verify',code})))
    if (owner!==actor || cancel?.aborted) throw new ApiError('登录状态变化，操作已取消')
    return readResponse(await send(path,body,since,cancel,!!p?.media))
  }
  return readResponse(res)
}
async function send(path:string, body?:string, since?:string, cancel?:AbortSignal,media=false){
  const timeout = AbortSignal.timeout(
      path.startsWith('ebr') || path==='sop'&&media || path.startsWith('sop?')&&path.includes('omitMedia=false') || ['actions/costRun','actions/costClose'].includes(path)
        ? 180000
        : ['business-preview', 'actions/businessImport'].includes(path)
          ? 60000
          : 9000,
    );
  const res = await fetch('/api/v1/' + path, {
    method: body ? 'POST' : 'GET',
    cache: 'no-store',
    headers: {
      'Content-Type': 'application/json',
      'X-Mes': '1',
      'X-Mes-Envelope': '1',
      'X-Terminal': terminal,
      ...(since ? { 'X-Mes-Since': since } : {}),
      ...(actor && path !== 'login' && path !== 'session'
        ? { 'X-Expected-User': actor }
        : {}),
    },
    body,
    signal: cancel && typeof AbortSignal.any === 'function'
      ? AbortSignal.any([cancel, timeout])
      : timeout,
  });
  return res;
}

export async function authorizedExport(path:string,body:Row){
 const response=await request(path,body)
 if(!response.ask || !confirm(response.approval))return response
 return request(path+(path.includes('?')?'&':'?')+'apply=true',body)
}
export async function readResponse(res: Response) {
  if (res.status === 204) return {};
  const trace = res.headers.get('X-Trace-Id') || '';
  const wrapped = res.headers.get('X-Mes-Envelope') === '1';
  const payload = await res.json().catch(() => null);
  if (res.headers.get('X-Mes-Pda') === 'locked')
    window.dispatchEvent(new CustomEvent('pda-lock',{detail:payload?.error || '请核对设备授权'}));
  if (!res.ok || (wrapped && payload?.success !== true)) {
    const message = payload?.error || '请求未完成，状态码 ' + res.status;
    throw new ApiError(
      trace && res.status >= 500
        ? message + '（追踪号 ' + trace + '）'
        : message,
      res.status,
      payload?.code,
      trace,
      payload?.fields || {},
    );
  }
  if(res.headers.has('X-Mes-Device')) (wrapped?payload.data:payload).handheld=res.headers.get('X-Mes-Device');
  return (wrapped ? payload.data : payload) ?? {};
}
export const fmt = (n: number) =>
  Number(n || 0).toLocaleString('zh-CN', { maximumFractionDigits: 3 });
export const date = (v: string) =>
  v
    ? new Date(v).toLocaleString('zh-CN', {
        timeZone: 'Asia/Shanghai',
        month: '2-digit',
        day: '2-digit',
        hour: '2-digit',
        minute: '2-digit',
        hour12: false,
      })
    : '—';
export const actions: Record<string, string> = {
  overviewRule: '配置运营预警',
  overviewAct: '跟进运营预警',
  hrEmployee: '维护员工档案',
  hrSkill: '认定工位技能',
  hrRoster: '员工排班',
  hrTime: '登记考勤',
  hrRate: '维护工资单价',
  hrClose: '确认工资核算',
  hrExport: '导出工资单',
  apsLine: '配置调度资源',
  apsPublish: '发布生产排程',
  plmFacts: '维护营养与过敏原',
  plmCreate: '新建研发版本',
  plmTrial: '登记试制',
  plmSubmit: '提交审批',
  plmReview: '质量审批',
  plmRelease: '确认转产',
  plmRetire: '停用产品',
  plmWithdraw: '撤回版本',
  qSpec: '发布检验标准',
  qInspect: '抽样检验',
  qPlan: '提出处置',
  qApprove: '审批处置',
  qExecute: '执行处置',
  qVerify: '验证措施',
  qDispose: '留样处置',
  ioBind: '配置采集通道',
  machineSave: '设备建档',
  serviceLog: '点检保养',
  repairOpen: '故障报修',
  repairAssign: '维修派工',
  repairFinish: '维修完工',
  repairAccept: '维修验收',
  stopLog: '登记停机',
  stopEnd: '确认复机',
  spareSave: '备件建档',
  sparePost: '备件收发',
  oeeSave: '登记班次产量',
  wmsRule: '保存补货规则',
  wmsTask: '派发任务',
  wmsCancel: '核实并撤销',
  wmsBin: '保存库位',
  wmsPut: '扫码上架',
  wmsMove: '整托移库',
  wmsPick: '拣货下架',
  wmsCount: '托盘盘点',
  customerSave: '保存客户',
  salesPrice: '发布价格',
  sell: '确认销售单',
  salesReturn: '登记退换货',
  collection: '登记收退款',
  postPayable: '确认应付',
  payment: '登记收付款',
  invoice: '登记发票',
  costInput: '保存成本资料',
  costRun: '执行核算',
  groupCreate: '新建组织或工厂',
  groupGrant: '工厂数据授权',
  groupCatalog: '下发物料与配方',
  groupImport: '接收集团标准',
  groupPlan: '跨厂分派计划',
  groupAccept: '承接集团计划',
  groupRoute: '申请跨厂调拨',
  groupShip: '调拨出库',
  groupReceive: '调拨收货',
  groupBack: '退回签收',
  energyMeter: '维护能源表计',
  energyRate: '维护能源费率',
  energyRead: '抄表与更正',
  energyPost: '确认能源费用',
  costPool: '保存月度分摊',
  costClose: '确认结转',
  costReopen: '反结并冲销',
  vendorSave: '保存档案',
  inquire: '发起询价',
  quote: '登记报价',
  incomingCheck: '提交检验',
  matchBill: '登记对账',
  poCreate: '提交采购',
  poApprove: '批准采购',
  poReject: '驳回申请',
  poCancel: '撤销申请',
  poClose: '关闭余量',
  poReceive: '到货入库',
  businessImport: '业务批量导入',
  businessRow: '业务导入明细',
  scannerStart: '发起扫码联调',
  scannerFinish: '登记扫码联调',
  recallHold: '隔离成品',
  recallConfirm: '确认召回',
  recallClear: '排除风险',
  recallNotify: '登记通知',
  recallReceive: '回收隔离',
  recallDispose: '客户现场处置',
  recallIsolate: '核对厂内隔离',
  recallClose: '复核结案',
  policy: '库存预警策略',
  incidentClaim: '认领异常',
  incidentNote: '跟进异常',
  newUser: '新增账号',
  editUser: '修改账号',
  enroll: '生成配对码',
  activate: '绑定设备',
  revoke: '解除设备',
  printer: '维护打印机',
  printcheck: '核验打印任务',
  reroute: '改派打印',
  remainder: '开包余料回库',
  pack: '确认装箱',
  reconcile: '应急核账',
  import: '批量导入',
  partner: '新增客商',
  count: '库存盘点',
  accessChange: '权限变更',
  review: '盘点复核',
  supplierReturn: '供应商退货',
  replacement: '换货到货',
  move: '整批移库',
  slip: '出货单预览',
  weight: '维护单位净重',
  caseWeight: '维护每箱净重',
  receive: '采购收货',
  issue: '领料出库',
  feed: '扫码投料',
  checkfeed: '核对扫码回执',
  sync: '离线投料',
  reserve: '预留额度',
  settle: '终端交账',
  report: '产量报工',
  confirm: '确认报工',
  order: '新建工单',
  start: '开始生产',
  close: '工单完工',
  split: '切换批次',
  inspect: '质检登记',
  supervisor: '主管授权',
  remedy: '登记整改',
  recheck: '登记复验',
  freeze: '物料状态',
  hold: '现场停用',
  ship: '成品发货',
  return: '退料回库',
  correct: '纠正用量',
  handover: '设备交接',
  undoFeed: '撤销投料',
  adjustReport: '修正报工',
  deviceFault: '故障停用',
  deviceRestore: '恢复设备',
  trialStart: '生成试打标签',
  trialFinish: '试打核验',
  schedule: '班次设置',
  shiftSubmit: '交班登记',
  shiftAccept: '确认接班',
  print: '申请打印',
  printed: '核对标签',
  label: '确认贴标',
  release: '成品放行',
  sale: '销售订单',
  cancelSale: '取消销售订单',
  planOrder: '计划排产',
  movePlan: '工单改排',
  capacity: '日产能',
  standards: '用量标准',
  stageWip: '半成品入库',
  releaseWip: '半成品放行',
  stock: '成品入库',
  configure: '产线配置',
  product: '创建配方',
  material: '新增物料',
};
export async function jpeg(file: File) {
  if (!file.size) throw new ApiError('照片为空，请重新拍摄');
  if (file.type === 'image/jpeg') {
    const end = new Uint8Array(await file.slice(-2).arrayBuffer());
    if (end[0] !== 255 || end[1] !== 217) throw new ApiError('照片不完整，请重新拍摄');
  }
  const img = await createImageBitmap(file);
  try {
    const c = document.createElement('canvas');
    const scale = Math.min(1, 1400 / Math.max(img.width, img.height));
    c.width = Math.max(1, Math.round(img.width * scale));
    c.height = Math.max(1, Math.round(img.height * scale));
    c.getContext('2d')!.drawImage(img, 0, 0, c.width, c.height);
    return c.toDataURL('image/jpeg', 0.8).split(',')[1];
  } finally {
    img.close();
  }
}
