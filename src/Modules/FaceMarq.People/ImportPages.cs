using System.Text.Json;
using ClosedXML.Excel;
using FaceMarq.People.Api;
using Microsoft.Extensions.Options;

namespace FaceMarq.People;

/// <summary>Template, check and start of an Excel import.</summary>
internal static class ImportPages
{
    private const int Shown = 400;

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/import/fields", (Me me) => ImportFields.All.Where(f => f.Needs is null || me.Can(f.Needs)).Select(f => new ImportField(f.Key, f.Label, f.Group, f.Help, f.Needed)).ToList()).Needs(Permissions.PeopleImport);

        // empty, or filled with the people that match the directory's filters, ready to be changed and sent back
        api.MapGet("/import/template", async ([AsParameters] PeopleFilter f, bool? filled, Db db, Me me, Clock clock, PeopleFinder finder) =>
        {
            var rows = filled == true ? await finder.Rows(await finder.Sort(await finder.Find(f), "empNo", false).ToListAsync()) : [];
            var fields = ImportFields.All.Where(x => x.Needs is null || filled != true && me.Can(x.Needs)).ToList();
            if (rows.Count > 0) { db.Audit("Exported", "Employee", $"{rows.Count} people as an import file"); await db.SaveChangesAsync(); }
            return Results.File(await Template(db, fields, rows), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", filled == true ? $"people-to-change-{clock.Today:yyyy-MM-dd}.xlsx" : "people-template.xlsx");
        }).Needs(Permissions.PeopleImport);

        api.MapPost("/import/check", async (HttpRequest request, Me me, Importer importer, IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json) =>
        {
            var (file, options) = await Receive(request, json.Value.SerializerOptions);
            var (rows, news, columns) = await importer.Check(file, options, me.Can);
            var first = rows.OrderBy(r => r.Action switch { "Wrong" => 0, "Same" => 2, _ => 1 }).ThenBy(r => r.Row).Take(Shown);
            return new ImportCheck(columns, rows.Count, rows.Count(r => r.Action == "Add"), rows.Count(r => r.Action == "Update"), rows.Count(r => r.Action == "Same"), rows.Count(r => r.Action == "Wrong"), news,
                [.. first.Select(r => new ImportRow(r.Row, r.Action, r.Cells.GetValueOrDefault("empNo"), r.Cells.GetValueOrDefault("name") ?? r.Person?.Name, r.Cells, r.Errors, r.Changes))]);
        }).Needs(Permissions.PeopleImport);

        // the file is checked again, so nothing can change between the preview and the import
        api.MapPost("/import/run", async (HttpRequest request, Db db, Me me, Importer importer, Tasks tasks, IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json) =>
        {
            var (file, options) = await Receive(request, json.Value.SerializerOptions);
            var (rows, _, _) = await importer.Check(file, options, me.Can);
            var wrong = rows.Count(r => r.Action == "Wrong");
            if (wrong > 0 && !options.SkipWrong) throw new Problem($"{wrong} rows still have mistakes. Correct them, or choose to leave them out.", status: 409);
            var todo = rows.Where(r => r.Action is "Add" or "Update").ToList();
            if (todo.Count == 0) throw new Problem("There is nothing to import.", status: 409);
            var actor = db.Actor;
            return new TaskStarted(await tasks.Start("import", $"Importing {todo.Count:N0} people", me.UserId, async (services, progress, cancel) =>
            {
                services.GetRequiredService<Db>().Actor = actor;
                return await services.GetRequiredService<Importer>().Run(todo, options.SendToTerminals, progress, cancel);
            }));
        }).Needs(Permissions.PeopleImport);
    }

    private static async Task<(List<Dictionary<string, string>>, ImportOptions)> Receive(HttpRequest request, JsonSerializerOptions json)
    {
        if (!request.HasFormContentType) throw new Problem("Choose an Excel file.");
        var form = await request.ReadFormAsync();
        if (form.Files.FirstOrDefault() is not { Length: > 0 } file) throw new Problem("Choose an Excel file.");
        var options = JsonSerializer.Deserialize<ImportOptions>(form["options"].ToString() is { Length: > 0 } o ? o : throw new Problem("The choices are missing."), json)!;
        using var memory = new MemoryStream();
        await file.CopyToAsync(memory);
        memory.Position = 0;
        return (Sheets.Read(memory), options);
    }

