using System.Text;
using ClosedXML.Excel;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using FaceMarq.Core.Attendance;
using FaceMarq.Data;
using FaceMarq.Reports;
using FaceMarq.Reports.Api;

namespace FaceMarq.Tests;

/// <summary>What reports count, checked against sums made by hand. All people and days are made up.</summary>
public class ReportsTests
{
    private const int Casual = 7, Unpaid = 8;
    private static readonly DateOnly Monday = new(2031, 3, 3);
    private static readonly DateOnly Later = Monday.AddDays(60);

    private static Fact Day(int offset, DayCode code, string symbol, decimal pay, int? work = null, int overtime = 0, int late = 0, int early = 0, bool rest = false, bool holiday = false, decimal leave = 0, int? type = null, bool excused = false, bool corrected = false, int punches = 2)
    {
        var date = Monday.AddDays(offset);
        var here = code is DayCode.Present or DayCode.HalfDay or DayCode.OnePunch;
        return new Fact(1, date, 1, 1, 1, rest, holiday, type, leave, here ? date.ToDateTime(new TimeOnly(9, 0)) : null, here ? date.ToDateTime(new TimeOnly(18, 0)) : null, here ? code == DayCode.OnePunch ? 1 : punches : 0, late, early, excused, 0, overtime, work, overtime, code, pay, symbol, corrected);
    }

    /// <summary>
    /// Fourteen days: 5 plain, 1 late by 20, 1 early by 35, 1 with one punch, 1 absent, 1 casual leave, 1 half day with half a day of unpaid leave,
    /// 1 weekly off, 1 weekly off worked for 4 hours, 1 holiday.
    /// </summary>
    private static List<Fact> TwoWeeks =>
    [
        Day(0, DayCode.Present, "P", 1, 540, 60), Day(1, DayCode.Present, "P", 1, 480), Day(2, DayCode.Present, "P", 1, 485), Day(3, DayCode.Present, "Lt", 1, 460, late: 20), Day(4, DayCode.Present, "EE", 1, 445, early: 35), Day(5, DayCode.OnePunch, "PX", 0),
        Day(6, DayCode.Absent, "WO", 1, rest: true), Day(7, DayCode.Absent, "A", 0), Day(8, DayCode.Absent, "CL", 1, leave: 1, type: Casual), Day(9, DayCode.HalfDay, "HD", 0.5m, 250, leave: 0.5m, type: Unpaid), Day(10, DayCode.Present, "P", 1, 480), Day(11, DayCode.Present, "P", 1, 500, 15),
        Day(12, DayCode.Absent, "HO", 1, holiday: true), Day(13, DayCode.Present, "WOP", 1, 240, 240, rest: true),
    ];
    private static Tally Sum(IEnumerable<Fact> days, DateOnly? today = null) => days.Aggregate(new Tally(), (t, f) => t.Add(f, f.LeaveType == Casual, today ?? Later));

    [Fact]
    public void Every_day_stands_in_one_group_and_the_groups_add_up()
    {
        var t = Sum(TwoWeeks);
        Assert.Equal((14m, 8.5m, 1m, 1m, 1m, 1m, 1.5m, 0m), (t.Days, t.Present, t.Single, t.Absent, t.Rest, t.Holiday, t.Leave, t.Duty));
        Assert.Equal((1m, 0m, 1m), (t.WorkedRest, t.WorkedHoliday, t.HalfDays));
        Assert.True(t.AddsUp);
    }

    [Fact]
    public void Paid_and_unpaid_days_make_up_the_month()
    {
        var t = Sum(TwoWeeks);
        // 14 days, less one punch, one absence and half a day of unpaid leave
        Assert.Equal((11.5m, 2.5m, 1m), (t.Paid, t.Unpaid, t.PaidLeave));
        Assert.Equal((1m, 0.5m), (t.LeaveByType[Casual], t.LeaveByType[Unpaid]));
    }

