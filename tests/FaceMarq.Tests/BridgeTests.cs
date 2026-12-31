using FaceMarq.Bridge;
using FaceMarq.Core.Attendance;
using FaceMarq.Data;

namespace FaceMarq.Tests;

/// <summary>What the old system's codes mean, checked with made-up rows.</summary>
public class BridgeTests
{
    [Theory]
    [InlineData("            WO", null, "7")]
    [InlineData("          WOWO", null, "6;7")]
    [InlineData("            WO", "2:6;4:6;", "7;2:6;4:6")]
    [InlineData("            WO", "1:7;2:6,7;L:7;", "7;2:6")]
    [InlineData("GAGAGAGAGAGAWO", "3:;", "7")]
    [InlineData(null, "L:5;", "L:5")]
    [InlineData("--------------", null, "")]
    [InlineData(null, null, "")]
    public void Weekly_offs(string? weekdays, string? weeks, string expected) => Assert.Equal(expected, Mapping.Rest(weekdays, weeks).Offs);

    [Fact]
    public void The_blanks_before_a_weekly_off_are_read()
    {
        using var table = new System.Data.DataTable();
        (string Name, object Value)[] row = [("RuleOf", 1), ("ShiftType", 1), ("Shift", "A"), ("AltShiftWO", "            WO"), ("AltHoliday", DBNull.Value), ("NonShiftGroup", DBNull.Value), ("HolidayGroupID", DBNull.Value),
            ("CalculateWorkHour", 1), ("LateApplicable", true), ("ShiftEarlyAsExtra", false), ("SinglePunchAllowed", false), ("OverTimeApplicable", false)];
        foreach (var (name, value) in row) table.Columns.Add(name, value is DBNull ? typeof(string) : value.GetType());
        table.Rows.Add([.. row.Select(r => r.Value)]);
        using var reader = table.CreateDataReader();
        Assert.True(reader.Read());
        var rule = Importer.ReadRule(new OldRow(reader))!;
        Assert.Equal("7", Mapping.Rest(rule.Weekdays, rule.OtherOffs).Offs);
    }

    [Fact]
    public void Another_shift_on_a_weekday_is_reported() => Assert.Equal([(1, "M")], Mapping.Rest("M ----------WO", null).OtherShifts);

    [Fact]
    public void Unreadable_offs_are_not_guessed() => Assert.Throws<FormatException>(() => Mapping.Rest(null, "2:9;"));

    [Theory]
    [InlineData(1, ShiftMode.Fixed)]
    [InlineData(2, ShiftMode.Flexible)]
    [InlineData(3, ShiftMode.Auto)]
    [InlineData(null, ShiftMode.Fixed)]
    public void Shift_modes(int? old, ShiftMode expected) => Assert.Equal(expected, Mapping.Mode(old));

    [Theory]
    [InlineData(1, HoursMode.FirstInToLastOut)]
    [InlineData(2, HoursMode.EveryPair)]
    [InlineData(3, HoursMode.FirstToLastPunch)]
    public void Hours_modes(int old, HoursMode expected) => Assert.Equal(expected, Mapping.Hours(old));

    [Theory]
    [InlineData("P ", DayCode.Present, false, false, false)]
    [InlineData("AA  WO", DayCode.Absent, false, true, false)]
    [InlineData("PXHOWO", DayCode.OnePunch, true, true, false)]
    [InlineData("P         M4", DayCode.Present, false, false, true)]
    [InlineData("P           M1", DayCode.Present, false, false, true)]
    [InlineData("", DayCode.Absent, false, false, false)]
    public void Day_status(string old, DayCode code, bool holiday, bool rest, bool corrected) => Assert.Equal(new DayStatus(code, holiday, rest, corrected), Mapping.Status(old));

    [Fact]
    public void Times_after_midnight_belong_to_the_next_day()
    {
        var day = new DateOnly(2030, 5, 1);
        var night = new ShiftTimes(1, "C", 22 * 60, 6 * 60, null, null, 6 * 60);
        static TimeSpan T(int h, int m) => new(h, m, 0);
        Assert.Equal(new DayTimes(new(2030, 5, 1, 21, 50, 0), new(2030, 5, 2, 6, 5, 0), new(2030, 5, 2, 6, 5, 0)), Mapping.Times(day, T(21, 50), T(6, 5), T(6, 5), night));
        Assert.Equal(new DayTimes(new(2030, 5, 2, 0, 20, 0), new(2030, 5, 2, 6, 5, 0), new(2030, 5, 2, 6, 5, 0)), Mapping.Times(day, T(0, 20), T(6, 5), T(6, 5), night));
        Assert.Equal(new DayTimes(new(2030, 5, 1, 9, 0, 0), null, new(2030, 5, 1, 9, 0, 0)), Mapping.Times(day, T(9, 0), null, T(9, 0), null));
        Assert.Equal(new DayTimes(null, null, null), Mapping.Times(day, null, null, null, night));
    }

