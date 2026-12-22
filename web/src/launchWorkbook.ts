import { strFromU8, strToU8, unzipSync, zipSync } from 'fflate';
import { workbook, saveWorkbook } from './excel';

// Preserve inline strings from the shared writer, including operator-entered text.
export function signedWorkbook(name: string, rows: unknown[][]) {
  const files = unzipSync(workbook(rows));
  const sheet = 'xl/worksheets/sheet1.xml';
  const widths = [27, 23, 17, 29, 42, 20, 24, 13];
  const headers = new Set(['项目', '末次整改与复验', '跨模块核查']);
  const patch = (file: string, find: string, replacement: string) => {
    const original = strFromU8(files[file]);
    if (!original.includes(find)) throw new Error('导出模板不匹配');
    files[file] = strToU8(original.replace(find, replacement));
  };
  patch(
    '[Content_Types].xml',
    '</Types>',
    '<Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>',
  );
  patch(
    'xl/_rels/workbook.xml.rels',
    '</Relationships>',
    '<Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>',
  );
  files['xl/styles.xml'] =
    strToU8(`<styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
 <fonts count="2"><font><sz val="10"/><color rgb="FF16364B"/><name val="Microsoft YaHei"/></font><font><b/><sz val="11"/><color rgb="FFFFFFFF"/><name val="Microsoft YaHei"/></font></fonts>
 <fills count="5"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill>
 ${['12384B', '00776B', 'EDF6F5'].map((c) => '<fill><patternFill patternType="solid"><fgColor rgb="FF' + c + '"/><bgColor indexed="64"/></patternFill></fill>').join('')}</fills>
 <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
 <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
 <cellXfs count="4">${[0, 2, 3, 4].map((fill) => '<xf numFmtId="0" fontId="' + (fill === 2 || fill === 3 ? 1 : 0) + '" fillId="' + fill + '" borderId="0" xfId="0" applyFont="1" applyFill="1" applyAlignment="1"><alignment horizontal="left" vertical="center" wrapText="1"/></xf>').join('')}</cellXfs>
 <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>`);
  const cols = widths
    .map(
      (width, i) =>
        '<col min="' +
        (i + 1) +
        '" max="' +
        (i + 1) +
        '" width="' +
        width +
        '" customWidth="1"/>',
    )
    .join('');
  const merges = ['D1:H1', 'F3:H3', 'A' + rows.length + ':H' + rows.length];
  const formatted = strFromU8(files[sheet])
    .replace(
      /<cols>.*?<\/cols>/,
      '<sheetPr><pageSetUpPr fitToPage="1"/></sheetPr><sheetViews><sheetView workbookViewId="0" showGridLines="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews><cols>' +
        cols +
        '</cols>',
    )
    .replace(/<row r="(\d+)">([\s\S]*?)<\/row>/g, (_, n, cells: string) => {
      const row = rows[Number(n) - 1],
        style = +n === 1 ? 1 : headers.has(String(row[0])) ? 2 : +n % 2 ? 3 : 0;
      if (row.length === 4 && +n > 1) merges.push('D' + n + ':H' + n);
      const lines = row.map((v, j) =>
        Math.ceil(
          String(v).replace(/[^\x00-\x7f]/g, 'xx').length /
            ((row.length === 4 && j === 3 ? 115 : widths[j]) - 3),
        ),
      );
      const height = Math.min(405, 12 + 17 * Math.max(...lines));
      return (
        '<row r="' +
        n +
        '" ht="' +
        height +
        '" customHeight="1">' +
        cells.replaceAll('<c r=', '<c s="' + style + '" r=') +
        '</row>'
      );
    });
  files[sheet] = strToU8(
    formatted.replace(
      '</worksheet>',
      '<mergeCells count="' +
        merges.length +
        '">' +
        merges.map((m) => '<mergeCell ref="' + m + '"/>').join('') +
        '</mergeCells><pageMargins left="0.3" right="0.3" top="0.4" bottom="0.4" header="0.15" footer="0.15"/><pageSetup paperSize="9" orientation="landscape" fitToWidth="1" fitToHeight="0"/></worksheet>',
    ),
  );
  saveWorkbook(name, zipSync(files));
}
