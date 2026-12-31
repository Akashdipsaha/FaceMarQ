using FaceMarq.Reports.Api;

namespace FaceMarq.Reports;

/// <summary>Everybody, with what is known about them today.</summary>
internal sealed class PeopleReport : Report<PeopleReport.Row>
{
    internal sealed class Row
    {
        public required Person P { get; init; }
        public string Unit { get; init; } = "";
        public string? Shift { get; init; }
        public string? Rest { get; init; }
        public Gender? Gender { get; init; }
        public DateOnly? Birth { get; init; }
        public string? Phone { get; init; }
        public string? Email { get; init; }
        public bool ByPhone { get; init; }
        public EmployeeState State { get; init; }
        public LeavingReason? Reason { get; init; }
        public EmployeePrivate? Private { get; init; }
        public int? Service { get; init; }
    }

    protected override int? PersonOf(Row x) => x.P.Id;
    protected override IReadOnlyList<Grouping<Row>> Groupings { get; } = [Shared.ByUnit<Row>(x => x.Unit), .. Shared.BySorts<Row>(x => x.P), Shared.Text<Row>("shift", "Shift", x => x.Shift)];
    protected override IReadOnlyList<Col<Row>> Cols { get; } =
    [
        Shared.Name<Row>(x => x.P), Shared.EmpNo<Row>(x => x.P), new("number", "Terminal No", ReportCell.Text, x => x.P.DeviceNo?.ToString(), 100) { Help = "The number terminals know the person by" }, new("card", "Card", ReportCell.Text, x => x.P.CardNo, 100) { On = false },
        Shared.Unit<Row>(x => x.Unit), .. Shared.Sorts<Row>(x => x.P).Select(c => c.Key is "designation" or "category" ? c with { On = true } : c), new("shift", "Shift", ReportCell.Text, x => x.Shift, 120) { Help = "What the working rules of today say" },
        new("rest", "Weekly off", ReportCell.Text, x => x.Rest, 120) { On = false }, new("joined", "Joined", ReportCell.Date, x => x.P.JoinDate, 108), new("service", "Years", ReportCell.Days, x => x.Service is { } m ? Math.Round(m / 12m, 1) : null, 66) { Help = "Years since joining" },
        new("gender", "Gender", ReportCell.Text, x => x.Gender?.ToString(), 80) { On = false }, new("birth", "Born", ReportCell.Date, x => x.Birth, 108) { On = false }, new("phone", "Phone", ReportCell.Text, x => x.Phone, 130) { On = false }, new("email", "E-mail", ReportCell.Text, x => x.Email, 190) { On = false },
        new("byPhone", "Phone punch", ReportCell.YesNo, x => x.ByPhone ? true : null, 104) { On = false, Help = "May punch with their own phone" },
        Private("father", "Father's name", x => x.FatherName, 160), Private("pf", "PF No", x => x.PfNo, 150), Private("esi", "ESI No", x => x.EsiNo, 130), Private("uan", "UAN", x => x.Uan, 130),
        new("left", "Left on", ReportCell.Date, x => x.P.LeftOn, 108) { On = false }, new("reason", "Reason", ReportCell.Text, x => x.Reason is { } r ? MoveReport.Reason(r) : null, 130) { On = false },
    ];
    private static Col<Row> Private(string key, string head, Func<EmployeePrivate, string?> of, int width) => new(key, head, ReportCell.Text, x => x.Private is { } p ? of(p) : null, width) { On = false, Needs = Permissions.PeoplePrivate };

