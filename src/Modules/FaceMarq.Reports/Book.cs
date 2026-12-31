using System.Globalization;
using System.IO.Compression;
using System.Text;
using FaceMarq.Reports.Api;

namespace FaceMarq.Reports;

/// <summary>What stands around the table on paper and in Excel.</summary>
/// <param name="Period">In words. Empty for lists of how things are now.</param>
internal sealed record Cover(string Company, string Title, string Period, IReadOnlyList<string> Filters, string MadeBy, DateTime MadeAt, IReadOnlyList<ReportNote> Notes);

/// <summary>
/// Writes a report as an Excel file row by row. A month of a large company has more than half a million cells, which a library
/// that keeps the whole sheet in memory needs several hundred megabytes for.
/// </summary>
internal static class Book
{
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;
    // the order of the cell formats in Styles()
    private const int Title = 1, Sub = 2, Head = 3, HeadCenter = 4, Body = 5;
    private const int PerKind = 9;
    private static readonly string[] Tones = ["ok", "late", "absent", "away", "leave", "holiday", "half", "miss"];
    private enum Kind { Text, Number, General, Hours, Date, Time, Moment, Center, Wrap }
    private enum Weight { Normal, Group, Total }
    private static int Style(Kind kind, Weight weight) => Body + (int)weight * PerKind + (int)kind;
    private static int ToneStyle(int tone) => Body + 3 * PerKind + tone;

