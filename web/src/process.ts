import type { Row } from './api';

// A source batch can supply several later batches. Its full consumption must
// never be added to downstream consumption as a second raw material charge.
export function mass(t?: Row) {
  if (!t || t.input_kg == null || t.output_kg == null)
    return { loss: null, gap: null };
  const difference = t.input_kg - t.output_kg;
  const round = (v: number) => Number(v.toFixed(6));
  return {
    loss: round(difference),
    gap:
      t.scrap_kg == null || t.loose_kg == null
        ? null
        : round(difference - t.scrap_kg - t.loose_kg),
  };
}
export function processRows(steps: Row[], totals: Row[]) {
  if (!steps.length) return [];
  return [
    ['工序用量按整批列示，同一半成品可能供给多个下游批次'],
    [
      '工序',
      '生产批次',
      '实际投入批号',
      '产出批号',
      '入库包装数',
      '单位',
      '暂存仓区',
      '到期日',
      '投入 kg',
      '产出 kg',
      '投入减产出 kg',
      '报废 kg',
      '散料 kg',
      '未解释差额 kg',
    ],
    ...steps.map((s) => {
      const t = totals.find((r) => r.batch === s.batch);
      const m = mass(t);
      return [
        s.name,
        s.batch,
        s.inputs?.join('、'),
        s.lot,
        s.received,
        s.unit,
        s.zone,
        s.expires,
        t?.input_kg,
        t?.output_kg,
        m.loss,
        t?.scrap_kg,
        t?.loose_kg,
        m.gap,
      ];
    }),
    [],
  ];
}