    protected override async Task<Found<Row>> Find(Desk desk, Choices c)
    {
        var today = desk.Clock.Today;
        var q = await desk.Employees(c);
        q = c.Show switch { "left" => q.Where(e => e.State == EmployeeState.Left), "all" => q, _ => q.Where(e => e.State == EmployeeState.Active) };
        var wantsPrivate = desk.Can(Permissions.PeoplePrivate) && c.Columns.Any(k => k is "father" or "pf" or "esi" or "uan");
        if (wantsPrivate) q = q.Include(e => e.Private);
        var list = await q.Include(e => e.Rules.Where(r => r.Since <= today)).ThenInclude(r => r.AutoGroup).ToListAsync();
        var people = await desk.People(list.Select(e => e.Id));
        var rows = list.Select(e =>
        {
            var rule = e.Rules.MaxBy(r => r.Since);
            return new Row
            {
                P = people[e.Id], Unit = desk.UnitName(e.UnitId), Gender = e.Gender, Birth = e.BirthDate, Phone = e.Phone, Email = e.Email, ByPhone = e.MayPunchByPhone, State = e.State, Reason = e.LeftReason, Private = e.Private,
                Shift = rule?.Mode switch { null => null, ShiftMode.Flexible => "Flexible", ShiftMode.Auto => rule.AutoGroup?.Name, _ => desk.Shifts.GetValueOrDefault(rule.ShiftId ?? 0)?.Code }, Rest = rule is null ? null : MoveReport.RestWords(rule.Rest),
                Service = e.JoinDate is { } j ? MoveReport.Months(j, e.LeftOn ?? today) : null,
            };
        }).OrderBy(r => r.P.Order).ToList();
        return new Found<Row>(rows)
        {
            Figures = [new("People", rows.Count, ReportCell.Number, null, null), new("Units", rows.Select(r => r.Unit).Distinct().Count(), ReportCell.Number, null, null), new("Departments", rows.Select(r => r.P.Department).OfType<string>().Distinct().Count(), ReportCell.Number, null, null),
                new("Without a shift", rows.Count(r => r.Shift is null && r.State == EmployeeState.Active), ReportCell.Number, "miss", null)],
        };
    }
}

/// <summary>Who joined, left or came back.</summary>
internal sealed class MoveReport : Report<MoveReport.Row>
{
    internal enum What { Joined, Left, Returned }
    internal sealed record Row(Person P, string Unit, What Kind, DateOnly Date, string? Reason, int? Service, string? Note);

    protected override int? PersonOf(Row x) => x.P.Id;
    protected override DateOnly? DateOf(Row x) => x.Date;
    protected override IReadOnlyList<Grouping<Row>> Groupings { get; } = [new("what", "What", x => ((int)x.Kind, x.Kind.ToString())), Shared.ByUnit<Row>(x => x.Unit), .. Shared.BySorts<Row>(x => x.P), Shared.Text<Row>("reason", "Reason", x => x.Reason)];
    protected override IReadOnlyList<Col<Row>> Cols { get; } =
    [
        new("date", "Date", ReportCell.Date, x => x.Date, 104) { Pin = true }, Shared.Name<Row>(x => x.P), Shared.EmpNo<Row>(x => x.P), new("what", "What", ReportCell.Text, x => x.Kind.ToString(), 92), Shared.Unit<Row>(x => x.Unit), .. Shared.Sorts<Row>(x => x.P).Select(c => c.Key == "designation" ? c with { On = true } : c),
        new("reason", "Reason", ReportCell.Text, x => x.Reason, 140), new("service", "Years with us", ReportCell.Days, x => x.Service is { } m ? Math.Round(m / 12m, 1) : null, 104) { Help = "From joining to leaving" }, new("note", "Note", ReportCell.Text, x => x.Note, 220) { On = false },
    ];