    /// <param name="bare">Only headings and rows, for programs that read the file.</param>
    public static byte[] Excel(Sheet sheet, Cover cover, bool bare = false, bool heads = true)
    {
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, true))
        {
            Part(zip, "[Content_Types].xml", """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/worksheets/sheet2.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>""");
            Part(zip, "_rels/.rels", """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
            Part(zip, "xl/_rels/workbook.xml.rels", """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet2.xml"/><Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>""");
            Part(zip, "xl/styles.xml", Styles());
            var name = SheetName(cover.Title);
            var head = bare ? heads ? 1 : 0 : 5;
            Part(zip, "xl/workbook.xml", $"""<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="{Xml(name)}" sheetId="1" r:id="rId1"/><sheet name="How this is counted" sheetId="2" r:id="rId2"/></sheets>{(head > 0 ? $"""<definedNames><definedName name="_xlnm.Print_Titles" localSheetId="0">'{Xml(name.Replace("'", "''"))}'!${head}:${head}</definedName></definedNames>""" : "")}</workbook>""");
            using (var w = Open(zip, "xl/worksheets/sheet1.xml")) Table(w, sheet, cover, head, bare);
            using (var w = Open(zip, "xl/worksheets/sheet2.xml")) Notes(w, sheet, cover);
        }
        return file.ToArray();
    }

    private static void Table(TextWriter w, Sheet sheet, Cover cover, int head, bool bare)
    {
        var cols = sheet.Columns;
        var pinned = Math.Min(cols.TakeWhile(c => c.Pinned).Count(), 4);
        var corner = $"{Letters(pinned)}{head + 1}";
        w.Write("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetPr><outlinePr summaryBelow="0"/><pageSetUpPr fitToPage="1"/></sheetPr><sheetViews><sheetView workbookViewId="0" showGridLines="0">""");
        if (head > 0) w.Write(pinned > 0 ? $"""<pane xSplit="{pinned}" ySplit="{head}" topLeftCell="{corner}" activePane="bottomRight" state="frozen"/><selection pane="bottomRight" activeCell="{corner}" sqref="{corner}"/>""" : $"""<pane ySplit="{head}" topLeftCell="{corner}" activePane="bottomLeft" state="frozen"/><selection pane="bottomLeft" activeCell="{corner}" sqref="{corner}"/>""");
        w.Write("""</sheetView></sheetViews><sheetFormatPr defaultRowHeight="15" outlineLevelRow="1"/><cols>""");
        for (var i = 0; i < cols.Count; i++) w.Write(string.Create(Plain, $"""<col min="{i + 1}" max="{i + 1}" width="{Math.Max(4.5, cols[i].Width / 7.2):0.##}" customWidth="1"/>"""));
        w.Write("</cols><sheetData>");
        if (!bare)
        {
            w.Write("""<row r="1" ht="21" customHeight="1">"""); Text(w, 0, 1, cover.Title, Title); w.Write("</row>");
            w.Write("""<row r="2">"""); Text(w, 0, 2, string.Join("   ", new[] { cover.Company, cover.Period }.Where(t => t != "")), Sub); w.Write("</row>");
            w.Write("""<row r="3">"""); Text(w, 0, 3, string.Join("   ", cover.Filters.Append(Plural(sheet.Count))), Sub); w.Write("</row>");
        }
        if (head > 0)
        {
            w.Write(string.Create(Plain, $"""<row r="{head}" ht="30" customHeight="1">"""));
            for (var i = 0; i < cols.Count; i++) Text(w, i, head, cols[i].Head, LeftOf(cols[i].Type) ? Head : HeadCenter);
            w.Write("</row>");
        }
        var r = head;
        var group = 0;
        for (var n = 0; n < sheet.Count; n++)
        {
            while (group < sheet.Groups.Count && sheet.Groups[group].First == n) { var g = sheet.Groups[group++]; Sums(w, ++r, cols, $"{g.Title} ({g.Count})", g.Totals, Weight.Group); }
            var line = sheet.Line(n);
            r++;
            var tall = 1;
            for (var i = 0; i < cols.Count; i++) if (cols[i].Type == ReportCell.Lines && line.Cells[i] is string t) tall = Math.Max(tall, t.Count(ch => ch == '\n') + 1);
            w.Write(string.Create(Plain, $"""<row r="{r}"{(tall > 1 ? $" ht=\"{tall * 13 + 3}\" customHeight=\"1\"" : "")}{(group > 0 ? " outlineLevel=\"1\"" : "")}>"""));
            for (var i = 0; i < cols.Count; i++) Cell(w, i, r, cols[i].Type, line.Cells[i], line.Date, Weight.Normal);
            w.Write("</row>");
        }
        if (sheet.Totals is { } totals) Sums(w, ++r, cols, "Total", totals, Weight.Total);
        r++;
        if (sheet.Legend.Count > 0) { r++; w.Write(string.Create(Plain, $"""<row r="{r}">""")); Text(w, 0, r, string.Join(",  ", sheet.Legend.Select(l => $"{l.Symbol} {l.Name.ToLowerInvariant()}")), Sub); w.Write("</row>"); }
        if (sheet.Warning is { } warning) { r++; w.Write(string.Create(Plain, $"""<row r="{r}">""")); Text(w, 0, r, warning, Sub); w.Write("</row>"); }
        w.Write("</sheetData>");
        if (head > 0 && sheet.Count > 0 && sheet.Groups.Count == 0) w.Write($"""<autoFilter ref="A{head}:{Letters(cols.Count - 1)}{head + sheet.Count}"/>""");
        var wide = cols.Sum(c => c.Width) > 760;
        w.Write($"""<pageMargins left="0.4" right="0.4" top="0.5" bottom="0.6" header="0.3" footer="0.3"/><pageSetup paperSize="9" orientation="{(wide ? "landscape" : "portrait")}" fitToWidth="1" fitToHeight="0"/><headerFooter><oddFooter>{Xml(Footer($"{cover.Company}, {cover.Title}"))}</oddFooter></headerFooter></worksheet>""");

        static string Footer(string left) => $"&L&8{left.Replace("&", "&&")}&R&8Page &P of &N";
        static string Plural(int n) => n == 1 ? "1 line" : $"{n.ToString("N0", Plain)} lines";
    }

    private static void Notes(TextWriter w, Sheet sheet, Cover cover)
    {
        w.Write("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetViews><sheetView workbookViewId="0" showGridLines="0"/></sheetViews><cols><col min="1" max="1" width="26" customWidth="1"/><col min="2" max="2" width="110" customWidth="1"/></cols><sheetData>""");
        var r = 1;
        void Row(string a, string b, int style) { w.Write(string.Create(Plain, $"""<row r="{r}">""")); Text(w, 0, r, a, style); Text(w, 1, r, b, Style(Kind.Wrap, Weight.Normal)); w.Write("</row>"); r++; }
        w.Write("""<row r="1" ht="21" customHeight="1">"""); Text(w, 0, 1, cover.Title, Title); w.Write("</row>");
        r = 3;
        var term = Style(Kind.Text, Weight.Group);
        foreach (var n in cover.Notes) Row(n.Term, n.Text, term);
        if (sheet.Legend.Count > 0) { r++; foreach (var l in sheet.Legend) Row(l.Symbol, l.Name, term); }
        r++;
        Row("Made by", $"{cover.MadeBy}, {cover.MadeAt.ToString("d MMM yyyy, HH:mm", Plain)}", term);
        w.Write("</sheetData></worksheet>");
    }

    private static void Sums(TextWriter w, int r, IReadOnlyList<ReportColumn> cols, string title, IReadOnlyList<object?> totals, Weight weight)
    {
        w.Write(string.Create(Plain, $"""<row r="{r}">"""));
        for (var i = 0; i < cols.Count; i++)
            if (i == 0) Text(w, 0, r, title, Style(Kind.Text, weight));
            else Cell(w, i, r, cols[i].Type is ReportCell.Minutes ? ReportCell.Number : cols[i].Type, totals[i], null, weight);
        w.Write("</row>");
    }

    private static void Cell(TextWriter w, int c, int r, ReportCell type, object? value, DateOnly? day, Weight weight)
    {
        if (value is null) { if (weight != Weight.Normal) w.Write($"""<c r="{Letters(c)}{r}" s="{Style(Kind.Text, weight)}"/>"""); return; }
        switch (type)
        {
            case ReportCell.Number or ReportCell.Minutes: Number(Convert.ToDecimal(value, Plain), Kind.Number); break;
            case ReportCell.Days: Number(Convert.ToDecimal(value, Plain), Kind.General); break;
            case ReportCell.Hours when Convert.ToDecimal(value, Plain) >= 0: Raw((Convert.ToDouble(value, Plain) / 1440).ToString("R", Plain), Kind.Hours); break;
            // Excel cannot show a negative time
            case ReportCell.Hours: Words(Clocks.Hours(Convert.ToInt32(value, Plain)), Kind.Center); break;
            case ReportCell.Date when value is DateOnly d: Raw((d.DayNumber - Epoch).ToString(Plain), Kind.Date); break;
            // only the clock is shown, but the value keeps its day, so the next morning is later than the evening
            case ReportCell.Time or ReportCell.Moment when value is DateTime t: Raw((DateOnly.FromDateTime(t).DayNumber - Epoch + t.TimeOfDay.TotalDays).ToString("0.#########", Plain), type == ReportCell.Time ? Kind.Time : Kind.Moment); break;
            case ReportCell.Symbol: Text(w, c, r, value.ToString()!, Array.IndexOf(Tones, SymbolSets.Tone(value.ToString())) is >= 0 and var tone ? ToneStyle(tone) : Style(Kind.Center, weight)); break;
            case ReportCell.Lines: Words(value.ToString()!, Kind.Wrap); break;
            case ReportCell.YesNo: Words(value is true ? "Yes" : "No", Kind.Center); break;
            default: Words(value.ToString()!, Kind.Text); break;
        }
        void Number(decimal n, Kind kind) => Raw(n.ToString("0.##########", Plain), kind);
        void Raw(string n, Kind kind) => w.Write($"""<c r="{Letters(c)}{r}" s="{Style(kind, weight)}"><v>{n}</v></c>""");
        void Words(string text, Kind kind) => Text(w, c, r, text, Style(kind, weight));
    }
    private static readonly int Epoch = new DateOnly(1899, 12, 30).DayNumber;

    private static void Text(TextWriter w, int c, int r, string text, int style) => w.Write($"""<c r="{Letters(c)}{r}" s="{style}" t="inlineStr"><is><t xml:space="preserve">{Xml(text)}</t></is></c>""");
    private static bool LeftOf(ReportCell t) => t == ReportCell.Text;

    private static string Styles()
    {
        // tints of the state colours; an Excel file has no themes, so they are written here once
        (string Fill, string Ink)[] tones = [("E8F4EE", "17694A"), ("FBF1DC", "7D4E06"), ("FAEAEE", "9C2541"), ("EFF1F5", "4B5365"), ("F0ECFA", "5A43A6"), ("E6F1F8", "1F5F86"), ("E3F3F1", "156A64"), ("FBECE3", "93431A")];
        static string Solid(string rgb) => $"""<fill><patternFill patternType="solid"><fgColor rgb="FF{rgb}"/><bgColor indexed="64"/></patternFill></fill>""";
        static string Line(string side, string rgb) => $"""<{side} style="thin"><color rgb="FF{rgb}"/></{side}>""";
        static string Font(string more) => $"""<font>{more}<name val="Calibri"/><family val="2"/></font>""";
        var s = new StringBuilder("""<styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><numFmts count="4"><numFmt numFmtId="170" formatCode="[h]:mm"/><numFmt numFmtId="171" formatCode="dd\-mmm\-yyyy"/><numFmt numFmtId="172" formatCode="hh:mm"/><numFmt numFmtId="173" formatCode="dd\-mmm\-yyyy\ hh:mm:ss"/></numFmts>""");
        s.Append($"""<fonts count="{4 + tones.Length}">{Font("""<sz val="10"/>""")}{Font("""<b/><sz val="14"/>""")}{Font("""<sz val="10"/><color rgb="FF656D80"/>""")}{Font("""<b/><sz val="10"/>""")}{string.Concat(tones.Select(t => Font($"""<sz val="10"/><color rgb="FF{t.Ink}"/>""")))}</fonts>""");
        s.Append($"""<fills count="{5 + tones.Length}"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill>{Solid("EDF1F7")}{Solid("F6F8FB")}{Solid("E4EBF5")}{string.Concat(tones.Select(t => Solid(t.Fill)))}</fills>""");
        s.Append($"""<borders count="4"><border><left/><right/><top/><bottom/><diagonal/></border><border><left/><right/><top/>{Line("bottom", "9AA6BC")}<diagonal/></border><border><left/><right/><top/>{Line("bottom", "E3E8F0")}<diagonal/></border><border><left/><right/>{Line("top", "9AA6BC")}{Line("bottom", "9AA6BC")}<diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>""");
        List<string> formats =
        [
            Format(0, 0, 0, 0, ""), Format(0, 1, 0, 0, "vertical=\"center\""), Format(0, 2, 0, 0, ""),
            Format(0, 3, 2, 1, "vertical=\"center\" wrapText=\"1\""), Format(0, 3, 2, 1, "horizontal=\"center\" vertical=\"center\" wrapText=\"1\""),
        ];
        foreach (var (font, fill, border) in new[] { (0, 0, 2), (3, 3, 2), (3, 4, 3) })
            formats.AddRange([Format(0, font, fill, border, "vertical=\"center\""), Format(3, font, fill, border, "horizontal=\"center\" vertical=\"center\""), Format(0, font, fill, border, "horizontal=\"center\" vertical=\"center\""), Format(170, font, fill, border, "horizontal=\"center\" vertical=\"center\""),
                Format(171, font, fill, border, "horizontal=\"center\" vertical=\"center\""), Format(172, font, fill, border, "horizontal=\"center\" vertical=\"center\""), Format(173, font, fill, border, "horizontal=\"center\" vertical=\"center\""),
                Format(0, font, fill, border, "horizontal=\"center\" vertical=\"center\""), Format(0, font, fill, border, "vertical=\"center\" wrapText=\"1\"")]);
        for (var i = 0; i < tones.Length; i++) formats.Add(Format(0, 4 + i, 5 + i, 2, "horizontal=\"center\" vertical=\"center\""));
        s.Append($"""<cellXfs count="{formats.Count}">{string.Concat(formats)}</cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>""");
        return s.ToString();

        static string Format(int number, int font, int fill, int border, string align) => $"""<xf numFmtId="{number}" fontId="{font}" fillId="{fill}" borderId="{border}" xfId="0" applyNumberFormat="1" applyFont="1" applyFill="1" applyBorder="1"{(align == "" ? "/>" : $" applyAlignment=\"1\"><alignment {align}/></xf>")}""";
    }

    private static StreamWriter Open(ZipArchive zip, string path)
    {
        var w = new StreamWriter(zip.CreateEntry(path, CompressionLevel.Fastest).Open(), new UTF8Encoding(false), 1 << 16);
        w.Write("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        return w;
    }
    private static void Part(ZipArchive zip, string path, string xml) { using var w = Open(zip, path); w.Write(xml); }
    private static string SheetName(string title) => new string([.. title.Where(c => !"[]:*?/\\".Contains(c))]).Trim('\'') is var n && n.Length > 31 ? n[..31] : n == "" ? "Report" : n;

    private static readonly string[] Letters_ = [.. Enumerable.Range(0, 1000).Select(i => { var s = ""; for (var n = i + 1; n > 0; n = (n - 1) / 26) s = (char)('A' + (n - 1) % 26) + s; return s; })];
    private static string Letters(int column) => Letters_[column];

    private static string Xml(string text)
    {
        if (text.AsSpan().IndexOfAnyExceptInRange(' ', '~') < 0 && text.AsSpan().IndexOfAny("&<>\"") < 0) return text;
        var s = new StringBuilder(text.Length + 16);
        foreach (var c in text)
            s.Append(c switch { '&' => "&amp;", '<' => "&lt;", '>' => "&gt;", '"' => "&quot;", '\n' or '\t' => c.ToString(), < ' ' or '\uFFFE' or '\uFFFF' => "", _ => c.ToString() });
        return s.ToString();
    }

    /* ---------------------------------------------------------------- CSV */

    /// <summary>One line per row and nothing else, so that other programs can read it. The group stands in the first column.</summary>
    public static byte[] Csv(Sheet sheet, bool heads = true, char separator = ',', bool decimals = false, string dates = "yyyy-MM-dd")
    {
        using var file = new MemoryStream();
        using (var w = new StreamWriter(file, new UTF8Encoding(true)))
        {
            var grouped = sheet.Groups.Count > 0;
            void Row(IEnumerable<string> cells) { w.Write(string.Join(separator, cells)); w.Write("\r\n"); }
            if (heads) Row([.. grouped ? ["Group"] : Array.Empty<string>(), .. sheet.Columns.Select(c => Quote(Safe(c.Head), separator))]);
            var group = -1;
            for (var i = 0; i < sheet.Count; i++)
            {
                while (group + 1 < sheet.Groups.Count && sheet.Groups[group + 1].First == i) group++;
                var line = sheet.Line(i);
                Row([.. grouped ? [Quote(Safe(sheet.Groups[group].Title), separator)] : Array.Empty<string>(), .. line.Cells.Select((v, c) => Quote(Value(v, sheet.Columns[c].Type), separator))]);
            }
        }
        return file.ToArray();

        string Value(object? v, ReportCell type) => v switch
        {
            null => "", DateOnly d => d.ToString(dates, Plain), DateTime t => type == ReportCell.Time ? t.ToString("HH:mm", Plain) : t.ToString($"{dates} HH:mm:ss", Plain), bool b => b ? "Yes" : "No",
            _ when type == ReportCell.Hours && v is int or decimal => decimals ? Decimal(Convert.ToInt32(v, Plain)) : Clocks.Hours(Convert.ToInt32(v, Plain)),
            decimal n => n.ToString("0.##", Plain), IFormattable f => f.ToString(null, Plain), _ => Safe(v.ToString()!.Replace('\n', ' ')),
        };
    }

    public static string Decimal(int minutes) => Math.Round(minutes / 60m, 2, MidpointRounding.AwayFromZero).ToString("0.00", Plain);
    // text that starts like a formula would be run by Excel
    private static string Safe(string v) => v.Length > 0 && v[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + v : v;
    private static string Quote(string v, char separator) => v.Contains(separator) || v.AsSpan().IndexOfAny("\"\r\n") >= 0 ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
}
