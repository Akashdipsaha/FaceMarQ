using FaceMarq.Reports.Api;

namespace FaceMarq.Reports;

/// <summary>Every punch as it came in, also those that did not count.</summary>
internal sealed class PunchReport : Report<PunchReport.Row>
{
    internal sealed record Row(Person? P, long? Number, string Unit, DateTime At, DateOnly? Day, Direction Direction, string? Terminal, string Source, string Verified, string State, string? Note, int Delay);
    private static readonly Person Unknown = new() { Name = "Nobody known", Order = int.MaxValue };

    protected override int? PersonOf(Row x) => x.P?.Id;
    protected override DateOnly? DateOf(Row x) => x.Day ?? DateOnly.FromDateTime(x.At);
    protected override IReadOnlyList<Grouping<Row>> Groupings { get; } = [Shared.ByDate<Row>(x => DateOnly.FromDateTime(x.At)), Shared.Text<Row>("terminal", "Terminal", x => x.Terminal), Shared.ByPerson<Row>(x => x.P ?? Unknown), Shared.ByUnit<Row>(x => x.Unit), .. Shared.BySorts<Row>(x => x.P ?? Unknown)];
    protected override IReadOnlyList<Col<Row>> Cols { get; } =
    [
        new("at", "Date and time", ReportCell.Moment, x => x.At, 158) { Pin = true }, Shared.Name<Row>(x => x.P ?? Unknown), Shared.EmpNo<Row>(x => x.P ?? Unknown) with { Pin = false }, new("number", "Terminal No", ReportCell.Text, x => x.Number?.ToString(), 100) { On = false, Help = "The number terminals know the person by" },
        Shared.Unit<Row>(x => x.Unit), .. Shared.Sorts<Row>(x => x.P ?? Unknown, false),
        new("direction", "In or out", ReportCell.Text, x => x.Direction switch { Direction.In => "In", Direction.Out => "Out", _ => null }, 84) { Help = "Worked out from the order of the punches of the day" }, new("terminal", "Terminal", ReportCell.Text, x => x.Terminal, 160),
        new("source", "Came from", ReportCell.Text, x => x.Source, 110), new("verified", "Checked by", ReportCell.Text, x => x.Verified, 96) { On = false, Help = "Face, card, finger or PIN" }, new("state", "State", ReportCell.Text, x => x.State, 130), new("day", "Counts for", ReportCell.Date, x => x.Day, 110) { Help = "After midnight a punch can belong to the day before." },
        new("delay", "Arrived after", ReportCell.Minutes, x => x.Delay > 2 ? x.Delay : null, 100) { On = false, Help = "Minutes between the punch and its arrival here, for example after a network fault" }, new("note", "Note", ReportCell.Text, x => x.Note, 220) { On = false },
    ];

    public static string SourceName(PunchSource s) => s switch { PunchSource.Terminal => "Terminal", PunchSource.Kiosk => "FaceMarq terminal", PunchSource.Phone => "Phone", PunchSource.Manual => "By hand", _ => "Import" };