    public static string Reason(LeavingReason r) => r switch { LeavingReason.VoluntaryRetirement => "Voluntary retirement", LeavingReason.ContractEnded => "Contract ended", LeavingReason.ValidityOver => "Validity over", _ => r.ToString() };
    public static int Months(DateOnly from, DateOnly to) => Math.Max(0, (to.Year - from.Year) * 12 + to.Month - from.Month - (to.Day < from.Day ? 1 : 0));
    private static readonly string[] Weekdays = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];
    /// <summary>"7;2:6;4:6" is "Sun, 2nd Sat, 4th Sat".</summary>
    public static string RestWords(string rest) => string.Join(", ", rest.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split(':') switch
    {
        [var d] when int.TryParse(d, out var n) && n is >= 1 and <= 7 => Weekdays[n - 1],
        [var w, var d] when int.TryParse(d, out var n) && n is >= 1 and <= 7 => $"{w}{w switch { "1" => "st", "2" => "nd", "3" => "rd", _ => "th" }} {Weekdays[n - 1]}",
        _ => p,
    }));

    protected override async Task<Found<Row>> Find(Desk desk, Choices c)
    {
        var people = await desk.Employees(c);
        var ids = people.Select(e => e.Id);
        List<(int Id, What Kind, DateOnly Date, string? Reason, string? Note)> list = [];
        if (c.Show is "all" or "joined")
        {
            list.AddRange((await people.Where(e => e.JoinDate >= c.From && e.JoinDate <= c.To).Select(e => new { e.Id, e.JoinDate }).ToListAsync()).Select(e => (e.Id, What.Joined, e.JoinDate!.Value, (string?)null, (string?)null)));
            list.AddRange((await desk.Db.Leavings.AsNoTracking().Where(l => l.ReturnedOn >= c.From && l.ReturnedOn <= c.To && ids.Contains(l.EmployeeId)).Select(l => new { l.EmployeeId, l.ReturnedOn }).ToListAsync()).Select(l => (l.EmployeeId, What.Returned, l.ReturnedOn!.Value, (string?)null, (string?)null)));
        }
        if (c.Show is "all" or "left")
            list.AddRange((await desk.Db.Leavings.AsNoTracking().Where(l => l.LeftOn >= c.From && l.LeftOn <= c.To && ids.Contains(l.EmployeeId)).Select(l => new { l.EmployeeId, l.LeftOn, l.Reason, l.Note }).ToListAsync()).Select(l => (l.EmployeeId, What.Left, l.LeftOn, (string?)Reason(l.Reason), l.Note)));
        var known = await desk.People(list.Select(l => l.Id));
        var rows = list.Select(l => { var p = known[l.Id]; return new Row(p, desk.UnitName(p.UnitId), l.Kind, l.Date, l.Reason, l.Kind == What.Left && p.JoinDate is { } j ? Months(j, l.Date) : null, l.Note); }).OrderBy(r => r.Date).ThenBy(r => r.P.Order).ToList();
        int Count(What w) => rows.Count(r => r.Kind == w);
        return new Found<Row>(rows)
        {
            Figures = [new("Joined", Count(What.Joined), ReportCell.Number, "ok", null), new("Left", Count(What.Left), ReportCell.Number, "absent", null), new("Came back", Count(What.Returned), ReportCell.Number, null, null), new("Difference", Count(What.Joined) + Count(What.Returned) - Count(What.Left), ReportCell.Number, null, "people")],
            Chart = Charts.ByDay("People who joined and who left", c, false, [new("Joined", "ok"), new("Left", "absent")], rows.Select(r => (r.Date, r.Kind == What.Left ? 1 : 0, 1m)), stacked: false),
        };
    }
}

/// <summary>Who cannot punch, or never does: no face, on no terminal, no punch.</summary>
internal sealed class CoverageReport : Report<CoverageReport.Row>
{
    internal sealed record Row(Person P, string Unit, bool HasFace, IReadOnlyList<string> Terminals, int NotThere, DateTime? LastPunch, int? Quiet, bool Phone, int Limit)
    {
        public string Missing => string.Join(", ", new[] { HasFace ? null : "No face", Terminals.Count > 0 || Phone ? null : "On no terminal", LastPunch is null ? "Never punched" : Quiet >= Limit ? $"No punch for {Quiet} days" : null }.OfType<string>());
    }

    protected override int? PersonOf(Row x) => x.P.Id;
    protected override IReadOnlyList<Grouping<Row>> Groupings { get; } = [Shared.ByUnit<Row>(x => x.Unit), .. Shared.BySorts<Row>(x => x.P), Shared.Text<Row>("missing", "What is missing", x => x.Missing == "" ? null : x.Missing)];
    protected override IReadOnlyList<Col<Row>> Cols { get; } =
    [
        Shared.Name<Row>(x => x.P), Shared.EmpNo<Row>(x => x.P), Shared.Unit<Row>(x => x.Unit), .. Shared.Sorts<Row>(x => x.P), new("missing", "What is missing", ReportCell.Text, x => x.Missing == "" ? "Nothing" : x.Missing, 250), new("face", "Face", ReportCell.YesNo, x => x.HasFace, 66) { Help = "A face is stored here or on a terminal." },
        new("terminals", "Terminals", ReportCell.Number, x => x.Terminals.Count, 88) { Help = "On how many terminals the person is" }, new("where", "Which ones", ReportCell.Text, x => string.Join(", ", x.Terminals), 220) { On = false }, new("wanted", "Not arrived yet", ReportCell.Number, x => x.NotThere > 0 ? x.NotThere : null, 112) { On = false, Help = "Terminals the person should be on and is not" },
        new("last", "Last punch", ReportCell.Moment, x => x.LastPunch, 158), new("quiet", "Days ago", ReportCell.Number, x => x.Quiet, 82), new("joined", "Joined", ReportCell.Date, x => x.P.JoinDate, 108) { On = false },
    ];

