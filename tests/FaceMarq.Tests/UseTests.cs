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

/// <summary>What people see and press does what it says. The clock is set by hand.</summary>
public sealed class UseTests : IClassFixture<TestServer>, IAsyncDisposable
{
    private const string Password = "a long test sentence";
    private readonly HandClock _time = new();
    private readonly WebApplicationFactory<Program> _server;

    private sealed class HandClock : TimeProvider
    {
        // half past ten in the evening in Kolkata
        public DateTimeOffset Now = new(2026, 3, 10, 17, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    public UseTests(TestServer server) => _server = server.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<TimeProvider>(_time)));
    public ValueTask DisposeAsync() => _server.DisposeAsync();

    private async Task<T> Do<T>(Func<Db, IServiceProvider, Task<T>> work)
    {
        await using var scope = _server.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<Db>(), scope.ServiceProvider);
    }

    /// <summary>Somebody with a fixed shift and free Sundays since the first of March, and a browser in which they are signed in with every right.</summary>
    private async Task<(int Person, int Unit, HttpClient Http)> World(int startsAt, int endsAt)
    {
        var code = Guid.NewGuid().ToString("N")[..8];
        var (person, unit) = await Do(async (db, _) =>
        {
            var since = new DateOnly(2026, 3, 1);
            var at = new Unit { Code = code, Name = $"Mill {code}", TypeId = (await db.UnitTypes.FirstAsync()).Id };
            var shift = new Shift { Code = code, Name = "Shift", StartsAt = startsAt, EndsAt = endsAt, LateAfter = startsAt + 15, LateFrom = startsAt, EarlyBefore = endsAt };
            var e = new Employee { EmpNo = code, Name = $"Person {code}", Unit = at, JoinDate = since, Rules = [new() { Since = since, Shift = shift, Rest = "7" }], Units = [new() { Since = since, Unit = at }] };
            db.Add(e);
            await db.SaveChangesAsync();
            db.Users.Add(new User { Name = code, DisplayName = code, PasswordHash = Passwords.Hash(Password), EmployeeId = e.Id, RoleId = await db.Roles.Where(r => r.IsAdmin).Select(r => r.Id).FirstAsync() });
            await db.SaveChangesAsync();
            return (e.Id, at.Id);
        });
        var http = _server.CreateClient(new() { HandleCookies = true });
        (await http.PostAsJsonAsync("/api/auth/sign-in", new { name = code, password = Password })).EnsureSuccessStatusCode();
        return (person, unit, http);
    }

    private Task<PunchOutcome> Punch(int person, int day, int hour, int minute) => Do(async (_, s) => (await s.GetRequiredService<PunchIntake>().Add(new(new DateTime(2026, 3, day, hour, minute, 0), PunchSource.Kiosk) { EmployeeId = person })).Outcome);
    private Task<int> Rebuild(int person) => Do(async (_, s) => { await s.GetRequiredService<DayKeeper>().Rebuild([person], new(2026, 3, 1), new(2026, 3, 10)); return 0; });

    [Theory]
    [InlineData(570, 1080)]
    [InlineData(null, 1080)]
    [InlineData(570, null)]
    public async Task One_time_for_all_only_adds_what_is_missing(int? inAt, int? outAt)
    {
        var w = await World(540, 1080);
        foreach (var (day, hour, minute) in new[] { (2, 9, 0), (2, 17, 20), (3, 9, 5), (4, 18, 5) }) await Punch(w.Person, day, hour, minute);
        await Rebuild(w.Person);
        // complete, no way out, no way in, nothing at all, a Sunday
        var days = new[] { 2, 3, 4, 5, 8 }.Select(d => new { employeeId = w.Person, date = $"2026-03-0{d}" });
        var answer = await w.Http.PostAsJsonAsync("/api/time/corrections/many", new { days, mode = "Times", inAt, outAt, reason = "Power cut", preview = false });
        answer.EnsureSuccessStatusCode();
        var rows = (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("rows").EnumerateArray().ToDictionary(r => r.GetProperty("date").GetString()![^1] - '0');
        string Added(int day) => string.Join(' ', rows[day].GetProperty("added").EnumerateArray().Select(a => a.GetDateTime().ToString("HH:mm")));

        Assert.Equal(("", ""), (Added(2), Added(8)));
        Assert.Equal((outAt is null ? "" : "18:00", inAt is null ? "" : "09:30"), (Added(3), Added(4)));
        Assert.Equal(inAt is null ? "" : outAt is null ? "09:30" : "09:30 18:00", Added(5));
        Assert.All(rows.Values, r => Assert.Equal(r.GetProperty("added").GetArrayLength() == 0, r.GetProperty("problem").ValueKind == JsonValueKind.String));
        Assert.Equal(500, rows[2].GetProperty("workAfter").GetInt32());
        if (inAt is not null && outAt is not null) Assert.Equal((JsonValueKind.Null, 510), (rows[5].GetProperty("workBefore").ValueKind, rows[5].GetProperty("workAfter").GetInt32()));
    }

    [Fact]
    public async Task The_punch_page_follows_a_night_past_midnight()
    {
        var w = await World(1320, 360);
        await Punch(w.Person, 9, 21, 57);
        _time.Now = new(2026, 3, 9, 19, 0, 0, TimeSpan.Zero); // half past midnight
        await Rebuild(w.Person);
        var page = await w.Http.GetFromJsonAsync<JsonElement>("/api/me/punch");
        Assert.Equal("2026-03-09", page.GetProperty("day").GetString());
        Assert.Equal(21, page.GetProperty("punches").EnumerateArray().Single().GetProperty("at").GetDateTime().Hour);
        var today = (await w.Http.GetFromJsonAsync<JsonElement>("/api/me/month")).GetProperty("today").GetProperty("day");
        Assert.Equal(today.GetProperty("punches").GetRawText(), page.GetProperty("punches").GetRawText());

        // the way out in the morning ends that night and does not begin the new day
        _time.Now = new(2026, 3, 10, 0, 40, 0, TimeSpan.Zero);
        await Punch(w.Person, 10, 5, 56);
        page = await w.Http.GetFromJsonAsync<JsonElement>("/api/me/punch");
        Assert.Equal(("2026-03-10", 0), (page.GetProperty("day").GetString(), page.GetProperty("punches").GetArrayLength()));
    }

    [Fact]
    public async Task A_payroll_check_opens_the_list_it_counted()
    {
        var w = await World(540, 1080);
        await Punch(w.Person, 3, 9, 5);
        await Rebuild(w.Person);
        await Do(async (db, _) =>
        {
            db.PunchIssues.Add(new PunchIssue { EmployeeId = w.Person, At = new(2026, 3, 4, 9, 0, 0), Kind = IssueKind.Blocked });
            db.PunchIssues.Add(new PunchIssue { EmployeeId = w.Person, At = new(2026, 2, 4, 9, 0, 0), Kind = IssueKind.Blocked });
            return await db.SaveChangesAsync();
        });
        var links = (await w.Http.GetFromJsonAsync<JsonElement>($"/api/reports/payroll/month?month=2026-03&unit={w.Unit}")).GetProperty("checks").EnumerateArray().ToDictionary(c => c.GetProperty("key").GetString()!, c => c.GetProperty("link").GetString());
        var period = $"from=2026-03-01&to=2026-03-10&unit={w.Unit}";
        Assert.Equal(($"/time/exceptions?tab=single&{period}", $"/time/exceptions?{period}"), (links["single"], links["punches"]));
        Assert.Equal(1, (await w.Http.GetFromJsonAsync<JsonElement>($"/api/time/single?{period}")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await w.Http.GetFromJsonAsync<JsonElement>($"/api/time/issues?{period}")).GetProperty("total").GetInt32());
    }
}