    [Fact]
    public void Every_query_only_looks()
    {
        Assert.True(OldQuery.All.Count > 25);
        Assert.All(OldQuery.All, q => Assert.Equal(q.Sql, OldQuery.Check(q.Sql)));
    }

    [Theory]
    [InlineData("delete from dbo.tblMOU with (nolock)")]
    [InlineData("select ID from dbo.tblMOU")]
    [InlineData("select ID into dbo.copy from dbo.tblMOU with (nolock)")]
    [InlineData("select ID from dbo.tblMOU with (nolock); drop table dbo.tblMOU")]
    [InlineData("select ID from dbo.tblMOU with (nolock) -- rest")]
    [InlineData("select ID from dbo.tblMOU with (tablockx)")]
    [InlineData("select ID from dbo.tblMOU with (nolock), dbo.tblMUser with (updlock)")]
    [InlineData("select ID from dbo.tblMOU with (nolock), dbo.tblMUser")]
    [InlineData("select a.ID from dbo.tblMOU a with (nolock) join dbo.tblMUser b on b.ID = a.ID")]
    [InlineData("select ID from dbo.tblMOU with (nolock) where OUName = 'x'")]
    [InlineData("exec dbo.spAnything")]
    [InlineData("select * from openrowset(x, y) with (nolock)")]
    [InlineData("with x as (select ID from dbo.tblMOU with (nolock)) update x set ID = 1")]
    [InlineData("select ID from other.dbo.tblMOU with (nolock)")]
    [InlineData("select ID from #temp with (nolock)")]
    public void Anything_else_is_refused(string sql) => Assert.Throws<InvalidOperationException>(() => OldQuery.Check(sql));

    [Fact]
    public void When_a_date_was_entered_twice_the_later_entry_counts()
    {
        static OldMove M(long id, int unit, int day, int made) => new(id, 1, unit, new(2030, 1, day), new(2030, 1, made), null);
        Assert.Equal([2L, 4L], Importer.Path([M(1, 10, 1, 1), M(2, 20, 1, 2), M(3, 20, 5, 5), M(4, 30, 9, 9)]).Select(m => m.Id));
    }

    [Fact]
    public void A_fully_ticked_branch_becomes_one_grant()
    {
        // 1 has 2 and 3, 3 has 4; 5 stands alone
        var children = new (int? Parent, int Id)[] { (null, 1), (1, 2), (1, 3), (3, 4), (null, 5) }.ToLookup(x => x.Parent, x => x.Id);
        static string Show(List<UserUnit> g) => string.Join(' ', g.Select(x => $"{x.UnitId}{(x.WithSubUnits ? "+" : "")}"));
        Assert.Equal("1+ 5", Show(Importer.Grants([1, 2, 3, 4, 5], children)));
        Assert.Equal("1 3+", Show(Importer.Grants([1, 3, 4], children)));
        Assert.Equal("2", Show(Importer.Grants([2], children)));
    }

    private const int India = 330;

    /// <summary>Forty days on two terminals: everybody comes about nine and goes about six.</summary>
    private static List<ClockMark> Usual()
    {
        List<ClockMark> marks = [];
        for (var day = 0; day < 40; day++)
            foreach (var hour in new[] { 9, 18 })
                for (var n = 0; n < 20; n++)
                {
                    var at = new DateTime(2030, 3, 1, hour, n * 2, 0).AddDays(day);
                    marks.Add(new(marks.Count + 1, 1 + n % 2, at, at.AddMinutes(-India).AddSeconds(3)));
                }
        return marks;
    }

    [Fact]
    public void A_right_clock_is_left_alone() => Assert.Empty(ClockFaults.Find(Usual(), India).Minutes);

