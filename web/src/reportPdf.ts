// Rasterise the Chinese table locally so isolated terminals need no font server or print service.
// The small PDF wrapper embeds one JPEG per A4 page. Keep binary offsets in bytes.
export function reportPdf(
  title: string,
  info: string,
  table: unknown[][],
  watermark: string,
) {
  const file = rasterFile();
  const canvas = document.createElement('canvas');
  canvas.width = 1240;
  canvas.height = 1754;
  const ctx = canvas.getContext('2d')!;
  function draw(
    text: unknown,
    x: number,
    y: number,
    w: number,
    bold = false,
    size = 23,
  ) {
    ctx.font = (bold ? '600 ' : '') + size + 'px sans-serif';
    ctx.fillText(String(text), x, y, w);
  }
  const size = 28,
    pages = Math.ceil((table.length - 1) / size);
  for (let i = 0; i < pages; i++) {
    ctx.fillStyle = '#fff';
    ctx.fillRect(0, 0, 1240, 1754);
    ctx.fillStyle = '#007669';
    draw('禾谷 MES   /   统计报表', 60, 68, 800, true);
    draw(i + 1 + ' / ' + pages, 1080, 68, 110);
    ctx.fillStyle = '#183950';
    draw(title, 60, 135, 1120, true, 40);
    draw(info, 60, 184, 1120);
    draw(watermark, 60, 1714, 1120, true, 21);
    const rows = [table[0], ...table.slice(1 + i * size, 1 + (i + 1) * size)];
    rows.forEach((row, r) => {
      const y = 226 + r * 50;
      ctx.fillStyle = !r ? '#d8eeeb' : r % 2 ? '#f1f6fa' : '#fff';
      ctx.fillRect(60, y, 1120, 50);
      ctx.fillStyle = '#17354f';
      row.forEach((cell, j) =>
        draw(
          cell,
          [75, 416, 738, 850, 990][j],
          y + 34,
          [320, 300, 90, 120, 170][j],
          !r,
        ),
      );
    });
    const bytes = Uint8Array.from(
      atob(canvas.toDataURL('image/jpeg', 0.92).split(',')[1]),
      (s) => s.charCodeAt(0),
    );
    file.add(bytes);
  }
  file.save(title);
}

export function rasterFile() {
  const chunks: BlobPart[] = [];
  const offsets: number[] = [0];
  let length = 0;
  function write(data: string | Uint8Array<ArrayBuffer>) {
    const bytes =
      typeof data === 'string' ? new TextEncoder().encode(data) : data;
    chunks.push(bytes);
    length += bytes.length;
  }
  function object(n: number, body: string) {
    offsets[n] = length;
    write(n + ' 0 obj\n' + body + '\n');
  }
  write('%PDF-1.4\n');
  object(1, '<< /Type /Catalog /Pages 2 0 R >>\nendobj');
  let pages = 0;
  function add(bytes: Uint8Array<ArrayBuffer>) {
    const i = pages++;
    const id = 3 + 3 * i;
    object(
      id,
      '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /XObject << /PageImage ' +
        (id + 1) +
        ' 0 R >> >> /Contents ' +
        (id + 2) +
        ' 0 R >>\nendobj',
    );
    object(
      id + 1,
      '<< /Type /XObject /Subtype /Image /Width 1240 /Height 1754 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length ' +
        bytes.length +
        ' >>\nstream',
    );
    write(bytes);
    write('\nendstream\nendobj\n');
    const ops = 'q 595 0 0 842 0 0 cm /PageImage Do Q\n';
    object(
      id + 2,
      '<< /Length ' + ops.length + ' >>\nstream\n' + ops + 'endstream\nendobj',
    );
  }
  function save(title: string) {
    object(
      2,
      '<< /Type /Pages /Count ' +
        pages +
        ' /Kids [' +
        Array.from({ length: pages }, (_, i) => 3 + 3 * i + ' 0 R').join(' ') +
        '] >>\nendobj',
    );
    const xref = length;
    write('xref\n0 ' + offsets.length + '\n0000000000 65535 f \n');
    offsets
      .slice(1)
      .forEach((n) => write(String(n).padStart(10, '0') + ' 00000 n \n'));
    write(
      'trailer\n<< /Size ' +
        offsets.length +
        ' /Root 1 0 R >>\nstartxref\n' +
        xref +
        '\n%%EOF\n',
    );
    const link = document.createElement('a');
    link.href = URL.createObjectURL(
      new Blob(chunks, { type: 'application/pdf' }),
    );
    link.download = title + '.pdf';
    link.click();
    setTimeout(() => URL.revokeObjectURL(link.href), 30000);
  }
  return { add, save };
}