    [Fact]
    public void Hours_and_overtime_are_added_by_kind_of_day()
    {
        var t = Sum(TwoWeeks);
        Assert.Equal(540 + 480 + 485 + 460 + 445 + 250 + 480 + 500 + 240, t.Work);
        Assert.Equal(9, t.DaysWithHours);
        Assert.Equal((75, 240, 0, 315), (t.NormalOvertime, t.RestOvertime, t.HolidayOvertime, t.Overtime));
        Assert.Equal(30, Sum([Day(0, DayCode.Present, "HOP", 1, 300, 30, rest: true, holiday: true)]).HolidayOvertime);
    }

    [Fact]
    public void Approved_lateness_does_not_count()
    {
        var t = Sum([.. TwoWeeks, Day(14, DayCode.Present, "P", 1, 400, late: 50, early: 10, excused: true)]);
        Assert.Equal((1, 20, 1, 35), (t.LateDays, t.LateMinutes, t.EarlyDays, t.EarlyMinutes));
    }

    [Fact]
    public void Nobody_is_absent_today_before_the_day_is_over()
    {
        var t = Sum([Day(0, DayCode.Absent, "A", 0), Day(1, DayCode.Absent, "A", 0)], Monday.AddDays(1));
        Assert.Equal((1m, 1m, 1m), (t.Absent, t.Open, t.Unpaid));
        Assert.True(t.AddsUp);
    }

    [Fact]
    public void Leave_on_a_worked_day_is_noticed() => Assert.False(Sum([Day(0, DayCode.Present, "P", 1, 480, leave: 1, type: Casual)]).AddsUp);

    [Fact]
    public void A_single_punch_has_no_way_out() { Assert.Null(TwoWeeks[5].Out); Assert.NotNull(TwoWeeks[5].In); Assert.NotNull(TwoWeeks[0].Out); }

    [Theory]
    [InlineData("present", 10)] // 8 worked days, the half day and the single punch
    [InlineData("absent", 1)]
    [InlineData("late", 1)]
    [InlineData("early", 1)]
    [InlineData("single", 1)]
    [InlineData("dayoff", 1)]
    [InlineData("leave", 2)]
    [InlineData("corrected", 0)]
    [InlineData("all", 14)]
    public void Daily_attendance_lists_what_was_asked_for(string show, int days) => Assert.Equal(days, TwoWeeks.Count(f => DailyReport.Fits(f, show, Later)));

    [Fact]
    public void Only_what_needs_a_look() => Assert.Equal([3, 4, 5, 7], TwoWeeks.Where(f => DailyReport.NeedsLook(f, Later)).Select(f => f.Date.DayNumber - Monday.DayNumber));

    /* ---------------------------------------------------------------- absence */

    private static Fact Gone(int offset) => Day(offset, DayCode.Absent, "A", 0);
    private static Fact Off(int offset) => Day(offset, DayCode.Absent, "WO", 0, rest: true);
    private static Fact Came(int offset) => Day(offset, DayCode.Present, "P", 1, 480);

    [Fact]
    public void An_absence_goes_on_over_a_weekly_off()
    {
        var a = Assert.Single(Absences.Of([Came(3), Gone(4), Gone(5), Off(6), Gone(7), Came(8)]));
        Assert.Equal((3, Monday.AddDays(4), Monday.AddDays(7), Monday.AddDays(3), Monday.AddDays(8)), (a.Days, a.From, a.To, a.LastSeen!.Value, a.Back!.Value));
    }

    [Fact]
    public void Leave_or_one_punch_ends_an_absence()
    {
        var found = Absences.Of([Gone(0), Day(1, DayCode.Absent, "CL", 1, leave: 1, type: Casual), Gone(2), Gone(3), Day(4, DayCode.OnePunch, "PX", 0), Gone(5)]);
        Assert.Equal([1, 2, 1], found.Select(a => a.Days));
        Assert.Equal(Monday.AddDays(1), found[0].Back);
        Assert.Null(found[2].Back);
        Assert.Null(found[0].LastSeen);
    }

