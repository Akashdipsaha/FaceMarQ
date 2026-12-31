using System.Globalization;
using FaceMarq.Reports.Api;

namespace FaceMarq.Reports;

/// <summary>Runs one report for one user.</summary>
internal static class Runner
{
    internal sealed record Ran(Report Report, ReportInfo Info, Choices Choices, Sheet Sheet, List<string> Filters);

    public static async Task<Ran> Run(Desk desk, string key, string? query, DateOnly today)
    {
        var report = Catalogue.Find(key);
        var info = report.Info(desk.Can);
        var choices = Choices.Read(query, info, today);
        await desk.Open();
        return new Ran(report, info, choices, await report.Build(desk, choices), await choices.Words(desk, info));
    }

    public static Cover Cover(Ran ran, Desk desk, string madeBy, string company) => new(company, ran.Info.Title, PeriodWords(ran.Info, ran.Choices, desk), ran.Filters, madeBy, desk.Clock.Now, ran.Info.Notes);
    public static string PeriodWords(ReportInfo info, Choices c, Desk desk) => info.Period is null ? $"As of {desk.Clock.Today.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}" : Periods.Words(c.From, c.To);

    /// <summary>A name that sorts well in a folder: "Late and early 2026-05-01 to 2026-05-31".</summary>
    public static string FileName(Ran ran, Desk desk) => ran.Info.Period is null || ran.Choices.From == ran.Choices.To ? $"{ran.Info.Title} {(ran.Info.Period is null ? desk.Clock.Today : ran.Choices.From):yyyy-MM-dd}" : $"{ran.Info.Title} {ran.Choices.From:yyyy-MM-dd} to {ran.Choices.To:yyyy-MM-dd}";

    public const string ExcelType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", CsvType = "text/csv; charset=utf-8";
}

/// <summary>What each user keeps for themselves: favourites, the last reports and named views.</summary>
internal sealed class Shelf(Settings settings)
{
    private const int MostViews = 60, MostRecent = 6;
    /// <summary>Lists are read, changed and written as a whole, so one after the other.</summary>
    private static readonly SemaphoreSlim One = new(1, 1);

    public List<string> Favourites(int user) => settings.Private<List<string>>($"reports.stars.{user}") ?? [];
    public List<string> Recent(int user) => settings.Private<List<string>>($"reports.recent.{user}") ?? [];
    public List<ReportView> Views(int user) => settings.Private<List<ReportView>>($"reports.views.{user}") ?? [];

    public async Task Star(Db db, int user, string report, bool on)
    {
        await One.WaitAsync();
        try
        {
            var list = Favourites(user);
            list.Remove(report);
            if (on) list.Add(report);
            await settings.Set(db, $"reports.stars.{user}", list);
        }
        finally { One.Release(); }
    }

    public async Task Used(Db db, int user, string report)
    {
        if (Recent(user).FirstOrDefault() == report) return;
        await One.WaitAsync();
        try { await settings.Set(db, $"reports.recent.{user}", Recent(user).Where(r => r != report).Prepend(report).Take(MostRecent).ToList()); }
        finally { One.Release(); }
    }

    public async Task<ReportView> Save(Db db, int user, string? id, ReportViewInput input)
    {
        var name = input.Name?.Trim() ?? "";
        if (name is "" or { Length: > 80 }) throw new Problem("Give it a name of up to 80 characters.", "name");
        await One.WaitAsync();
        try
        {
            var list = Views(user);
            var old = list.FindIndex(v => v.Id == id);
            if (id is not null && old < 0) throw new Problem("This view does not exist any more.", status: 404);
            if (list.Any(v => v.Id != id && v.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) throw new Problem("You already have a view with this name.", "name", 409);
            if (old < 0 && list.Count >= MostViews) throw new Problem($"You can keep up to {MostViews} views. Delete one you no longer need.", "name");
            var report = old < 0 ? Catalogue.Find(input.Report).Key : list[old].Report;
            var query = input.Query ?? (old < 0 ? "" : list[old].Query);
            if (query.Length > 4000) throw new Problem("These choices are too many to keep. Choose groups instead of single people.", "name");
            var view = new ReportView(old < 0 ? Guid.NewGuid().ToString("N")[..12] : list[old].Id, name, report, query.TrimStart('?'));
            if (old < 0) list.Add(view); else list[old] = view;
            await settings.Set(db, $"reports.views.{user}", list);
            return view;
        }
        finally { One.Release(); }
    }

    public async Task Remove(Db db, int user, string id)
    {
        await One.WaitAsync();
        try
        {
            var list = Views(user);
            if (list.RemoveAll(v => v.Id == id) == 0) throw new Problem("This view does not exist any more.", status: 404);
            await settings.Set(db, $"reports.views.{user}", list);
        }
        finally { One.Release(); }
    }
}

internal static class ReportPages
{
    private const int MostLines = 5000;

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("", async (Shelf shelf, Me me, Settings settings, Db db) =>
        {
            var known = Catalogue.All.Select(r => r.Key).ToHashSet();
            return new ReportGallery([.. Catalogue.All.Select(r => r.Info(me.Can))], [.. shelf.Favourites(me.UserId).Where(known.Contains)], [.. shelf.Recent(me.UserId).Where(known.Contains)], [.. shelf.Views(me.UserId).Where(v => known.Contains(v.Report)).OrderBy(v => v.Name, Order.Text)], me.Focus ?? await Company.Name(db, settings));
        }).Needs(Permissions.ReportsView);