    protected override async Task<Found<Row>> Find(Desk desk, Choices c)
    {
        var db = desk.Db;
        var today = desk.Clock.Today;
        var quiet = Math.Max(1, c.Least);
        var q = (await desk.Employees(c)).Where(e => e.State == EmployeeState.Active);
        var list = await q.Select(e => new
        {
            e.Id, e.MayPunchByPhone, HasFace = e.Faces.Count != 0 || db.DeviceTemplates.Any(t => t.EmployeeId == e.Id) || db.TerminalPeople.Any(t => t.EmployeeId == e.Id && t.HasFace),
            Last = db.Punches.Where(p => p.EmployeeId == e.Id && p.State == PunchState.Counted).Max(p => (DateTime?)p.At),
        }).ToListAsync();
        var on = (await db.TerminalPeople.AsNoTracking().Where(t => t.Terminal!.RetiredAt == null && q.Any(e => e.Id == t.EmployeeId)).Select(t => new { t.EmployeeId, t.State, t.Terminal!.Name }).ToListAsync()).ToLookup(t => t.EmployeeId);
        var people = await desk.People(list.Select(e => e.Id));
        var all = list.Select(e => new Row(people[e.Id], desk.UnitName(people[e.Id].UnitId), e.HasFace, [.. on[e.Id].Where(t => t.State == OnTerminal.Present).Select(t => t.Name).Order()], on[e.Id].Count(t => t.State is OnTerminal.Wanted or OnTerminal.Failed), e.Last,
            e.Last is { } l ? Math.Max(0, today.DayNumber - DateOnly.FromDateTime(l).DayNumber) : null, e.MayPunchByPhone, quiet)).OrderBy(r => r.P.Order).ToList();
        bool Silent(Row r) => r.Quiet is null || r.Quiet >= quiet;
        var rows = c.Show switch { "noface" => all.Where(r => !r.HasFace), "noterminal" => all.Where(r => r.Terminals.Count == 0 && !r.Phone), "nopunch" => all.Where(Silent), "everybody" => all, _ => all.Where(r => r.Missing != "") };
        return new Found<Row>([.. rows])
        {
            Figures = [new("People", all.Count, ReportCell.Number, null, null), new("No face", all.Count(r => !r.HasFace), ReportCell.Number, "miss", null), new("On no terminal", all.Count(r => r.Terminals.Count == 0 && !r.Phone), ReportCell.Number, "miss", null),
                new("Never punched", all.Count(r => r.LastPunch is null), ReportCell.Number, "absent", null), new($"No punch for {quiet} days", all.Count(Silent), ReportCell.Number, "late", null)],
        };
    }
}

/// <summary>Every terminal: is it there, who is on it, what did it send.</summary>
internal sealed class TerminalReport : Report<TerminalReport.Row>
{
    internal sealed record Row(Terminal T, string Unit, string State, DateTime? Seen, int People, int Faces, int Punches, int Refused, int Waiting, int Failed);