    [Fact]
    public void A_hole_in_the_record_ends_an_absence_without_a_return() => Assert.Equal([(1, null), (2, null)], Absences.Of([Gone(0), Gone(4), Gone(5)]).Select(a => (a.Days, a.Back)));

    [Fact]
    public void Weekly_offs_alone_are_no_absence() => Assert.Empty(Absences.Of([Came(0), Off(1), Off(2), Came(3)]));

    /* ---------------------------------------------------------------- in and out */

    private static DateTime At(int hour, int minute) => Monday.ToDateTime(new TimeOnly(hour, minute));

    [Fact]
    public void Four_punches_are_two_visits_and_one_break()
    {
        var v = Visits.Of([At(9, 0), At(13, 0), At(13, 45), At(18, 0)]);
        Assert.Equal((2, 45), (v.Pairs.Count, v.Break));
        Assert.Equal((At(13, 45), (DateTime?)At(18, 0)), v.Pairs[1]);
    }

    [Fact]
    public void An_odd_punch_has_no_way_out()
    {
        var v = Visits.Of([At(9, 0), At(13, 0), At(14, 0)]);
        Assert.Equal((2, 60), (v.Pairs.Count, v.Break));
        Assert.Null(v.Pairs[1].Out);
        Assert.Equal((1, 0), (Visits.Of([At(9, 0)]).Pairs.Count, Visits.Of([At(9, 0)]).Break));
        Assert.Empty(Visits.Of([]).Pairs);
    }

    /* ---------------------------------------------------------------- headcount, overtime, joiners */

    [Fact]
    public void Headcount_expects_only_people_who_are_due()
    {
        var h = new HeadcountReport.Heads();
        foreach (var f in TwoWeeks) h.Add(f, Later);
        // the half day with half a day of leave is expected and came; full leave, both offs and the holiday are not expected
        Assert.Equal((14, 10, 9, 1, 1, 1, 2, 0), (h.All, h.Due, h.Came, h.Extra, h.Absent, h.Away, h.Off, h.Open));
        Assert.Equal(1, new HeadcountReport.Heads().Add(Gone(0), Monday).Open);
        Assert.Equal(3.3m, HeadcountReport.PerDay(10, 3));
    }

    [Fact]
    public void Overtime_knows_the_kind_of_day()
    {
        Assert.Equal("Working day", OvertimeReport.KindOf(TwoWeeks[0]));
        Assert.Equal("Weekly off", OvertimeReport.KindOf(TwoWeeks[13]));
        Assert.Equal("Holiday", OvertimeReport.KindOf(Day(0, DayCode.Present, "HOP", 1, rest: true, holiday: true)));
    }

    [Fact]
    public void Service_is_counted_in_full_months()
    {
        Assert.Equal(23, MoveReport.Months(new(2029, 4, 15), new(2031, 4, 14)));
        Assert.Equal(24, MoveReport.Months(new(2029, 4, 15), new(2031, 4, 15)));
        Assert.Equal(0, MoveReport.Months(new(2031, 4, 15), new(2030, 1, 1)));
        Assert.Equal("Sun, 2nd Sat, 4th Sat", MoveReport.RestWords("7;2:6;4:6"));
    }

    /* ---------------------------------------------------------------- symbols */

