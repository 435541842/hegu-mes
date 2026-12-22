import { processRows } from '../process';
import { actions, type Row } from '../api';
import { download } from '../excel';

function exportMetrics(totals: Row[], usage: Row[]) {
  return [
    [
      '成品批号',
      '工单',
      '产线',
      '产品编码',
      '状态',
      '确认箱数',
      '投入 kg',
      '成品 kg',
      '出成率 %',
      '报废 kg',
      '散料 kg',
      '缺少重量或投料',
    ],
    ...totals.map((t) => [
      t.batch,
      t.wo,
      t.line,
      t.product,
      t.state,
      t.qty,
      t.input_kg,
      t.output_kg,
      t.yield_pct,
      t.scrap_kg,
      t.loose_kg,
      t.missing,
    ]),
    [],
    [
      '成品批号',
      '物料编码',
      '名称',
      '单位',
      '单位净重 kg',
      '投料',
      '开包退回',
      '净耗',
      '标准',
      '差异',
      '包材损耗率 %',
    ],
    ...usage.map((u) => [
      u.batch,
      u.material,
      u.name,
      u.unit,
      u.kg,
      u.gross,
      u.returned,
      u.net,
      u.standard,
      u.variance,
      u.packaging_loss_pct,
    ]),
    [],
  ];
}

export function exportProduction(
  page: string,
  state: Row,
  trace: Row | undefined,
  code: string,
  orders: Row[],
  material: (code: string) => string,
) {
  if (page === 'reports') {
    download(
      state.batchPage
        ? '生产用料与出成率-当前页及常驻批次'
        : '生产用料与出成率',
      exportMetrics(state.totals ?? [], state.usage ?? []),
    );
    return;
  }
  const data: Row[] =
    page === 'trace' ? trace?.events || [] : page === 'orders' ? orders : [];
  if (!data.length) return;
  if (page === 'trace') {
    download('追溯-' + code, [
      [
        '时间',
        '操作',
        '成品批次',
        '物料批号',
        '数量',
        '操作人',
        '设备',
        '说明',
      ],
      ...data.map((r) => [
        r.at,
        actions[r.action],
        r.batch,
        r.lot,
        r.qty,
        r.actor,
        r.device,
        r.note,
      ]),
      [],
      [
        '批次',
        '产线',
        '产品编码',
        '工单',
        '报工',
        '已发货',
        '配方版本',
        '包装版号',
        '过敏原',
      ],
      ...(trace?.batches || []).map((b: Row) => [
        b.code,
        b.line,
        b.product,
        b.wo,
        b.qty,
        b.shipped,
        b.rules?.plmVersion ?? '',
        b.rules?.packRevision ?? '',
        b.rules?.allergens?.join('、') ?? '',
      ]),
      [],
      ...(trace?.supplierLinks?.length
        ? [
            [
              '退货单号',
              '业务',
              '原批号',
              '送货单号',
              '新批号',
              '本次数量',
              '仓区',
              '时间',
            ],
            ...trace.supplierLinks.map((r: Row) => [
              r.slip,
              r.replacement ? '换货到货' : r.mode + '出库',
              r.lot,
              r.delivery,
              r.replacement,
              r.qty,
              r.zone,
              r.at,
            ]),
            [],
          ]
        : []),
      ['物料批号', '物料', '供应商', '有效期'],
      ...(trace?.lots || []).map((l: Row) => [
        l.code,
        material(l.material),
        l.supplier,
        l.expires,
      ]),
      [],
      [
        '批号',
        '项目',
        '时间',
        '操作人',
        '结果',
        '金检',
        '封口',
        '克重(g)',
        '克重判断',
        '说明',
        '整改',
        '整改人',
        '整改时间',
        '检查编号',
        '上次检查编号',
      ],
      ...(trace?.checks || []).map((c: Row) => [
        c.batch,
        c.kind,
        c.at,
        c.actor,
        c.status,
        c.details.metal,
        c.details.seal,
        c.details.grams,
        c.details.weightOk,
        c.note,
        c.measure,
        c.corrected_by,
        c.corrected_at,
        c.id,
        c.previous_id,
      ]),
      [],
      ...processRows(trace?.processes || [], trace?.totals || []),
      ...exportMetrics(trace?.totals || [], trace?.usage || []),
      ['召回批次', '状态', '发起人', '原因', '最新处置'],
      ...(trace?.recalls || []).map((r: Row) => [
        r.batch,
        r.status,
        r.opened_by,
        r.reason,
        r.last_note,
      ]),
      ['出货单号', '成品批号', '客户', '发货箱数'],
      ...(trace?.shipments || []).map((x: Row) => [
        x.slip,
        x.batch,
        x.customer,
        x.qty,
      ]),
    ]);
    return;
  }
  if (page === 'orders') {
    download('生产工单', [
      ['工单', '产线', '产品', '计划箱数', '报工箱数', '状态'],
      ...data.map((o) => [o.code, o.line, o.name, o.plan, o.done, o.state]),
    ]);
    return;
  }
}
