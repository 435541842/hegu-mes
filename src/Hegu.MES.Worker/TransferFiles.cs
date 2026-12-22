using System.IO.Compression;
using System.Xml;
using System.Globalization;
using System.Text;

// Forward-only SpreadsheetML. Shared strings are indexed on disk, never collected into a DOM.
static class WorkbookInput
{
    static readonly string[] Columns = ["类型", "批号或工单号", "客商名称", "物料或产品编码", "数量", "生产日期", "收货日或计划日", "仓区", "产线号"];
    static XmlReader Open(ZipArchiveEntry e, long max)
    {
        if (e.Length > max) throw new Rule("工作表解压后过大");
        return XmlReader.Create(e.Open(), new XmlReaderSettings { CloseInput = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = max, IgnoreWhitespace = true });
    }
    static string Text(XmlReader r)
    {
        var text = new StringBuilder();
        using var sub = r.ReadSubtree();
        while (sub.Read())
        {
            if (sub.NodeType == XmlNodeType.Element && sub.LocalName == "f") throw new Rule("工作簿含公式，请粘贴为值");
            if (sub.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace)
            {
                if (text.Length + sub.Value.Length > 512) throw new Rule("单元格超过 512 字");
                text.Append(sub.Value);
            }
        }
        return text.ToString();
    }
    public static IEnumerable<(int number, string[] cells)> Rows(Stream input)
    {
        using var zip = new ZipArchive(input, ZipArchiveMode.Read, true);
        var sheet = zip.GetEntry("xl/worksheets/sheet1.xml") ?? throw new Rule("请使用业务导入模板");
        bool mac = false;
        if (zip.GetEntry("xl/workbook.xml") is { } workbook)
        {
            using var meta = Open(workbook, 2000000);
            int sheets = 0;
            while (meta.Read()) if (meta.NodeType == XmlNodeType.Element)
            {
                if (meta.LocalName == "workbookPr") mac = meta.GetAttribute("date1904") is "true" or "1";
                if (meta.LocalName == "sheet" && ++sheets > 1) throw new Rule("请只保留一个工作表，避免漏导");
            }
        }
        using var temp = new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose);
        using var writer = new BinaryWriter(temp, Encoding.UTF8, true);
        using var reader = new BinaryReader(temp, Encoding.UTF8, true);
        var offsets = new List<long>();
        if (zip.GetEntry("xl/sharedStrings.xml") is { } strings)
        {
            using var xml = Open(strings, 512000000);
            while (xml.Read()) if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "si")
            {
                if (offsets.Count >= 4500000) throw new Rule("共享文本超限");
                offsets.Add(temp.Position);
                writer.Write(Text(xml));
            }
            writer.Flush();
        }
        using var rows = Open(sheet, 1000000000);
        int prev = 0, count = 0;
        while (rows.Read())
        {
            if (rows.NodeType != XmlNodeType.Element || rows.LocalName != "row") continue;
            if (!int.TryParse(rows.GetAttribute("r"), out int number) || number <= prev || number > 1048576) throw new Rule("工作表行号无效");
            prev = number;
            string[] cells = ["", "", "", "", "", "", "", "", ""];
            using var row = rows.ReadSubtree();
            while (row.Read())
            {
                if (row.NodeType != XmlNodeType.Element || row.LocalName != "c") continue;
                var addr = row.GetAttribute("r") ?? "";
                var type = row.GetAttribute("t") ?? "n";
                string value = Text(row);
                if (value == "") continue;
                if (addr.Length < 2 || addr[0] < 'A' || addr[0] > 'I' || addr[1..] != number.ToString()) throw new Rule($"第 {number} 行有模板以外数据");
                int col = addr[0] - 'A';
                if (type == "s")
                {
                    if (!int.TryParse(value, out var idx) || idx < 0 || idx >= offsets.Count) throw new Rule("共享字符串索引错误");
                    temp.Position = offsets[idx]; value = reader.ReadString();
                }
                else if (type == "n")
                {
                    if (col is 1 or 3) throw new Rule($"{addr} 编码请按文本保存");
                    if (col is 5 or 6 && int.TryParse(value, out var d) && d is > 0 and < 2957000)
                        value = (mac ? new DateOnly(1904, 1, 1) : new DateOnly(1899, 12, 30)).AddDays(d).ToString("yyyy-MM-dd");
                }
                else if (type is not ("inlineStr" or "str")) throw new Rule($"{addr} 含无效单元格类型");
                cells[col] = value.Trim();
            }
            if (!cells.Any(x => x != "")) continue;
            if (count++ == 0)
            {
                if (!cells.SequenceEqual(Columns)) throw new Rule("工作表头不匹配，请使用业务导入模板");
                continue;
            }
            if (count > 500001) throw new Rule("单次最多导入 50 万行");
            yield return (number, cells);
        }
        if (count <= 1) throw new Rule("工作簿没有数据");
    }
}