    [Fact]
    public void Symbol_sets_print_the_same_days_in_their_own_way()
    {
        string?[] Print(string set) => [.. TwoWeeks.Select(f => SymbolSets.Print(f, set, Later))];
        Assert.Equal(["P", "P", "P", "P", "EE", "PX", "WO", "A", "CL", "HD", "P", "P", "HO", "WOP"], Print(SymbolSets.Full));
        Assert.Equal(["P", "P", "P", "P", "P", "PX", "WO", "A", "CL", "HD", "P", "P", "HO", "P"], Print(SymbolSets.Plain));
        Assert.Equal(["1", "1", "1", "1", "1", "0", "1", "0", "1", "0.5", "1", "1", "1", "1"], Print(SymbolSets.Paid));
        // late is no mark of its own, also next to half a day of leave
        Assert.Equal(["P-CL", "EE", "EE-CL", "HD-CL", "L1"], new[] { "Lt-CL", "LE", "LE-CL", "HD-CL", "L1" }.Select(FaceMarq.Core.Attendance.Symbols.Shown));
        Assert.DoesNotContain(SymbolSets.Legend(SymbolSets.Full), l => l.Symbol is "Lt" or "LE");
        Assert.Null(SymbolSets.Print(Gone(0), SymbolSets.Full, Monday));
    }

    /* ---------------------------------------------------------------- periods and choices */

    [Theory]
    [InlineData("today", "2031-03-05", "2031-03-05")]
    [InlineData("yesterday", "2031-03-04", "2031-03-04")]
    [InlineData("thisWeek", "2031-03-03", "2031-03-05")]
    [InlineData("lastWeek", "2031-02-24", "2031-03-02")]
    [InlineData("last7", "2031-02-27", "2031-03-05")]
    [InlineData("thisMonth", "2031-03-01", "2031-03-05")]
    [InlineData("lastMonth", "2031-02-01", "2031-02-28")]
    [InlineData("last30", "2031-02-04", "2031-03-05")]
    public void Periods_move_with_the_calendar(string key, string from, string to) => Assert.Equal((DateOnly.Parse(from), DateOnly.Parse(to)), Periods.Of(key, new(2031, 3, 5))!.Value);

    private static ReportInfo Info(string key) => Catalogue.Find(key).Info(_ => true);

    [Fact]
    public void Choices_are_read_from_the_address()
    {
        var c = Choices.Read("?from=2031-02-01&to=2031-02-28&unit=3&unit=4&unit=x&show=late&least=15&sort=-late&group=unit&col=name&col=late", Info("late"), Monday);
        Assert.Equal((28, "late", 15, "late", true, "unit"), (c.DaysLong, c.Show, c.Least, c.Sort, c.Descending, c.Group));
        Assert.Equal([3, 4], c.Units);
        Assert.Equal(["name", "late"], c.Columns);
    }

    [Theory]
    [InlineData("from=2031-02-31")]
    [InlineData("from=2031-03-02&to=2031-03-01")]
    [InlineData("from=2031-04-01")]
    [InlineData("from=2030-01-01&to=2031-01-01")]
    public void Impossible_periods_are_refused(string query) => Assert.Equal("period", Assert.Throws<FaceMarq.Platform.Problem>(() => Choices.Read(query, Info("daily"), Monday)).Field);

    [Fact]
    public void Every_report_is_complete()
    {
        Assert.Equal(Catalogue.All.Count, Catalogue.All.Select(r => r.Key).Distinct().Count());
        Assert.All(Catalogue.All, r =>
        {
            var i = r.Info(_ => true);
            Assert.NotEmpty(i.Notes);
            Assert.Contains(i.Columns, c => c.On);
            Assert.Equal(i.Columns.Count, i.Columns.Select(c => c.Key).Distinct().Count());
            Assert.True(r.Period is null || Periods.Label(r.Period) is not null);
        });
        Assert.DoesNotContain(Catalogue.Find("people").Info(_ => false).Columns, c => c.Key == "pf");
    }

    /* ---------------------------------------------------------------- groups and totals */

