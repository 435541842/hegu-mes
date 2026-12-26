import { rasterFile } from './reportPdf';
import { request, type Row } from './api';

const actions: Record<string, string> = {
  start: '开工',
  feed: '投料',
  sync: '离线补传',
  issue: '发料',
  return: '退料',
  undoFeed: '撤销投料',
  correct: '纠正',
  reconcile: '核账',
  report: '报工',
  adjustReport: '更正报工',
  reserve: '离线预留',
  settle: '交账',
  label: '贴标',
  pack: '装箱',
  printed: '实打确认',
  print: '打印',
  inspect: '质检',
  close: '结批',
  stock: '入库',
  release: '质检放行',
  releaseWip: '半成品放行',
  ship: '发货',
  split: '分批',
  confirm: '确认报工',
  remainder: '退余',
};
export const sections = [
  '批次与配方',
  '原料与包材',
  '物料平衡',
  '工位指导',
  '工艺参数',
  '行业生产',
  '料体库存',
  '报工与授权',
  '设备与环境',
  '质检与整改',
  '异常处置',
  '包装与流向',
  '操作流水',
];
export function format(value: any, key = ''): string {
  if (value == null) return '—';
  if (typeof value === 'boolean') return value ? '是' : '否';
  if (typeof value === 'object') return JSON.stringify(value);
  if (key === '动作' && actions[value])
    return actions[value] + ' (' + value + ')';
  return String(value);
}
export async function rowsOf(
  batch: string,
  version: number,
  section: string,
  page: number,
) {
  const query = new URLSearchParams({
    batch,
    version: String(version),
    section,
    page: String(page),
  });
  return (await request('ebr?' + query)).rows as Row[];
}

// Fetch and encode one immutable block at a time. Never put all records in the DOM.
export async function archivePdf(
  factory: string,
  doc: Row,
  watermark: string,
  progress: (s: string) => void,
  active: () => boolean,
) {
  const canvas = document.createElement('canvas');
  canvas.width = 1240;
  canvas.height = 1754;
  const c = canvas.getContext('2d')!;
  const file = rasterFile();
  let page = 0,
    y = 0;
  function begin() {
    c.fillStyle = '#fff';
    c.fillRect(0, 0, 1240, 1754);
    c.fillStyle = '#007562';
    c.font = 'bold 26px sans-serif';
    c.fillText(factory + '   /   电子批生产记录   ·   归档版', 58, 68, 980);
    c.fillText('第 ' + ++page + ' 页', 1040, 68, 145);
    c.font = 'bold 32px sans-serif';
    c.fillStyle = '#17344c';
    c.fillText(doc.batch + '    V' + doc.version, 58, 128, 1120);
    c.font = '19px monospace';
    c.fillText('SHA-256   ' + doc.digest, 58, 166, 1120);
    c.fillText(watermark, 58, 1710, 1120);
    y = 211;
  }
  async function flush() {
    if (!active()) throw Error('导出取消');
    const blob = await new Promise<Blob>((ok, fail) =>
      canvas.toBlob(
        (b) => (b ? ok(b) : fail(Error('无法生成页面'))),
        'image/jpeg',
        0.9,
      ),
    );
    file.add(new Uint8Array(await blob.arrayBuffer()));
  }
  async function line(text: string, title = false) {
    if (y > (title ? 1500 : 1640)) {
      await flush();
      begin();
    }
    if (title) {
      c.fillStyle = '#e0f3ee';
      c.fillRect(54, y - 25, 1132, 37);
    }
    c.fillStyle = title ? '#007562' : '#213950';
    c.font = title ? 'bold 23px sans-serif' : '21px sans-serif';
    c.fillText(text, 64, y, 1105);
    y += title ? 44 : 32;
  }
  async function entry(n: number, row: Row) {
    c.font = '21px sans-serif';
    const lines: string[] = [];
    let current = String(n) + '.';
    for (const [key, v] of Object.entries(row)) {
      const field = key + ' ' + format(v, key).replace(/[\r\n]+/g, ' ');
      const combined =
        current + (current.endsWith('.') ? '  ' : '   ·   ') + field;
      if (c.measureText(combined).width < 1090) {
        current = combined;
        continue;
      }
      if (!current.endsWith('.')) {
        lines.push(current);
        current = '';
      } else current += '  ';
      if (c.measureText(current + field).width < 1090) {
        current += field;
        continue;
      }
      let width = c.measureText(current).width;
      for (const ch of field) {
        const size = c.measureText(ch).width;
        if (width + size >= 1090) {
          lines.push(current);
          current = '';
          width = 0;
        }
        current += ch;
        width += size;
      }
    }
    if (current) lines.push(current);
    if (y + 32 * (lines.length - 1) > 1640 && lines.length < 42) {
      await flush();
      begin();
    }
    for (const text of lines) await line(text);
    y += 12;
  }
  begin();
  await line('电子审核记录', true);
  for (const e of doc.reviews)
    await entry(e.step, {
      状态: e.state,
      人员: e.actor,
      时间: e.time,
      意见: e.note,
      凭证: e.id,
    });
  for (const section of sections) {
    const total = doc.counts[section] || 0;
    await line(section + '   /   ' + total + ' 条', true);
    if (!total) await line('本版本未收录该类记录');
    for (let offset = 0; offset < total; offset += 100) {
      if (!active()) throw Error('导出取消');
      progress('生成 PDF · ' + section + ' ' + (offset + 1) + ' / ' + total);
      const rows = await rowsOf(doc.batch, doc.version, section, offset / 100);
      if (rows.length !== Math.min(100, total - offset))
        throw Error('归档明细条数不符，停止导出');
      for (let n = 0; n < rows.length; n++)
        await entry(offset + n + 1, rows[n]);
    }
  }
  await flush();
  if (active()) file.save('电子批记录-' + doc.batch + '-V' + doc.version);
}