sealed class WorkbookOutput : IDisposable
{
    readonly ZipArchive zip;
    readonly string[] header;
    readonly bool csv;
    readonly int split = TransferStorage.Setting("MES_SPLIT_ROWS", 500000, 1000, 1000000);
    const string ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    const string rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    const string pkg = "http://schemas.openxmlformats.org/package/2006/relationships";
    XmlWriter? xml;
    StreamWriter? text;
    int part, rows;
    Stream Open(string key) => zip.CreateEntry(key, CompressionLevel.Fastest).Open();
    void Write(string key, string data) { using var f = new StreamWriter(Open(key)); f.Write(data); }
    public WorkbookOutput(string path, string[] header, bool csv = false)
    {
        this.header = header; this.csv = csv;
        zip = new ZipArchive(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072), ZipArchiveMode.Create);
        Next();
    }
    void Next()
    {
        xml?.Dispose(); text?.Dispose();
        part++; rows = 0;
        if (csv) text = new StreamWriter(Open($"MES-{part:D3}.csv"), new UTF8Encoding(true), 65536);
        else
        {
            xml = XmlWriter.Create(Open($"xl/worksheets/sheet{part}.xml"), new XmlWriterSettings { CloseOutput = true, CheckCharacters = true });
            xml.WriteStartElement("worksheet", ns);
            xml.WriteStartElement("sheetData", ns);
        }
        Add(header);
    }
    public void Add(object?[] values)
    {
        if (rows > split) Next();
        rows++;
        if (csv)
        {
            for (int i = 0; i < values.Length; i++)
            {
                if (i > 0) text!.Write(',');
                var s = Convert.ToString(values[i], CultureInfo.InvariantCulture) ?? "";
                if (values[i] is string && s.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@') s = "'" + s;
                text!.Write('"'); text.Write(s.Replace("\"", "\"\"")); text.Write('"');
            }
            text!.WriteLine(); return;
        }
        var w = xml!;
        w.WriteStartElement("row", ns); w.WriteAttributeString("r", rows.ToString());
        for (int i = 0; i < values.Length; i++)
        {
            if (values[i] is null or DBNull) continue;
            w.WriteStartElement("c", ns);
            w.WriteAttributeString("r", ((char)('A' + i)).ToString() + rows);
            var s = Convert.ToString(values[i], CultureInfo.InvariantCulture) ?? "";
            if (values[i] is int or decimal or long or double) w.WriteElementString("v", ns, s);
            else
            {
                w.WriteAttributeString("t", "inlineStr"); w.WriteStartElement("is", ns);
                w.WriteElementString("t", ns, s); w.WriteEndElement();
            }
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }
    public void Dispose()
    {
        try
        {
            xml?.Dispose(); text?.Dispose(); if (csv) return;
            string All(Func<int, string> f) => string.Concat(Enumerable.Range(1, part).Select(f));
            Write("[Content_Types].xml", "<Types xmlns='http://schemas.openxmlformats.org/package/2006/content-types'><Default Extension='rels' ContentType='application/vnd.openxmlformats-package.relationships+xml'/><Override PartName='/xl/workbook.xml' ContentType='application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml'/>" + All(i => $"<Override PartName='/xl/worksheets/sheet{i}.xml' ContentType='application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml'/>") + "</Types>");
            Write("_rels/.rels", $"<Relationships xmlns='{pkg}'><Relationship Id='r1' Type='{rel}/officeDocument' Target='xl/workbook.xml'/></Relationships>");
            Write("xl/workbook.xml", $"<workbook xmlns='{ns}' xmlns:r='{rel}'><sheets>" + All(i => $"<sheet name='MES-{i}' sheetId='{i}' r:id='r{i}'/>") + "</sheets></workbook>");
            Write("xl/_rels/workbook.xml.rels", $"<Relationships xmlns='{pkg}'>" + All(i => $"<Relationship Id='r{i}' Type='{rel}/worksheet' Target='worksheets/sheet{i}.xml'/>") + "</Relationships>");
        }
        finally { zip.Dispose(); }
    }
}