    protected override async Task<Found<Row>> Find(Desk desk, Choices c)
    {
        var (from, to) = (c.From.ToDateTime(default), c.To.AddDays(1).ToDateTime(default));
        var db = desk.Db;
        var allowed = (await desk.Employees(c)).Select(e => e.Id);
        var terminals = await db.Terminals.IgnoreQueryFilters().AsNoTracking().ToDictionaryAsync(t => t.Id, t => (t.Name, t.UnitId));
        string? Terminal(int? id) => id is { } t && terminals.TryGetValue(t, out var x) ? x.Name : null;
        int Delay(DateTimeOffset received, DateTime at) => (int)Math.Clamp((desk.Clock.ToLocal(received) - at).TotalMinutes, 0, 1_000_000);
        List<Row> rows;
        if (c.Show == "unknown")
        {
            var issues = db.PunchIssues.AsNoTracking().Where(i => i.At >= from && i.At < to);
            if (c.HasPeople) issues = issues.Where(i => i.EmployeeId != null && allowed.Contains(i.EmployeeId.Value));
            if (await c.UnitsBelow(db) is { } units) issues = issues.Where(i => i.EmployeeId != null ? units.Contains(i.Employee!.UnitId) : i.TerminalId != null && units.Contains(i.Terminal!.UnitId));
            var list = await issues.OrderBy(i => i.At).ThenBy(i => i.Id).Select(i => new { i.EmployeeId, i.DeviceNo, i.At, i.TerminalId, i.Kind, i.State, i.Note, i.ReceivedAt }).ToListAsync();
            var people = await desk.People(list.Select(i => i.EmployeeId).OfType<int>());
            rows = list.ConvertAll(i =>
            {
                var p = i.EmployeeId is { } e ? people.GetValueOrDefault(e) : null;
                return new Row(p, i.DeviceNo ?? p?.DeviceNo, desk.UnitName(p?.UnitId ?? (i.TerminalId is { } t && terminals.TryGetValue(t, out var x) ? x.UnitId : null)), i.At, null, Direction.None, Terminal(i.TerminalId), "Terminal", "",
                    i.Kind switch { IssueKind.UnknownNumber => "Unknown number", IssueKind.NotRecognised => "Not recognised", IssueKind.Blocked => "Person is blocked", IssueKind.Left => "Person has left", IssueKind.OutsideArea => "Outside the area", IssueKind.MonthClosed => "Month was closed", _ => "Wrong clock" } + (i.State == IssueState.Open ? "" : i.State == IssueState.Accepted ? ", accepted" : ", ignored"), i.Note, Delay(i.ReceivedAt, i.At));
            });
        }
        else
        {
            var punches = db.Punches.AsNoTracking().Where(p => p.At >= from && p.At < to);
            if (c.HasPeople || c.Units.Length > 0) punches = punches.Where(p => allowed.Contains(p.EmployeeId));
            punches = c.Show switch
            {
                "waiting" => punches.Where(p => p.State == PunchState.Waiting), "refused" => punches.Where(p => p.State == PunchState.Refused || p.State == PunchState.Removed), "phone" => punches.Where(p => p.Source == PunchSource.Phone),
                "manual" => punches.Where(p => p.Source == PunchSource.Manual), "all" => punches, _ => punches.Where(p => p.State == PunchState.Counted),
            };
            var list = await punches.OrderBy(p => p.At).ThenBy(p => p.Id).Select(p => new { p.EmployeeId, p.At, p.Day, p.Direction, p.TerminalId, p.Source, p.Verified, p.State, p.Note, p.ReceivedAt }).ToListAsync();
            var people = await desk.People(list.Select(p => p.EmployeeId));
            rows = list.ConvertAll(p => new Row(people[p.EmployeeId], people[p.EmployeeId].DeviceNo, desk.UnitName(people[p.EmployeeId].UnitId), p.At, p.Day, p.Direction, Terminal(p.TerminalId), SourceName(p.Source), p.Verified == VerifiedBy.Unknown ? "" : p.Verified == VerifiedBy.Pin ? "PIN" : p.Verified.ToString(),
                p.State switch { PunchState.Counted => "Counts", PunchState.Waiting => "Waits for a decision", PunchState.Refused => "Refused", _ => "Removed" }, p.Note, Delay(p.ReceivedAt, p.At)));
        }
        return new Found<Row>(rows)
        {
            Figures = [new("Punches", rows.Count, ReportCell.Number, null, null), new("People", rows.Select(r => r.P?.Id).OfType<int>().Distinct().Count(), ReportCell.Number, null, null), new("Terminals", rows.Select(r => r.Terminal).OfType<string>().Distinct().Count(), ReportCell.Number, null, null),
                new("Arrived late", rows.Count(r => r.Delay > 60), ReportCell.Number, "late", "more than an hour")],
        };
    }
}

/// <summary>Who changed which punch, from what to what, and why.</summary>
internal sealed class CorrectionReport : Report<CorrectionReport.Row>
{
    internal sealed record Row(Person P, string Unit, DateOnly Date, CorrectionAction Action, DateTime? Old, DateTime? New, string Reason, string By, DateTime When, bool Asked);

