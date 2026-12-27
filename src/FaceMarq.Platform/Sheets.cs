using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;

namespace FaceMarq.Platform;

/// <param name="Value">Text, number, date, time or yes/no.</param>
public sealed record Column<T>(string Head, Func<T, object?> Value, double Width = 16);

/// <summary>Tables to and from Excel and CSV.</summary>
public static class Sheets
{
    public static IResult Download<T>(string name, IEnumerable<T> rows, IReadOnlyList<Column<T>> columns, string? format = "xlsx", string? title = null) => format == "csv"
        ? Results.File(Csv(rows, columns), "text/csv; charset=utf-8", $"{name}.csv")
        : Results.File(Excel(rows, columns, title), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{name}.xlsx");

    public static byte[] Excel<T>(IEnumerable<T> rows, IReadOnlyList<Column<T>> columns, string? title = null)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("FaceMarq");
        var r = 1;
        if (title is not null) { sheet.Cell(r, 1).SetValue(title).Style.Font.SetBold().Font.SetFontSize(13); r += 2; }
        for (var c = 0; c < columns.Count; c++)
        {
            sheet.Cell(r, c + 1).SetValue(columns[c].Head).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#EDF1F7")).Border.SetBottomBorder(XLBorderStyleValues.Thin);
            sheet.Column(c + 1).Width = columns[c].Width;
        }
        sheet.SheetView.FreezeRows(r);
        var head = r;
        foreach (var row in rows)
        {
            r++;
            for (var c = 0; c < columns.Count; c++) Put(sheet.Cell(r, c + 1), columns[c].Value(row));
        }
        if (r > head) sheet.Range(head, 1, r, columns.Count).SetAutoFilter();
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }

    private static void Put(IXLCell cell, object? value)
    {
        switch (value)
        {
            case null: return;
            case DateOnly d: cell.SetValue(d.ToDateTime(TimeOnly.MinValue)).Style.DateFormat.Format = "dd-mmm-yyyy"; break;
            case DateTime t: cell.SetValue(t).Style.DateFormat.Format = "dd-mmm-yyyy hh:mm:ss"; break;
            case DateTimeOffset o: cell.SetValue(o.UtcDateTime).Style.DateFormat.Format = "dd-mmm-yyyy hh:mm:ss"; break;
            case int or long or short or decimal or double or float: cell.SetValue(Convert.ToDouble(value, CultureInfo.InvariantCulture)); break;
            case bool b: cell.SetValue(b ? "Yes" : "No"); break;
            default: cell.SetValue(value.ToString()); break;
        }
    }

    public static byte[] Csv<T>(IEnumerable<T> rows, IReadOnlyList<Column<T>> columns)
    {
        var s = new StringBuilder().AppendJoin(',', columns.Select(c => Quote(c.Head))).Append("\r\n");
        foreach (var row in rows) s.AppendJoin(',', columns.Select(c => Quote(Plain(c.Value(row))))).Append("\r\n");
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(s.ToString())];

        static string Plain(object? v) => v switch
        {
            null => "", DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), DateTime t => t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            bool b => b ? "Yes" : "No", string text => Safe(text), IFormattable f => f.ToString(null, CultureInfo.InvariantCulture), _ => Safe(v.ToString() ?? ""),
        };
        // text that starts like a formula would be run by Excel
        static string Safe(string v) => v.Length > 0 && v[0] is '=' or '+' or '-' or '@' or '\t' ? "'" + v : v;
        static string Quote(string v) => v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
    }

    /// <summary>Rows of the first sheet as text, by column heading. Dates come back as yyyy-MM-dd.</summary>
    public static List<Dictionary<string, string>> Read(Stream file)
    {
        XLWorkbook book;
        try { book = new XLWorkbook(file); }
        catch (Exception e) when (e is not OutOfMemoryException) { throw new Problem("This is not an Excel file (.xlsx) that can be read."); }
        using (book)
        {
            var used = book.Worksheet(1).RangeUsed() ?? throw new Problem("The first sheet is empty.");
            if (used.RowCount() > 20_000) throw new Problem("Please import at most 20,000 rows at once.");
            var heads = used.FirstRow().Cells().Select(c => c.GetFormattedString().Trim()).ToList();
            return [.. used.Rows().Skip(1).Select(row => heads.Select((h, i) => (h, Cell: row.Cell(i + 1))).Where(x => x.h != "").DistinctBy(x => x.h, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(x => x.h, x => Text(x.Cell), StringComparer.OrdinalIgnoreCase)).Where(d => d.Values.Any(v => v != ""))];
        }
        static string Text(IXLCell c) => c.DataType == XLDataType.DateTime ? c.GetDateTime() is var d && d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            : c.DataType == XLDataType.Number ? c.GetDouble().ToString(CultureInfo.InvariantCulture) : c.GetFormattedString().Trim();
    }
}