    private static async Task<byte[]> Template(Db db, List<ImportColumnInfo> fields, IReadOnlyList<PersonRow> rows)
    {
        using var book = new XLWorkbook();
        var (sheet, lists, help) = (book.AddWorksheet("People"), book.AddWorksheet("Lists"), book.AddWorksheet("How to fill it in"));
        var items = (await db.ListItems.AsNoTracking().Where(l => l.ArchivedAt == null).OrderBy(l => l.Name).ToListAsync()).ToLookup(l => l.Kind, l => l.Name);
        (string Head, IEnumerable<string> Values)[] choices =
        [
            ("Units", await db.Units.AsNoTracking().Where(u => u.ArchivedAt == null).OrderBy(u => u.Name).Select(u => u.Name).ToListAsync()), ("Departments", items[ListKind.Department]), ("Designations", items[ListKind.Designation]), ("Grades", items[ListKind.Grade]), ("Batches", items[ListKind.Batch]), ("Categories", items[ListKind.Category]),
            ("Shift rules", Words.Modes.Values), ("Shifts", await db.Shifts.AsNoTracking().Where(s => s.ArchivedAt == null).OrderBy(s => s.Code).Select(s => s.Code).ToListAsync()), ("Automatic shifts", await db.AutoGroups.AsNoTracking().OrderBy(g => g.Name).Select(g => g.Name).ToListAsync()),
            ("Holiday calendars", await db.HolidayGroups.AsNoTracking().Where(g => g.ArchivedAt == null).OrderBy(g => g.Name).Select(g => g.Name).ToListAsync()), ("Working hours", Words.Hours.Values), ("Gender", Enum.GetNames<Gender>()), ("Yes or no", ["Yes", "No"]),
            ("Marital status", Words.Marital), ("Blood groups", Words.Blood), ("Leaving reasons", Words.Reasons.Values),
        ];
        Dictionary<string, IXLRange> ranges = [];
        for (var c = 0; c < choices.Length; c++)
        {
            Head(lists.Cell(1, c + 1), choices[c].Head);
            lists.Column(c + 1).Width = 22;
            var n = 1;
            foreach (var v in choices[c].Values) lists.Cell(++n, c + 1).SetValue(v);
            if (n > 1) ranges[choices[c].Head] = lists.Range(2, c + 1, n, c + 1);
        }
        lists.SheetView.FreezeRows(1);

        var last = Math.Max(rows.Count + 1, 1001);
        for (var c = 0; c < fields.Count; c++)
        {
            var f = fields[c];
            Head(sheet.Cell(1, c + 1), f.Label);
            if (f.Needed) sheet.Cell(1, c + 1).Style.Font.SetFontColor(XLColor.FromHtml("#003E91"));
            sheet.Column(c + 1).Width = f.Width;
            var cells = sheet.Range(2, c + 1, last, c + 1);
            // text keeps leading zeros; dates get a form that cannot be read the American way
            if (f.Key is "empNo" or "cardNo" or "phone" or "aadhaar" or "uan" or "pfNo" or "esiNo") cells.Style.NumberFormat.Format = "@";
            else if (f.Key.EndsWith("Date", StringComparison.Ordinal) || f.Key.EndsWith("From", StringComparison.Ordinal) || f.Key.EndsWith("Until", StringComparison.Ordinal) || f.Key == "lastDay") cells.Style.DateFormat.Format = "dd-mmm-yyyy";
            if (f.Lists is not null && ranges.TryGetValue(f.Lists, out var from))
            {
                var check = cells.CreateDataValidation();
                check.List(from);
                // other values may be right as well, such as a new department, so Excel only warns
                check.ErrorStyle = XLErrorStyle.Warning;
                check.ErrorTitle = "Not in the list";
                check.ErrorMessage = $"See the sheet “Lists” for {f.Lists.ToLowerInvariant()}.";
            }
        }
        sheet.SheetView.Freeze(1, Math.Min(2, fields.Count));
        for (var r = 0; r < rows.Count; r++)
            for (var c = 0; c < fields.Count; c++)
            {
                var cell = sheet.Cell(r + 2, c + 1);
                switch (Value(rows[r], fields[c].Key))
                {
                    case null: break;
                    case DateOnly d: cell.SetValue(d.ToDateTime(TimeOnly.MinValue)); break;
                    case long n: cell.SetValue(n); break;
                    case var v: cell.SetValue(Words.Show(v)); break;
                }
            }

        string[] steps = ["Fill in one row per person on the sheet “People”. Only the blue headings are needed for new people.", "An employee number that already exists updates that person. A new number adds somebody.", "An empty cell changes nothing. Write - to clear a value.", "You can delete or move columns, but keep the headings in the first row.", "Nothing is saved until you have seen the preview in FaceMarQ and started the import."];
        for (var i = 0; i < steps.Length; i++) help.Cell(i + 1, 1).SetValue(steps[i]);
        var line = steps.Length + 2;
        foreach (var (text, c) in new[] { ("Column", 1), ("What to write", 2), ("Part", 3) }) Head(help.Cell(line, c), text);
        foreach (var f in fields) { line++; help.Cell(line, 1).SetValue(f.Label); help.Cell(line, 2).SetValue(f.Help); help.Cell(line, 3).SetValue(f.Group); }
        help.Column(1).Width = 30; help.Column(2).Width = 95; help.Column(3).Width = 18;
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();

        static void Head(IXLCell cell, string text) => cell.SetValue(text).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#EDF1F7")).Border.SetBottomBorder(XLBorderStyleValues.Thin);
    }

    private static object? Value(PersonRow p, string key) => key switch
    {
        "empNo" => p.EmpNo, "name" => p.Name, "deviceNo" => p.DeviceNo, "cardNo" => p.CardNo, "gender" => p.Gender, "birthDate" => p.BirthDate, "joinDate" => p.JoinDate, "phone" => p.Phone, "email" => p.Email, "phonePunch" => p.MayPunchByPhone,
        "unit" => p.Unit, "department" => p.Department, "designation" => p.Designation, "grade" => p.Grade, "batch" => p.Batch, "category" => p.Category,
        "mode" => p.Rule?.Mode, "shift" => p.Rule?.ShiftCode, "autoGroup" => p.Rule?.AutoGroup, "rest" => p.Rule is { } r ? Words.Rest(r.Rest) : null, "holidays" => p.Rule?.HolidayGroup, "hours" => p.Rule?.Hours, "late" => p.Rule?.LateApplies, "overtime" => p.Rule?.OvertimeApplies, "onePunch" => p.Rule?.OnePunchIsEnough, "early" => p.Rule?.EarlyArrivalCounts,
        _ => null,
    };
}
