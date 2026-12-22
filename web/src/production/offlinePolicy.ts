import type { Row } from '../api';

// Grant selection is already scoped to the current device, operator and batch.
export function scanDenial(
  grant: Row | undefined,
  batch: Row | undefined,
  lot: Row | undefined,
  serverTime: string,
  now: number,
) {
  if (
    !grant ||
    grant.blocked ||
    !lot ||
    lot.frozen ||
    lot.upstream ||
    !(now < Date.parse(grant.expires) && now >= Date.parse(serverTime) - 10000)
  )
    return '授权已过期、冻结或物料未预留';
  if (
    grant.cutoff ||
    (batch?.rules?.strict &&
      batch.rules.mode === '数量' &&
      batch.qty >= Number(batch.rules.limit))
  )
    return '已达到严格分批上限，禁止继续使用此授权';
  return '';
}

export function reportDenial(form: Row, reportMode: string, role: string) {
  if (reportMode === '线长统一' && role === 'worker') return '仅限线长报工';
  if (!Number.isSafeInteger(Number(form.qty)) || Number(form.qty) <= 0)
    return '请输入整箱数';
  for (const key of ['scrap', 'loose']) {
    const v = Number(form[key] ?? 0);
    if (
      !Number.isFinite(v) ||
      v < 0 ||
      v > 10000000 ||
      Number(v.toFixed(3)) !== v
    )
      return '重量需非负且不超过三位小数';
  }
  return '';
}