    [Fact]
    public void A_slow_server_is_found_and_put_right()
    {
        // on day 20 the server and its terminals run 5 h 30 min behind; first a few punches that were taken before arrive "from the future"
        var marks = Usual();
        var start = 20 * 40;
        List<int> wrong = [];
        for (var i = start; i < start + 40; i++)
        {
            var real = marks[i].At;
            var slow = real.AddMinutes(-India);
            var before = i < start + 4;
            marks[i] = marks[i] with { At = before ? real : slow, Created = slow.AddMinutes(-India).AddSeconds(3) };
            if (!before) wrong.Add(i);
        }
        var (minutes, periods) = ClockFaults.Find(marks, India);
        Assert.Equal(wrong, minutes.Keys.Order());
        Assert.All(minutes.Values, m => Assert.Equal(India, m));
        Assert.Equal(36, periods.Sum(p => p.Punches));
    }

    [Fact]
    public void While_following_only_a_punch_that_was_not_there_before_proves_a_slow_server()
    {
        var now = new DateTimeOffset(2030, 3, 1, 10, 0, 0, TimeSpan.Zero);
        var last = now.AddMinutes(-5);
        ClockMark Made(int minutesAgo, int late = 0) => new(1, 1, now.UtcDateTime.AddMinutes(India - minutesAgo - late), now.UtcDateTime.AddMinutes(-minutesAgo));
        Assert.Empty(Follower.Slow([Made(2), Made(3, late: 400)], last, now, India).Minutes);
        Assert.Equal(India, Follower.Slow([Made(India + 2)], last, now, India).Minutes[0]);
        var odd = Follower.Slow([Made(120)], last, now, India);
        Assert.True(odd is { Wrong: true, Minutes.Count: 0 });
        Assert.False(Follower.Slow([Made(India + 2)], null, now, India).Wrong);
    }

    [Fact]
    public void A_face_becomes_the_record_a_terminal_would_have_sent()
    {
        var jpeg = Convert.ToBase64String([0xFF, 0xD8, 0xFF, .. new byte[200]]);
        static string Xml(int type, string content) => $"<TemplateInfo><Type>{type}</Type><Index>1</Index><Template>{System.Security.SecurityElement.Escape(content)}</Template></TemplateInfo>";
        var t = new OldTemplate(1, $" photo=\"{jpeg}\"", $"<ArrayOfTemplateInfo>{Xml(104, "face_data=\"wrong\"")}{Xml(100, " face_data=\"AA\" face_data=\"BB\"")}{Xml(102, jpeg)}</ArrayOfTemplateInfo>",
            """[{"Type":"FA","Info":" authority=\"0X11\" password=\"1234\" check_type=\"face\""}]""");
        Assert.Equal($"Employee(authority=\"0X11\" check_type=\"face\" photo=\"{jpeg}\" face_data=\"AA\" face_data=\"BB\")", Mapping.FaTemplate(t));
        Assert.Contains(jpeg, System.Text.Json.JsonDocument.Parse(Mapping.VfTemplate(t)!).RootElement.GetProperty("PARAM").GetProperty("capturejpg").GetString());
        Assert.Null(Mapping.FaTemplate(t with { Face = "<ArrayOfTemplateInfo/>" }));
        Assert.Null(Mapping.FaTemplate(t with { Face = "not xml" }));
    }

    [Theory]
    [InlineData("A100@example.com", "a100", null)]
    [InlineData("someone@example.com", "A100", "someone@example.com")]
    [InlineData("nothing", "A100", null)]
    public void Made_up_addresses_are_dropped(string email, string number, string? expected) => Assert.Equal(expected, Mapping.Email(email, number));

    [Fact]
    public void The_first_look_reads_the_columns_that_the_query_gives()
    {
        using var table = new System.Data.DataTable();
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(OldQuery.Summary.Sql, @"\) as (\w+)")) table.Columns.Add(m.Groups[1].Value, m.Groups[1].Value.EndsWith("Punch", StringComparison.Ordinal) ? typeof(DateTime) : typeof(int));
        table.Rows.Add([.. table.Columns.Cast<System.Data.DataColumn>().Select((c, i) => c.DataType == typeof(int) ? i + 1 : (object)new DateTime(2026, 1, 1))]);
        using var reader = table.CreateDataReader();
        Assert.True(reader.Read());
        var found = Bridge.Bridge.Found(new OldRow(reader), DateTimeOffset.UnixEpoch);
        Assert.Equal((1, 2, 3, 4, 5L), (found.Units, found.People, found.Active, found.Terminals, found.Punches));
    }
}