    protected override int? PersonOf(Row x) => x.P.Id;
    protected override DateOnly? DateOf(Row x) => x.Date;
    private static string Name(CorrectionAction a) => a switch { CorrectionAction.Added => "Added", CorrectionAction.Moved => "Moved", _ => "Removed" };
    protected override IReadOnlyList<Grouping<Row>> Groupings { get; } = [Shared.Text<Row>("by", "Corrected by", x => x.By), Shared.ByPerson<Row>(x => x.P), Shared.ByDate<Row>(x => x.Date), Shared.ByUnit<Row>(x => x.Unit), .. Shared.BySorts<Row>(x => x.P), Shared.Text<Row>("reason", "Reason", x => x.Reason)];
    protected override IReadOnlyList<Col<Row>> Cols { get; } =
    [
        new("date", "Day", ReportCell.Date, x => x.Date, 104) { Pin = true }, Shared.Name<Row>(x => x.P), Shared.EmpNo<Row>(x => x.P), Shared.Unit<Row>(x => x.Unit), .. Shared.Sorts<Row>(x => x.P),
        new("action", "What", ReportCell.Text, x => Name(x.Action), 90), new("old", "Before", ReportCell.Time, x => x.Old, 76), new("new", "After", ReportCell.Time, x => x.New, 76), new("reason", "Reason", ReportCell.Text, x => x.Reason, 240),
        new("by", "Corrected by", ReportCell.Text, x => x.By, 150), new("when", "On", ReportCell.Moment, x => x.When, 158), new("asked", "From a request", ReportCell.YesNo, x => x.Asked ? true : null, 120) { On = false, Help = "The person asked for it and it was approved." },
    ];

    protected override async Task<Found<Row>> Find(Desk desk, Choices c)
    {
        var q = desk.Db.Corrections.AsNoTracking().Where(x => x.Date >= c.From && x.Date <= c.To);
        if (c.HasPeople || c.Units.Length > 0) { var allowed = (await desk.Employees(c)).Select(e => e.Id); q = q.Where(x => allowed.Contains(x.EmployeeId)); }
        q = c.Show switch { "added" => q.Where(x => x.Action == CorrectionAction.Added), "moved" => q.Where(x => x.Action == CorrectionAction.Moved), "removed" => q.Where(x => x.Action == CorrectionAction.Removed), _ => q };
        var list = await q.OrderBy(x => x.Date).ThenBy(x => x.Id).Select(x => new { x.EmployeeId, x.Date, x.Action, x.OldAt, x.NewAt, x.Reason, By = x.CreatedBy!.DisplayName, x.CreatedAt, x.RequestId }).ToListAsync();
        var people = await desk.People(list.Select(x => x.EmployeeId));
        var rows = list.ConvertAll(x => new Row(people[x.EmployeeId], desk.UnitName(people[x.EmployeeId].UnitId), x.Date, x.Action, x.OldAt, x.NewAt, x.Reason, x.By ?? "FaceMarq", desk.Clock.ToLocal(x.CreatedAt), x.RequestId != null));
        return new Found<Row>(rows)
        {
            Figures = [new("Corrections", rows.Count, ReportCell.Number, null, null), new("Punches added", rows.Count(r => r.Action == CorrectionAction.Added), ReportCell.Number, null, null), new("Moved", rows.Count(r => r.Action == CorrectionAction.Moved), ReportCell.Number, null, null),
                new("Removed", rows.Count(r => r.Action == CorrectionAction.Removed), ReportCell.Number, null, null), new("People", rows.Select(r => r.P.Id).Distinct().Count(), ReportCell.Number, null, null)],
        };
    }
}

/// <summary>Leave, duty and other requests that touch the period.</summary>
internal sealed class RequestReport : Report<RequestReport.Row>
{
    internal sealed record Row(Person P, string Unit, RequestKind Kind, string What, DateOnly From, DateOnly To, decimal Booked, RequestState State, string Reason, DateTime Asked, string? By, DateTime? Decided);