    protected override int? PersonOf(Row x) => null;
    protected override IReadOnlyList<Grouping<Row>> Groupings { get; } = [Shared.ByUnit<Row>(x => x.Unit), Shared.Text<Row>("state", "State", x => x.State)];
    protected override IReadOnlyList<Col<Row>> Cols { get; } =
    [
        new("name", "Terminal", ReportCell.Text, x => x.T.Name, 190) { Pin = true }, new("unit", "Unit", ReportCell.Text, x => x.Unit, 150), new("model", "Model", ReportCell.Text, x => x.T.Family == TerminalFamily.Kiosk ? x.T.Model ?? "FaceMarQ terminal" : x.T.Model, 110), new("serial", "Serial No", ReportCell.Text, x => x.T.Serial, 170) { On = false },
        new("state", "State", ReportCell.Text, x => x.State, 100), new("seen", "Last contact", ReportCell.Moment, x => x.Seen, 158), new("people", "People on it", ReportCell.Number, x => x.People, 102) { Help = "People of your units who are on this terminal" }, new("faces", "With a face", ReportCell.Number, x => x.Faces, 96),
        new("punches", "Punches", ReportCell.Number, x => x.Punches, 84) { Sum = true, Help = "Punches in the period that count" }, new("refused", "Not counted", ReportCell.Number, x => x.Refused, 100) { Sum = true, Help = "Unknown, blocked or not recognised, in the period" },
        new("waiting", "Jobs waiting", ReportCell.Number, x => x.Waiting, 104) { Sum = true }, new("failed", "Jobs failed", ReportCell.Number, x => x.Failed, 94) { Sum = true, Help = "Jobs that failed in the period" }, new("last", "Last punch", ReportCell.Moment, x => x.T.LastPunchAt, 158) { On = false },
    ];

    protected override async Task<Found<Row>> Find(Desk desk, Choices c)
    {
        var db = desk.Db;
        var (from, to) = (c.From.ToDateTime(default), c.To.AddDays(1).ToDateTime(default));
        var (begin, end) = (desk.Clock.ToUtc(from), desk.Clock.ToUtc(to));
        var quiet = desk.Clock.Utc.AddMinutes(-desk.Settings.Int("terminals.quiet"));
        var q = db.Terminals.AsNoTracking();
        q = c.Show == "all" ? q : q.Where(t => t.RetiredAt == null);
        if (await c.UnitsBelow(db) is { } units) q = q.Where(t => units.Contains(t.UnitId));
        var list = await q.Include(t => t.Unit).ToListAsync();
        var on = await db.TerminalPeople.Where(p => p.State == OnTerminal.Present).GroupBy(p => p.TerminalId).Select(g => new { g.Key, All = g.Count(), Faces = g.Count(p => p.HasFace) }).ToDictionaryAsync(g => g.Key);
        var punches = await db.Punches.Where(p => p.At >= from && p.At < to && p.State == PunchState.Counted && p.TerminalId != null).GroupBy(p => p.TerminalId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
        var issues = await db.PunchIssues.Where(p => p.At >= from && p.At < to && p.TerminalId != null).GroupBy(p => p.TerminalId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
        var jobs = await db.TerminalJobs.Where(j => j.State == JobState.Waiting || j.State == JobState.Sent || j.State == JobState.Failed && j.CreatedAt >= begin && j.CreatedAt < end).GroupBy(j => j.TerminalId).Select(g => new { g.Key, Failed = g.Count(j => j.State == JobState.Failed), All = g.Count() }).ToDictionaryAsync(g => g.Key);
        var rows = list.Select(t => new Row(t, t.Unit?.Name ?? desk.UnitName(t.UnitId), t.RetiredAt is not null ? "Retired" : t.LastSeen is null ? "Never called" : t.LastSeen < quiet ? "Offline" : "Online", t.LastSeen is { } s ? desk.Clock.ToLocal(s) : null,
            on.GetValueOrDefault(t.Id)?.All ?? 0, on.GetValueOrDefault(t.Id)?.Faces ?? 0, punches.GetValueOrDefault(t.Id), issues.GetValueOrDefault(t.Id), jobs.TryGetValue(t.Id, out var j) ? j.All - j.Failed : 0, j?.Failed ?? 0))
            .Where(r => c.Show != "trouble" || r.State != "Online" || r.Failed > 0).OrderBy(r => r.Unit, Order.Text).ThenBy(r => r.T.Name, Order.Text).ToList();
        return new Found<Row>(rows)
        {
            Figures = [new("Terminals", rows.Count, ReportCell.Number, null, null), new("Online", rows.Count(r => r.State == "Online"), ReportCell.Number, "ok", null), new("Offline", rows.Count(r => r.State is "Offline" or "Never called"), ReportCell.Number, "absent", null),
                new("Punches", rows.Sum(r => r.Punches), ReportCell.Number, null, null), new("Not counted", rows.Sum(r => r.Refused), ReportCell.Number, "miss", null)],
        };
    }
}