    private sealed record Item(string Unit, string Name, int Minutes, decimal Days);
    private static readonly Col<Item>[] Cols =
    [
        new("name", "Name", ReportCell.Text, x => x.Name, 100) { Pin = true }, new("minutes", "Hours", ReportCell.Hours, x => x.Minutes, 80) { Sum = true }, new("days", "Days", ReportCell.Days, x => x.Days, 80) { Sum = true },
        new("average", "Average", ReportCell.Hours, x => x.Minutes, 80) { Total = rows => rows.Sum(r => r.Minutes) / rows.Count },
    ];
    private static readonly List<Item> Items = [new("River", "Bed 10", 600, 1), new("North", "Bed 9", 480, 0.5m), new("River", "Bed 9", 1500, 2.5m), new("North", "=1+1", 30, 0)];
    private static Sheet<Item> Make(string? sort = null, bool descending = false, bool group = true) => Sheet<Item>.Make([.. Items], Cols, Cols, group ? new("unit", "Unit", x => (x.Unit, x.Unit)) : null, sort, descending, _ => 1, _ => null);

    [Fact]
    public void Groups_have_their_own_totals_and_the_whole_is_their_sum()
    {
        var s = Make();
        Assert.Equal([("North", 0, 2), ("River", 2, 2)], s.Groups.Select(g => (g.Title, g.First, g.Count)));
        Assert.Equal([null, 510m, 0.5m, 255], s.Groups[0].Totals);
        Assert.Equal([null, 2100m, 3.5m, 1050], s.Groups[1].Totals);
        // the average of the whole is not the sum of the averages
        Assert.Equal([null, 2610m, 4m, 652], s.Totals!);
    }

    [Fact]
    public void Numbers_in_names_sort_as_numbers()
    {
        Assert.Equal(["=1+1", "Bed 9", "Bed 9", "Bed 10"], Enumerable.Range(0, 4).Select(i => (string)Make("name", group: false).Line(i).Cells[0]!));
        Assert.Equal([1500, 600, 480, 30], Enumerable.Range(0, 4).Select(i => (int)Make("minutes", true, false).Line(i).Cells[1]!));
    }

    /* ---------------------------------------------------------------- files */

    private static readonly Cover Cover = new("Bluewater & Sons <Textiles>", "Hours: A/B", "March 2031", ["Unit: River"], "Tester", new DateTime(2031, 4, 1, 8, 0, 0), [new("Hours", "Time at work")]);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Excel_files_are_valid_and_hold_real_numbers(bool grouped)
    {
        var bytes = Book.Excel(Make(group: grouped), Cover);
        using (var doc = SpreadsheetDocument.Open(new MemoryStream(bytes), false)) Assert.Empty(new OpenXmlValidator().Validate(doc, TestContext.Current.CancellationToken).Select(e => $"{e.Path?.XPath}: {e.Description}"));
        using var book = new XLWorkbook(new MemoryStream(bytes));
        var sheet = book.Worksheet(1);
        Assert.Equal("Hours: A/B", sheet.Cell("A1").GetString());
        Assert.StartsWith("Bluewater & Sons <Textiles>", sheet.Cell("A2").GetString());
        Assert.Equal((5, 1), (sheet.SheetView.SplitRow, sheet.SheetView.SplitColumn));
        Assert.Equal((XLPageOrientation.Portrait, 1), (sheet.PageSetup.PageOrientation, sheet.PageSetup.PagesWide));
        var total = sheet.RowsUsed().Single(r => r.Cell(1).GetString() == "Total");
        Assert.Equal((2610 / 1440d, 4d), (total.Cell(2).Value.GetUnifiedNumber(), total.Cell(3).Value.GetUnifiedNumber()));
        Assert.Equal("[h]:mm", total.Cell(2).Style.NumberFormat.Format);
        Assert.Equal(grouped ? 12 : 10, total.RowNumber());
        Assert.Equal("How this is counted", book.Worksheet(2).Name);
    }

