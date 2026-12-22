import { strFromU8, strToU8, unzipSync, zipSync } from 'fflate'
import type { Row } from './api'
const columns = [
  '档案类型',
  '编码',
  '名称',
  '物料分类',
  '单位',
  '保质天数',
  '配方物料编码',
  '每箱标准用量',
  '单位净重kg（配方为每箱）',
  '半成品产出编码',
  '每箱包装数',
]
const xml = (x: unknown) =>
  String(x ?? '')
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
const sheetNS = 'http://schemas.openxmlformats.org/spreadsheetml/2006/main'
const relNS =
  'http://schemas.openxmlformats.org/officeDocument/2006/relationships'
const rel = (type: string, path: string) =>
  strToU8(
    '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="' +
      relNS +
      '/' +
      type +
      '" Target="' +
      path +
      '"/></Relationships>',
  )
export function workbook(rows: unknown[][]) {
  const table = rows
    .map(
      (row, i) =>
        '<row r="' +
        (i + 1) +
        '">' +
        row
          .map((v, j) => {
            const r = String.fromCharCode(j + 65) + (i + 1)
            return typeof v === 'number'
              ? '<c r="' + r + '"><v>' + v + '</v></c>'
              : '<c r="' +
                  r +
                  '" t="inlineStr"><is><t>' +
                  xml(v) +
                  '</t></is></c>'
          })
          .join('') +
        '</row>',
    )
    .join('')
  const bytes = zipSync({
    '[Content_Types].xml': strToU8(
      '<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/></Types>',
    ),
    '_rels/.rels': rel('officeDocument', 'xl/workbook.xml'),
    'xl/workbook.xml': strToU8(
      '<workbook xmlns="' +
        sheetNS +
        '" xmlns:r="' +
        relNS +
        '"><sheets><sheet name="MES" sheetId="1" r:id="rId1"/></sheets></workbook>',
    ),
    'xl/_rels/workbook.xml.rels': rel('worksheet', 'worksheets/sheet1.xml'),
    'xl/worksheets/sheet1.xml': strToU8(
      '<worksheet xmlns="' +
        sheetNS +
        '"><cols><col min="1" max="26" width="24" customWidth="1"/></cols><sheetData>' +
        table +
        '</sheetData></worksheet>',
    ),
  })
  return bytes
}
export function download(name:string,rows:unknown[][]){
 saveWorkbook(name,workbook(rows))
}
export function saveWorkbook(name:string,bytes:Uint8Array){
  const a = document.createElement('a')
  a.href = URL.createObjectURL(
    new Blob([new Uint8Array(bytes)], {
      type: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
    }),
  )
  a.download = name + '.xlsx'
  a.click()
  setTimeout(() => URL.revokeObjectURL(a.href), 5000)
}
export function example() {
  download('物料配方模板', [
    columns,
    ['物料', 'M101', '燕麦片', '主料', '袋', 180, '', '', 20],
    ['物料', 'S101', '烘焙燕麦', '半成品', '袋', 2, '', '', 2],
    ['配方', 'BAKE101', '燕麦烘焙', '', '', '', 'M101', '0.25', '', 'S101', 2],
    ['物料', 'K101', '燕麦袋', '包材', '卷', 365],
    ['配方', 'CP101', '即食燕麦', '', '', '', 'M101,K101', '0.12,0.01', 2.25],
  ])
}
export const businessColumns = [
  '类型',
  '批号或工单号',
  '客商名称',
  '物料或产品编码',
  '数量',
  '生产日期',
  '收货日或计划日',
  '仓区',
  '产线号',
]
export const businessFields = [
  'kind',
  'code',
  'name',
  'sku',
  'qty',
  'made',
  'day',
  'zone',
  'line',
]
export function businessExample(day: string) {
  download('业务导入模板', [
    businessColumns,
    ['供应商', '', '示例农场'],
    ['客户', '', '示例客户'],
    ['期初库存', 'DEMO-LOT-001', '示例农场', 'RM01', 20, day, day, '原料库'],
    ['计划工单', 'DEMO-WO-001', '', 'P001', 50, '', day, '', 11],
  ])
}
export const masterColumns = ['类别','主编码','标准名称','分类规格','本厂标识','当前版本']
export async function parse(file: File, business = false, master = false): Promise<Row[]> {
  if (file.size > 2000000) throw Error('文件不能超过 2 MB')
  let total = 0
  const archive = unzipSync(new Uint8Array(await file.arrayBuffer()), {
    filter: (e) => {
      if (
        ![
          'xl/worksheets/sheet1.xml',
          'xl/sharedStrings.xml',
          'xl/workbook.xml',
        ].includes(e.name)
      )
        return false
      total += e.originalSize
      if (total > 5000000) throw Error('表格过大')
      return true
    },
  })
  function read(path: string) {
    const raw = strFromU8(archive[path])
    if (raw.includes('<!DOCTYPE')) throw Error('请使用普通表格')
    const doc = new DOMParser().parseFromString(raw, 'application/xml')
    if (doc.querySelector('parsererror,f')) throw Error('请使用纯值表格')
    return doc
  }
  if (!archive['xl/worksheets/sheet1.xml']) throw Error('未找到模板工作表')
  if(master && (!archive['xl/workbook.xml'] || read('xl/workbook.xml').querySelectorAll('sheet').length!==1))
    throw Error('主数据工作簿仅支持一个工作表')
  const use1904 =
    archive['xl/workbook.xml'] &&
    ['true', '1'].includes(
      read('xl/workbook.xml')
        .querySelector('workbookPr')
        ?.getAttribute('date1904') || '',
    )
  const rowNumbers: number[] = []
  const shared = archive['xl/sharedStrings.xml']
    ? Array.from(
        read('xl/sharedStrings.xml').querySelectorAll('si'),
        (c) => c.textContent,
      )
    : []
  const data = Array.from(
    read('xl/worksheets/sheet1.xml').querySelectorAll('row'),
    (row) => {
      const cells: string[] = []
      for (const c of row.querySelectorAll('c')) {
        if (c.getAttribute('t') === 'e') throw Error('表格含错误值，请先修正')
        const v = c.textContent || '',
          r = c.getAttribute('r') || ''
        if(master && v.trim()){
          if(!/^[A-F]\d+$/.test(r) || r.slice(1)!==row.getAttribute('r') || cells[r.charCodeAt(0)-65]!=null)
            throw Error(r+' 请核对模板范围及重复单元格')
          if(/^[BE]/.test(r) && !['inlineStr','s','str'].includes(c.getAttribute('t')||''))throw Error(r+' 主编码和本厂标识请按文本保存')
          if(c.getAttribute('t')==='s' && shared[Number(v)]==null)throw Error(r+' 文本索引无效')
        }
        if (business && v.trim()) {
          if (!/^[A-I][0-9]+$/.test(r))
            throw Error('请移除模板范围外的数据 ' + r)
          if (
            /^[BD][0-9]+$/.test(r) &&
            !['s', 'inlineStr', 'str'].includes(c.getAttribute('t') || '')
          )
            throw Error(r + ' 编码须按文本保存，请对照原件核对前导零')
        }
        if (/^[A-K][0-9]+$/.test(r))
          cells[r.charCodeAt(0) - 65] = (
            c.getAttribute('t') === 's' ? shared[Number(v)] || '' : v
          ).trim()
      }
      if (cells.some(Boolean))
        rowNumbers.push(Number(row.getAttribute('r')) || rowNumbers.length + 1)
      return cells
    },
  ).filter((row) => row.some(Boolean))
  const head = data.shift()
  if(master){
    if(!head || masterColumns.some((s,i)=>s!==head[i]))throw Error('请使用主数据专用模板，保留六列表头')
    if(!data.length||data.length>500)throw Error('主数据每批支持 1 至 500 行')
    return data.map((r,i)=>{
      if(!/^\d{1,9}$/.test(r[5]||'0'))throw Error('第 '+rowNumbers[i+1]+' 行版本应为整数')
      return {kind:r[0]||'',code:r[1]||'',name:r[2]||'',category:r[3]||'',local:r[4]||'',version:Number(r[5]||0)}
    })
  }
  if (business) {
    if (!head || businessColumns.some((v, i) => head[i] !== v))
      throw Error('请使用业务导入模板并保留原表头')
    if (!data.length || data.length > 1000) throw Error('请导入 1 至 1000 行')
    return data.map((cells, i) => {
      const item: Row = { row: rowNumbers[i + 1] }
      businessFields.forEach((key, j) => {
        const value = cells[j] || ''
        item[key] =
          ['made', 'day'].includes(key) && /^[1-9]\d{4,6}$/.test(value)
            ? new Date(
                Date.UTC(
                  use1904 ? 1904 : 1899,
                  use1904 ? 0 : 11,
                  use1904 ? 1 : 30,
                ) +
                  Number(value) * 86400000,
              )
                .toISOString()
                .slice(0, 10)
            : value
      })
      return item
    })
  }
  if (
    !head ||
    columns.slice(0, 8).some((v, i) => head[i] !== v) ||
    columns.slice(8).some((v, i) => head[8 + i] && head[8 + i] !== v)
  )
    throw Error('请按模板填写第一张工作表')
  if (!data.length || data.length > 1000) throw Error('请导入 1 至 1000 行')
  return data.map(
    (
      [
        t,
        code,
        name,
        kind,
        unit,
        days,
        bom,
        rates,
        kg,
        wipMaterial,
        unitsPerCase,
      ],
      i,
    ) => {
      if (
        (wipMaterial || unitsPerCase) &&
        (t !== '配方' || !head[9] || !head[10] || !wipMaterial || !unitsPerCase)
      )
        throw Error(
          '第 ' + (i + 2) + ' 行半成品配方需同时填写产出编码与每箱包装数',
        )
      if (!code || !name || !['物料', '配方'].includes(t))
        throw Error('第 ' + (i + 2) + ' 行请检查类型、编码和名称')
      return t === '物料'
        ? {
            type: 'material',
            code,
            name,
            kind,
            unit,
            days,
            kg: head[8] ? kg : undefined,
          }
        : {
            type: 'product',
            code,
            name,
            bom,
            rates,
            wipMaterial,
            unitsPerCase,
            caseKg: head[8] ? kg : undefined,
            mode: '手动',
          }
    },
  )
}