    protected override int? PersonOf(Row x) => x.P.Id;
    protected override DateOnly? DateOf(Row x) => x.From;
    private static string Name(RequestState s) => s switch { RequestState.Waiting => "Waiting", RequestState.SentBack => "Sent back", RequestState.Approved => "Approved", RequestState.Rejected => "Rejected", RequestState.Withdrawn => "Withdrawn", _ => "Revoked" };
    protected override IReadOnlyList<Grouping<Row>> Groupings { get; } = [Shared.Text<Row>("what", "Kind", x => x.What), Shared.Text<Row>("state", "State", x => Name(x.State)), Shared.ByPerson<Row>(x => x.P), Shared.ByUnit<Row>(x => x.Unit), .. Shared.BySorts<Row>(x => x.P)];
    protected override IReadOnlyList<Col<Row>> Cols { get; } =
    [
        Shared.Name<Row>(x => x.P), Shared.EmpNo<Row>(x => x.P), Shared.Unit<Row>(x => x.Unit), .. Shared.Sorts<Row>(x => x.P), new("what", "Kind", ReportCell.Text, x => x.What, 150), new("from", "From", ReportCell.Date, x => x.From, 108), new("to", "To", ReportCell.Date, x => x.To, 108),
        new("booked", "Leave days", ReportCell.Days, x => x.Booked > 0 ? x.Booked : null, 92) { Sum = true, Help = "Days of leave this request took in the period. Weekly offs and holidays are not taken off the balance." }, new("state", "State", ReportCell.Text, x => Name(x.State), 100), new("reason", "Reason", ReportCell.Text, x => x.Reason, 240),
        new("asked", "Asked on", ReportCell.Moment, x => x.Asked, 158) { On = false }, new("by", "Decided by", ReportCell.Text, x => x.By, 150), new("decided", "Decided on", ReportCell.Moment, x => x.Decided, 158) { On = false },
        new("wait", "Days to decide", ReportCell.Number, x => x.Decided is { } d ? (d.Date - x.Asked.Date).Days : null, 112) { On = false, Help = "Between asking and the last decision" },
    ];

    protected override async Task<Found<Row>> Find(Desk desk, Choices c)
    {
        var db = desk.Db;
        var q = db.Requests.AsNoTracking().Where(r => r.FirstDay <= c.To && r.LastDay >= c.From);
        if (c.HasPeople || c.Units.Length > 0) { var allowed = (await desk.Employees(c)).Select(e => e.Id); q = q.Where(r => allowed.Contains(r.EmployeeId)); }
        q = c.Show switch
        {
            "waiting" => q.Where(r => r.State == RequestState.Waiting || r.State == RequestState.SentBack), "approved" => q.Where(r => r.State == RequestState.Approved), "refused" => q.Where(r => r.State == RequestState.Rejected || r.State == RequestState.Revoked || r.State == RequestState.Withdrawn),
            "leave" => q.Where(r => r.Kind == RequestKind.Leave && r.State == RequestState.Approved), "duty" => q.Where(r => r.Kind == RequestKind.Duty && r.State == RequestState.Approved), _ => q,
        };
        var list = await q.OrderBy(r => r.FirstDay).ThenBy(r => r.Id).Select(r => new
        {
            r.EmployeeId, r.Kind, Leave = r.LeaveType!.Name, r.HalfDay, r.FirstDay, r.LastDay, r.State, r.Reason, r.CreatedAt, r.DecidedAt, Booked = db.DayAllowances.Where(a => a.RequestId == r.Id && a.Date >= c.From && a.Date <= c.To).Sum(a => a.LeaveDays),
            By = r.DecidedAt == null ? null : r.Steps.OrderByDescending(s => s.Id).Select(s => s.User!.DisplayName).FirstOrDefault(),
        }).ToListAsync();
        var people = await desk.People(list.Select(r => r.EmployeeId));
        var rows = list.ConvertAll(r => new Row(people[r.EmployeeId], desk.UnitName(people[r.EmployeeId].UnitId), r.Kind, r.Kind switch
        {
            RequestKind.Leave => (r.Leave ?? "Leave") + (r.HalfDay ? ", half day" : ""), RequestKind.MissedPunch => "Missed punch", RequestKind.LateOrEarly => "Late or early", RequestKind.Duty => "Duty elsewhere", _ => "Other shift",
        }, r.FirstDay, r.LastDay, r.Booked, r.State, r.Reason, desk.Clock.ToLocal(r.CreatedAt), r.By, r.DecidedAt is { } d ? desk.Clock.ToLocal(d) : null));
        return new Found<Row>(rows)
        {
            Figures = [new("Requests", rows.Count, ReportCell.Number, null, null), new("Waiting", rows.Count(r => r.State is RequestState.Waiting or RequestState.SentBack), ReportCell.Number, "late", null), new("Approved", rows.Count(r => r.State == RequestState.Approved), ReportCell.Number, "ok", null),
                new("Leave days", rows.Sum(r => r.Booked), ReportCell.Days, "leave", null), new("People", rows.Select(r => r.P.Id).Distinct().Count(), ReportCell.Number, null, null)],
        };
    }
}