    [Fact]
    public void Excel_keeps_times_dates_and_lines()
    {
        Col<int>[] cols = [new("d", "Day", ReportCell.Date, _ => new DateOnly(2031, 3, 3), 90), new("t", "Out", ReportCell.Time, _ => new DateTime(2031, 3, 4, 6, 5, 0), 90), new("l", "Cell", ReportCell.Lines, _ => "P\n09:00", 60), new("s", "Symbol", ReportCell.Symbol, _ => "Lt", 40), new("y", "Yes", ReportCell.YesNo, _ => true, 40), new("m", "Moment", ReportCell.Moment, _ => new DateTime(2031, 3, 4, 6, 5, 9), 90)];
        var bytes = Book.Excel(Sheet<int>.Make([1], cols, cols, null, null, false, _ => null, _ => null), Cover);
        using (var doc = SpreadsheetDocument.Open(new MemoryStream(bytes), false)) Assert.Empty(new OpenXmlValidator().Validate(doc, TestContext.Current.CancellationToken).Select(e => e.Description));
        using var book = new XLWorkbook(new MemoryStream(bytes));
        var row = book.Worksheet(1).Row(6);
        Assert.Equal(new DateTime(2031, 3, 3), Moment(row.Cell(1)));
        Assert.Equal((new DateTime(2031, 3, 4, 6, 5, 0), "06:05"), (Moment(row.Cell(2)), row.Cell(2).GetFormattedString()));
        Assert.Equal(("P\n09:00", "Lt", "Yes"), (row.Cell(3).GetString().ReplaceLineEndings("\n"), row.Cell(4).GetString(), row.Cell(5).GetString()));
        Assert.Equal(9, Moment(row.Cell(6)).Second);
        static DateTime Moment(IXLCell cell) => DateTime.FromOADate(cell.Value.GetUnifiedNumber());
    }

    [Fact]
    public void Csv_cannot_start_a_formula()
    {
        var lines = Encoding.UTF8.GetString(Book.Csv(Make())).TrimStart('\uFEFF').Split("\r\n");
        Assert.Equal("Group,Name,Hours,Days,Average", lines[0]);
        Assert.Contains("North,'=1+1,0:30,0,0:30", lines);
        Assert.Contains("River,Bed 9,25:00,2.5,25:00", lines);
        Assert.Equal(6, lines.Length);
    }

    /* ---------------------------------------------------------------- payroll */

    private static PayrollLayout Layout(bool decimals, params string[] fields) => new("x", "Test", PayrollRow.Person, [.. fields.Select(f => new PayrollColumn(f, f.ToUpperInvariant()))], true, decimals, 6, "comma", "dd/MM/yyyy", new Dictionary<string, string> { ["P"] = "1", ["CL"] = "L1" });
    private static PayLine Line => new(new PayPerson(new Person { Id = 1, EmpNo = "42", Name = "Test Person" }, "River", Sum(TwoWeeks), null, TwoWeeks.ToDictionary(f => f.Date.Day)), null, null, null, Direction.None, null);
    private static List<Col<PayLine>> Pay(PayrollLayout layout, bool secret = true) => PayFields.Columns(layout, PayFields.For(PayrollRow.Person, new(2031, 3, 1), [new LeaveType { Id = Casual, Code = "CL", Name = "Casual" }]), new(2031, 3, 1), _ => secret);

    [Fact]
    public void Payroll_columns_follow_the_layout()
    {
        var cols = Pay(Layout(true, "empNo", "paid", "work", "overtimeRest", $"leave:{Casual}", "gone"));
        Assert.Equal(["EMPNO", "PAID", "WORK", "OVERTIMEREST", "LEAVE:7"], cols.Select(c => c.Head));
        // 3,880 minutes are 64.67 hours, 240 minutes are 4
        Assert.Equal(["000042", 11.5m, 64.67m, 4m, 1m], cols.Select(c => c.Value(Line)));
        Assert.Equal(3880, Pay(Layout(false, "work"))[0].Value(Line));
    }

    [Fact]
    public void Letters_of_the_days_use_the_codes_of_the_layout()
    {
        var cols = Pay(Layout(false, "letters"));
        Assert.Equal(31, cols.Count);
        // the first of March has no record; the 3rd is present, the 6th late, the 11th casual leave
        Assert.Equal([null, "1", "Lt", "L1"], new[] { 0, 2, 5, 10 }.Select(i => cols[i].Value(Line)));
    }

