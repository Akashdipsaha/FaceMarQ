using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FaceMarq.Core.Attendance;
using FaceMarq.Data;
using FaceMarq.Platform;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FaceMarq.Tests;

/// <summary>Days, months and sums stay right when things arrive late, are changed afterwards, or are decided by two people at once. The clock is set by hand.</summary>
public sealed class FiguresTests : IClassFixture<TestServer>, IAsyncDisposable
{
    private const string Password = "a long test sentence";
    private static readonly string Hash = Passwords.Hash(Password);
    private readonly HandClock _time = new();
    private readonly WebApplicationFactory<Program> _server;

    private sealed class HandClock : TimeProvider
    {
        // half past ten in the evening in Kolkata
        public DateTimeOffset Now = new(2026, 3, 10, 17, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    public FiguresTests(TestServer server) => _server = server.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<TimeProvider>(_time)));
    public ValueTask DisposeAsync() => _server.DisposeAsync();

    private async Task<T> Do<T>(Func<Db, IServiceProvider, Task<T>> work)
    {
        await using var scope = _server.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<Db>(), scope.ServiceProvider);
    }

    private sealed record Place(int Unit, int Other, int Person, int Morning, int Night);

    /// <summary>Two new units and somebody with automatic morning and night shifts, who joined on the first of January.</summary>
    private Task<Place> World() => Do(async (db, _) =>
    {
        var code = Guid.NewGuid().ToString("N")[..8];
        var type = (await db.UnitTypes.FirstAsync()).Id;
        Unit one = new() { Code = code, Name = $"Mill {code}", TypeId = type }, two = new() { Code = code + "2", Name = $"Mill 2 {code}", TypeId = type };
        Shift a = new() { Code = "A" + code, Name = "Morning", StartsAt = 360, EndsAt = 840, LateAfter = 375, LateFrom = 360, EarlyBefore = 840 }, c = new() { Code = "C" + code, Name = "Night", StartsAt = 1320, EndsAt = 360, LateAfter = 1335, LateFrom = 1320, EarlyBefore = 360 };
        db.AddRange(two, a, c);
        await db.SaveChangesAsync();
        var group = new AutoGroup { Name = code, DefaultShiftId = a.Id, Shifts = [new() { ShiftId = a.Id, OutLimit = 240 }, new() { ShiftId = c.Id, OutLimit = 240 }],
            Windows = [new() { FromTime = 0, ToTime = 239, ShiftId = c.Id }, new() { FromTime = 240, ToTime = 1199, ShiftId = a.Id }, new() { FromTime = 1200, ToTime = 1439, ShiftId = c.Id }] };
        var joined = new DateOnly(2026, 1, 1);
        var e = new Employee { EmpNo = code, Name = $"Person {code}", Unit = one, JoinDate = joined, Rules = [new() { Since = joined, Mode = ShiftMode.Auto, AutoGroup = group, OvertimeApplies = true }], Units = [new() { Since = joined, Unit = one }] };
        db.Add(e);
        await db.SaveChangesAsync();
        return new Place(one.Id, two.Id, e.Id, a.Id, c.Id);
    });

    private async Task<HttpClient> Boss()
    {
        var name = $"u{Guid.NewGuid():N}";
        await Do(async (db, _) =>
        {
            db.Users.Add(new User { Name = name, DisplayName = name, PasswordHash = Hash, RoleId = await db.Roles.Where(r => r.IsAdmin).Select(r => r.Id).FirstAsync() });
            return await db.SaveChangesAsync();
        });
        var http = _server.CreateClient(new() { HandleCookies = true });
        (await http.PostAsJsonAsync("/api/auth/sign-in", new { name, password = Password })).EnsureSuccessStatusCode();
        return http;
    }

    private static DateTime At(int month, int day, int hour, int minute) => new(2026, month, day, hour, minute, 0);
    private Task<PunchOutcome> Punch(int person, DateTime at, bool wait = false) => Do(async (_, s) => (await s.GetRequiredService<PunchIntake>().Add(new(at, PunchSource.Kiosk) { EmployeeId = person, NeedsApproval = wait })).Outcome);
    private Task<Dictionary<DateOnly, Day>> Days(int person) => Do((db, _) => db.Days.AsNoTracking().Where(d => d.EmployeeId == person).ToDictionaryAsync(d => d.Date));
    private Task<int> Close(int unit, int month) => Do((db, _) => { db.MonthLocks.Add(new MonthLock { UnitId = unit, Month = new(2026, month, 1), LockedAt = DateTimeOffset.UtcNow }); return db.SaveChangesAsync(); });
    private Task<int> Rebuild(int person, DateOnly from, DateOnly to) => Do(async (_, s) => { await s.GetRequiredService<DayKeeper>().Rebuild([person], from, to); return 0; });

    [Fact]
    public async Task A_missing_night_punch_that_comes_late_puts_every_later_night_right()
    {
        var w = await World();
        await Punch(w.Person, At(3, 3, 6, 5));
        for (var d = 3; d < 9; d++) { await Punch(w.Person, At(3, d, 21, 55)); await Punch(w.Person, At(3, d + 1, 6, 5)); }
        Assert.Equal(950, (await Days(w.Person))[new(2026, 3, 7)].WorkMinutes);
        await Punch(w.Person, At(3, 2, 21, 55));
        var days = await Days(w.Person);
        for (var d = 2; d < 9; d++) Assert.Equal((d, (int?)w.Night, (int?)485), (d, days[new(2026, 3, d)].ShiftId, days[new(2026, 3, d)].WorkMinutes));
        Assert.Equal(DayCode.Absent, days[new(2026, 3, 9)].Code);
    }

    [Fact]
    public async Task Coming_after_midnight_counts_for_the_evening_before()
    {
        var w = await World();
        await Rebuild(w.Person, new(2026, 3, 1), new(2026, 3, 10));
        await Punch(w.Person, At(3, 6, 0, 30));
        await Punch(w.Person, At(3, 6, 6, 5));
        var days = await Days(w.Person);
        Assert.Equal((DayCode.Present, 1m, 150), (days[new(2026, 3, 5)].Code, days[new(2026, 3, 5)].Pay, days[new(2026, 3, 5)].LateMinutes));
        Assert.Equal(DayCode.Absent, days[new(2026, 3, 6)].Code);
    }

    [Fact]
    public async Task A_roster_changed_afterwards_moves_the_morning_punch_there_and_back()
    {
        var w = await World();
        await Punch(w.Person, At(3, 5, 21, 55));
        await Punch(w.Person, At(3, 6, 6, 5));
        var http = await Boss();
        async Task Plan(int shift) => (await http.PostAsJsonAsync("/api/time/roster", new { changes = new[] { new { employeeId = w.Person, date = "2026-03-05", shiftId = shift, isRest = false, clear = false } } })).EnsureSuccessStatusCode();
        await Plan(w.Morning);
        Assert.Equal(DayCode.OnePunch, (await Days(w.Person))[new(2026, 3, 6)].Code);
        await Plan(w.Night);
        var days = await Days(w.Person);
        Assert.Equal((DayCode.Present, DayCode.Absent), (days[new(2026, 3, 5)].Code, days[new(2026, 3, 6)].Code));
    }

    [Fact]
    public async Task Punches_for_a_closed_month_wait_for_a_decision()
    {
        var w = await World();
        await Punch(w.Person, At(2, 28, 21, 55));
        await Close(w.Unit, 2);
        Assert.Equal(PunchOutcome.Closed, await Punch(w.Person, At(2, 20, 6, 0)));
        // it ends the night of the closed 28th
        Assert.Equal(PunchOutcome.Closed, await Punch(w.Person, At(3, 1, 6, 5)));
        Assert.Equal(PunchOutcome.Repeat, await Punch(w.Person, At(2, 28, 21, 55)));
        Assert.Equal(PunchOutcome.Closed, await Punch(w.Person, At(3, 1, 6, 5)));
        Assert.Equal((2, 1), await Do(async (db, _) => (await db.PunchIssues.CountAsync(i => i.EmployeeId == w.Person && i.Kind == IssueKind.MonthClosed && i.State == IssueState.Open), await db.Punches.CountAsync(p => p.EmployeeId == w.Person))));
        Assert.Equal(DayCode.OnePunch, (await Days(w.Person))[new(2026, 2, 28)].Code);
    }

    [Fact]
    public async Task A_month_closes_when_its_last_night_is_over()
    {
        var w = await World();
        await Punch(w.Person, At(2, 28, 21, 55));
        var http = await Boss();
        async Task<HttpResponseMessage> Close() => await http.PostAsJsonAsync("/api/time/closing", new { unitIds = new[] { w.Unit }, month = "2026-02", note = "" });
        _time.Now = new(2026, 2, 28, 19, 0, 0, TimeSpan.Zero); // half past midnight on the first of March
        var early = await Close();
        Assert.Equal((HttpStatusCode.Conflict, "The last night shift is not over yet. Close from 10:00."), (early.StatusCode, (await early.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString()));
        _time.Now = new(2026, 3, 1, 4, 31, 0, TimeSpan.Zero);
        Assert.Equal(HttpStatusCode.OK, (await Close()).StatusCode);
    }

    [Fact]
    public async Task Nobody_moves_out_of_a_closed_month()
    {
        var w = await World();
        await Rebuild(w.Person, new(2026, 2, 1), new(2026, 3, 10));
        await Close(w.Unit, 2);
        var http = await Boss();
        Task<HttpResponseMessage> Move(string since) => http.PostAsJsonAsync("/api/people/move", new { ids = new[] { w.Person }, unitId = w.Other, since });
        Assert.Equal(HttpStatusCode.Conflict, (await Move("2026-02-10")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Move("2026-03-01")).StatusCode);
        await Close(w.Other, 3);
        Assert.Equal(HttpStatusCode.Conflict, (await http.DeleteAsync($"/api/people/{w.Person}/units/2026-03-01")).StatusCode);
        // and should a transfer get there another way, the days stay where they were paid
        await Do(async (db, _) => { db.EmployeeUnits.Add(new EmployeeUnit { EmployeeId = w.Person, UnitId = w.Other, Since = new(2026, 2, 10) }); return await db.SaveChangesAsync(); });
        await Rebuild(w.Person, new(2026, 2, 1), new(2026, 2, 28));
        Assert.All((await Days(w.Person)).Values.Where(d => d.Date.Month == 2), d => Assert.Equal(w.Unit, d.UnitId));
    }

    [Fact]
    public async Task Two_people_cannot_decide_on_the_same_punch()
    {
        var (w, v) = (await World(), await World());
        var (one, two) = (await Boss(), await Boss());
        for (var i = 1; i < 6; i++)
        {
            await Punch(w.Person, At(3, i, 6, 0), wait: true);
            var id = await Do((db, _) => db.Punches.Where(p => p.EmployeeId == w.Person && p.State == PunchState.Waiting).Select(p => p.Id).SingleAsync());
            var answers = await Task.WhenAll(one.PostAsJsonAsync("/api/time/waiting/decide", new { ids = new[] { id }, accept = true, note = "" }), two.PostAsJsonAsync("/api/time/waiting/decide", new { ids = new[] { id }, accept = false, note = "No" }));
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());

            var issue = await Do(async (db, _) => { var x = db.PunchIssues.Add(new PunchIssue { At = At(3, i, 7, 0), DeviceNo = 9000 + i, Kind = IssueKind.UnknownNumber }).Entity; await db.SaveChangesAsync(); return x.Id; });
            answers = await Task.WhenAll(new[] { (one, w), (two, v) }.Select(x => x.Item1.PostAsJsonAsync("/api/time/issues/accept", new { ids = new[] { issue }, employeeId = x.Item2.Person, at = (string?)null, reason = "Known", sameNumber = false })));
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());
        }
        Assert.Equal(5, await Do((db, _) => db.Punches.CountAsync(p => (p.EmployeeId == w.Person || p.EmployeeId == v.Person) && p.SourceRef!.StartsWith("issue:"))));
    }

    [Fact]
    public async Task The_time_between_leaving_and_coming_back_has_no_days()
    {
        var w = await World();
        await Do(async (db, _) => { db.Leavings.Add(new Leaving { EmployeeId = w.Person, LeftOn = new(2026, 2, 6), ReturnedOn = new(2026, 2, 26) }); return await db.SaveChangesAsync(); });
        await Rebuild(w.Person, new(2026, 2, 1), new(2026, 2, 28));
        Assert.Equal([1, 2, 3, 4, 5, 6, 26, 27, 28], (await Days(w.Person)).Keys.Select(d => d.Day).Order());
    }

    [Fact]
    public async Task Half_a_day_of_each_kind_of_leave_is_paid_and_counted_by_halves()
    {
        var w = await World();
        await Do(async (db, _) =>
        {
            async Task<int> Kind(string code, bool paid) => (await db.LeaveTypes.FirstOrDefaultAsync(t => t.Code == code) ?? db.LeaveTypes.Add(new LeaveType { Code = code, Name = code, Paid = paid }).Entity) is var t && await db.SaveChangesAsync() >= 0 ? t.Id : 0;
            foreach (var type in new[] { await Kind("TPAID", true), await Kind("TFREE", false) })
            {
                var r = db.Requests.Add(new Request { EmployeeId = w.Person, Kind = RequestKind.Leave, LeaveTypeId = type, HalfDay = true, FirstDay = new(2026, 2, 3), LastDay = new(2026, 2, 3), Reason = "Test", State = RequestState.Approved, CreatedAt = DateTimeOffset.UtcNow }).Entity;
                await db.SaveChangesAsync();
                db.DayAllowances.Add(new DayAllowance { EmployeeId = w.Person, Date = r.FirstDay, RequestId = r.Id, LeaveTypeId = type, LeaveDays = 0.5m });
            }
            return await db.SaveChangesAsync();
        });
        await Rebuild(w.Person, new(2026, 2, 1), new(2026, 2, 5));
        var day = (await Days(w.Person))[new(2026, 2, 3)];
        Assert.Equal((1m, 0.5m), (day.LeaveDays, day.Pay));
        var facts = await Do(async (db, s) =>
        {
            var desk = new FaceMarq.Reports.Desk(db, s.GetRequiredService<Clock>(), s.GetRequiredService<Settings>());
            await desk.Open();
            return await desk.Facts(db.Days.Where(d => d.EmployeeId == w.Person && d.LeaveDays > 0)).ToListAsync();
        });
        var sum = new FaceMarq.Reports.Tally().Add(facts.Single(), true, new(2026, 3, 1));
        Assert.Equal((1m, 0.5m), (sum.Leave, sum.PaidLeave));
        Assert.Equal([0.5m, 0.5m], sum.LeaveByType.Values);
    }

    [Fact]
    public async Task Somebody_who_is_still_inside_lacks_no_punch()
    {
        var w = await World();
        await Punch(w.Person, At(3, 9, 6, 0));
        await Punch(w.Person, At(3, 10, 21, 55));
        var http = await Boss();
        var totals = (await http.GetFromJsonAsync<JsonElement>($"/api/time/people/{w.Person}/month?month=2026-03")).GetProperty("totals");
        Assert.Equal((1m, 1), (totals.GetProperty("worked").GetDecimal(), totals.GetProperty("single").GetInt32()));
        var profile = (await http.GetFromJsonAsync<JsonElement>($"/api/people/{w.Person}/month?month=2026-03-01")).GetProperty("totals");
        Assert.Equal(totals.GetRawText(), profile.GetRawText());
    }

    [Fact]
    public async Task Everybody_counts_absent_the_same_way_today()
    {
        var (late, due) = (await World(), await World());
        await Do(async (db, _) => { foreach (var r in await db.WorkRules.Where(r => r.EmployeeId == late.Person || r.EmployeeId == due.Person).ToListAsync()) (r.Mode, r.ShiftId) = (ShiftMode.Fixed, r.EmployeeId == late.Person ? late.Morning : due.Night); return await db.SaveChangesAsync(); });
        _time.Now = new(2026, 3, 10, 6, 30, 0, TimeSpan.Zero); // noon
        foreach (var p in new[] { late, due }) { await Punch(p.Person, At(3, 5, 6, 0)); await Rebuild(p.Person, new(2026, 3, 1), new(2026, 3, 10)); }
        var http = await Boss();
        foreach (var (p, absent) in new[] { (late, 1), (due, 0) })
        {
            var register = (await http.GetFromJsonAsync<JsonElement>($"/api/time/register?date=2026-03-10&unit={p.Unit}")).GetProperty("counts").EnumerateArray().ToDictionary(c => c.GetProperty("state").GetString()!, c => c.GetProperty("count").GetInt32());
            Assert.Equal((absent, 1 - absent), (register["Absent"], register["Due"]));
            Assert.Equal(absent, (await http.GetFromJsonAsync<JsonElement>($"/api/today/day?date=2026-03-10&unit={p.Unit}")).GetProperty("total").GetProperty("absent").GetInt32());
            Assert.Equal(absent, (await http.GetFromJsonAsync<JsonElement>($"/api/time/muster?month=2026-03&unit={p.Unit}")).GetProperty("days").EnumerateArray().Last().GetProperty("absent").GetInt32());
        }
    }
}