        // the other names in the address are the choices themselves, as Choices reads them
        api.MapGet("/run/{key}", async (string key, int? skip, int? take, HttpRequest http, Desk desk, Me me, Shelf shelf) =>
        {
            desk.Can = me.Can;
            var ran = await Runner.Run(desk, key, http.QueryString.Value, desk.Clock.Today);
            var (sheet, c) = (ran.Sheet, ran.Choices);
            var start = Math.Clamp(skip ?? 0, 0, sheet.Count);
            var lines = Enumerable.Range(start, Math.Min(Math.Clamp(take ?? 200, 1, MostLines), sheet.Count - start)).Select(sheet.Line).ToList();
            if (start > 0) return new ReportPage(null, null, [], lines, sheet.Count, 0, [], null, [], null, [], [], null);
            await shelf.Used(desk.Db, me.UserId, key);
            return new ReportPage(ran.Info.Period is null ? null : c.From, ran.Info.Period is null ? null : c.To, sheet.Columns, lines, sheet.Count, sheet.People, sheet.Groups, sheet.Totals, sheet.Figures, sheet.Chart, sheet.Legend, ran.Filters, sheet.Warning);
        }).Needs(Permissions.ReportsView);

        api.MapGet("/run/{key}/file", async (string key, string? format, HttpRequest http, Desk desk, Me me) =>
        {
            desk.Can = me.Can;
            var ran = await Runner.Run(desk, key, http.QueryString.Value, desk.Clock.Today);
            var csv = format == "csv";
            var cover = Runner.Cover(ran, desk, me.DisplayName, me.Focus ?? await Company.Name(desk.Db, desk.Settings));
            var file = csv ? Book.Csv(ran.Sheet) : Book.Excel(ran.Sheet, cover);
            desk.Db.Audit("Exported", "Report", $"{cover.Title}, {cover.Period}", key, new { Format = csv ? "CSV" : "Excel", Lines = ran.Sheet.Count, Filters = string.Join("; ", cover.Filters) });
            await desk.Db.SaveChangesAsync();
            return Results.File(file, csv ? Runner.CsvType : Runner.ExcelType, $"{Runner.FileName(ran, desk)}.{(csv ? "csv" : "xlsx")}");
        }).Needs(Permissions.ReportsView);

        // to choose single people: those already chosen first, then those who fit the text
        api.MapGet("/people", async (string? q, int[]? id, Db db) =>
        {
            var chosen = id ?? [];
            var text = (q ?? "").Trim();
            var like = $"%{text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
            var some = db.Employees.AsNoTracking().Where(e => chosen.Contains(e.Id) || EF.Functions.ILike(e.Name, like) || EF.Functions.ILike(e.EmpNo, like));
            return await some.OrderByDescending(e => chosen.Contains(e.Id)).ThenBy(e => e.State).ThenBy(e => e.Name).ThenBy(e => e.Id).Take(chosen.Length + 30).Select(e => new ReportPerson(e.Id, e.Name, e.EmpNo, e.Unit!.Name)).ToListAsync();
        }).Needs(Permissions.ReportsView);

        api.MapPut("/favourites", async (ReportStarInput input, Db db, Me me, Shelf shelf) => { await shelf.Star(db, me.UserId, Catalogue.Find(input.Report).Key, input.On); return Results.NoContent(); }).Needs(Permissions.ReportsView);
        api.MapPost("/views", (ReportViewInput input, Db db, Me me, Shelf shelf) => shelf.Save(db, me.UserId, null, input)).Needs(Permissions.ReportsView);
        api.MapPut("/views/{id}", (string id, ReportViewInput input, Db db, Me me, Shelf shelf) => shelf.Save(db, me.UserId, id, input)).Needs(Permissions.ReportsView);
        api.MapDelete("/views/{id}", async (string id, Db db, Me me, Shelf shelf) => { await shelf.Remove(db, me.UserId, id); return Results.NoContent(); }).Needs(Permissions.ReportsView);
    }
}