    [Fact]
    public void Private_numbers_need_their_permission()
    {
        Assert.Single(Pay(Layout(false, "name", "uan"), false));
        Assert.Equal(2, Pay(Layout(false, "name", "uan")).Count);
    }

    [Theory]
    [InlineData("42", "000042")]
    [InlineData("1234567", "1234567")]
    [InlineData("NM42", "NM42")]
    [InlineData(null, null)]
    public void Employee_numbers_are_filled_with_zeros(string? number, string? filled) => Assert.Equal(filled, PayFields.Pad(number, 6));

    [Fact]
    public void People_who_joined_or_left_have_fewer_days()
    {
        DateOnly first = new(2031, 3, 1), last = new(2031, 3, 31);
        Assert.Equal(31, FaceMarq.Reports.Pay.Expected(first, last, null, null));
        Assert.Equal(22, FaceMarq.Reports.Pay.Expected(first, last, new(2031, 3, 10), null));
        Assert.Equal(6, FaceMarq.Reports.Pay.Expected(first, last, new(2031, 3, 10), new(2031, 3, 15)));
        Assert.Equal(0, FaceMarq.Reports.Pay.Expected(first, last, new(2031, 4, 2), null));
    }

    /* ---------------------------------------------------------------- sent by themselves */

    [Fact]
    public void Daily_reports_are_due_once_a_day()
    {
        var r = new Rhythm(null, 540);
        Assert.Equal(At(9, 0), r.Latest(At(9, 0)));
        Assert.Equal(At(9, 0).AddDays(-1), r.Latest(At(8, 59)));
        Assert.Equal(At(9, 0).AddDays(1), r.Next(At(9, 0)));
        Assert.Equal(At(9, 0), r.Next(At(8, 59)));
    }

    [Fact]
    public void Weekly_reports_wait_for_their_weekday()
    {
        var fridays = new Rhythm(5, 0);
        Assert.Equal(Monday.AddDays(-3).ToDateTime(default), fridays.Latest(At(12, 0)));
        Assert.Equal(Monday.AddDays(4).ToDateTime(default), fridays.Next(At(12, 0)));
    }

    [Fact]
    public void The_31st_is_the_last_day_of_a_short_month()
    {
        var r = new Rhythm(131, 480);
        Assert.Equal(new DateTime(2031, 2, 28, 8, 0, 0), r.Latest(new(2031, 3, 5, 0, 0, 0)));
        Assert.Equal(new DateTime(2031, 3, 31, 8, 0, 0), r.Next(new(2031, 3, 5, 0, 0, 0)));
        Assert.Equal(new DateTime(2032, 2, 29, 8, 0, 0), r.Next(new(2032, 2, 1, 0, 0, 0)));
    }

    [Fact]
    public void Waiting_grows_with_every_failure() => Assert.Equal([5, 15, 60, 60], new[] { 1, 2, 3, 9 }.Select(n => (int)Rhythm.Wait(n).TotalMinutes));

    [Theory]
    [InlineData("hr@bluewater.example", true)]
    [InlineData("HR Desk <hr@bluewater.example>", false)]
    [InlineData("hr@bluewater", false)]
    [InlineData("hr bluewater.example", false)]
    [InlineData("hr@blue\r\nwater.example", false)]
    public void Addresses_are_checked(string text, bool good) => Assert.Equal(good, SchedulePages.IsAddress(text));

    [Fact]
    public void A_plan_survives_being_kept()
    {
        var plan = new Plan("period=lastWeek&unit=2", "csv", new DateTimeOffset(2026, 3, 1, 8, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 3, 2, 8, 0, 0, TimeSpan.Zero), 2, new DateTimeOffset(2026, 3, 2, 8, 15, 0, TimeSpan.Zero));
        Assert.Equal(plan, Plan.Read(plan.Json()));
    }
}
