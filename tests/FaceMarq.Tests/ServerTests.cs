using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FaceMarq.Core.Access;
using FaceMarq.Core.Attendance;
using FaceMarq.Data;
using FaceMarq.Platform;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

// one server at a time: its settings come from the environment, and its key is one for the whole process
[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]

namespace FaceMarq.Tests;

/// <summary>A real server on a real, empty database that is dropped afterwards. Needs PostgreSQL on 127.0.0.1:5433.</summary>
public sealed class TestServer : WebApplicationFactory<Program>
{
    private readonly string _name = $"facemarq_test_{Guid.NewGuid():N}";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"facemarq-{Guid.NewGuid():N}");

    public TestServer()
    {
        Environment.SetEnvironmentVariable("FACEMARQ_ConnectionStrings__Default", $"Host=127.0.0.1;Port=5433;Username=facemarq;Database={_name};Maximum Pool Size=10");
        Environment.SetEnvironmentVariable("FACEMARQ_Data", _folder);
        Environment.SetEnvironmentVariable("FACEMARQ_Link__Enabled", "false");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment("Production");

    public async Task<T> InDb<T>(Func<Db, IServiceProvider, Task<T>> work)
    {
        await using var scope = Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<Db>(), scope.ServiceProvider);
    }

    public override async ValueTask DisposeAsync()
    {
        await InDb(async (db, _) => await db.Database.EnsureDeletedAsync());
        await base.DisposeAsync();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }
}

public sealed class ServerTests(TestServer server) : IClassFixture<TestServer>
{
    private const string Password = "a long test sentence";
    private static readonly DateOnly Day1 = new(2026, 3, 2);
    private static readonly SemaphoreSlim Gate = new(1);

    private HttpClient Browser() => server.CreateClient(new() { HandleCookies = true, AllowAutoRedirect = false });

    /// <summary>Two units with one person each, an administrator, and an HR user who only sees unit A.</summary>
    private async Task<(int UnitA, int UnitB, int Anna, int Bela)> World()
    {
        await Gate.WaitAsync();
        try
        {
            return await server.InDb(async (db, _) =>
            {
                if (await db.Units.FirstOrDefaultAsync(u => u.Code == "A") is { } known)
                {
                    var b = await db.Units.FirstAsync(u => u.Code == "B");
                    return (known.Id, b.Id, (await db.Employees.SingleAsync(e => e.EmpNo == "A1")).Id, (await db.Employees.SingleAsync(e => e.EmpNo == "B1")).Id);
                }
                var type = await db.UnitTypes.FirstAsync();
                Unit one = new() { Code = "A", Name = "Unit A", TypeId = type.Id }, two = new() { Code = "B", Name = "Unit B", TypeId = type.Id };
                var shift = new Shift { Code = "G", Name = "General", StartsAt = 540, EndsAt = 1080, LateAfter = 555, EarlyBefore = 1080 };
                Employee Someone(string no, string name, long device, Unit unit) => new()
                {
                    EmpNo = no, Name = name, DeviceNo = device, Unit = unit, JoinDate = new(2020, 1, 1),
                    Rules = [new() { Since = new(2020, 1, 1), Shift = shift }], Units = [new() { Since = new(2020, 1, 1), Unit = unit }],
                };
                var (anna, bela) = (Someone("A1", "Anna Test", 101, one), Someone("B1", "Bela Test", 102, two));
                db.Employees.AddRange(anna, bela);
                await db.SaveChangesAsync();
                var roles = await db.Roles.ToDictionaryAsync(r => r.Name, r => r.Id);
                db.Users.Add(new User { Name = "boss", DisplayName = "Boss", PasswordHash = Passwords.Hash(Password), RoleId = roles["Administrator"] });
                db.Users.Add(new User { Name = "hra", DisplayName = "HR of A", PasswordHash = Passwords.Hash(Password), RoleId = roles["Unit HR"], Units = [new() { UnitId = one.Id }] });
                db.Users.Add(new User { Name = "anna", DisplayName = "Anna", PasswordHash = Passwords.Hash(Password), RoleId = roles["Employee"], EmployeeId = anna.Id });
                await db.SaveChangesAsync();
                return (one.Id, two.Id, anna.Id, bela.Id);
            });
        }
        finally { Gate.Release(); }
    }

    private async Task<HttpClient> SignedIn(string name)
    {
        await World();
        var http = Browser();
        (await http.PostAsJsonAsync("/api/auth/sign-in", new { name, password = Password })).EnsureSuccessStatusCode();
        return http;
    }

    [Fact]
    public void Every_endpoint_says_who_may_use_it()
    {
        var missing = server.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api", StringComparison.Ordinal) && e.Metadata.GetMetadata<Access>() is null).Select(e => e.DisplayName).ToList();
        Assert.True(missing.Count == 0, string.Join('\n', missing));
    }

    [Fact]
    public async Task Nothing_but_the_open_addresses_answers_without_signing_in()
    {
        var http = Browser();
        var closed = server.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api", StringComparison.Ordinal) && e.Metadata.GetMetadata<Access>() is { Open: false } && e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Contains("GET"))
            .Select(e => System.Text.RegularExpressions.Regex.Replace(e.RoutePattern.RawText!, @"\{[^}]*:guid\}", Guid.Empty.ToString()))
            .Select(p => System.Text.RegularExpressions.Regex.Replace(p, @"\{[^}]*\}", "1")).ToList();
        Assert.True(closed.Count > 40);
        foreach (var path in closed) Assert.Equal((path, HttpStatusCode.Unauthorized), (path, (await http.GetAsync(path)).StatusCode));
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account()
    {
        await World();
        await server.InDb(async (db, _) =>
        {
            db.Users.Add(new User { Name = "locky", DisplayName = "Locky", PasswordHash = Passwords.Hash(Password), RoleId = (await db.Roles.FirstAsync()).Id });
            return await db.SaveChangesAsync();
        });
        var http = Browser();
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsJsonAsync("/api/auth/sign-in", new { name = "locky", password = "wrong" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsJsonAsync("/api/auth/sign-in", new { name = "locky", password = Password })).StatusCode);
    }

    [Fact]
    public async Task A_terminal_only_the_old_system_heard_of_is_not_connected_yet()
    {
        var (unit, _, _, _) = await World();
        var http = await SignedIn("boss");
        var id = await server.InDb(async (db, _) =>
        {
            var t = new Terminal { Serial = "9900000000000077", Name = "Imported gate", Family = TerminalFamily.Fa, UnitId = unit, LastSeen = DateTimeOffset.UtcNow };
            db.Terminals.Add(t);
            await db.SaveChangesAsync();
            return t.Id;
        });
        async Task<string?> State() => (await http.GetFromJsonAsync<JsonElement>($"/api/terminals/{id}")).GetProperty("terminal").GetProperty("state").GetString();
        Assert.Equal("Never", await State());
        // a mistyped CPU ID can be corrected, but not to the one of another device
        Assert.Equal(HttpStatusCode.NoContent, (await http.PutAsJsonAsync($"/api/terminals/{id}/serial", new { serial = " 9900000000000076 " })).StatusCode);
        Assert.Equal("9900000000000076", (await http.GetFromJsonAsync<JsonElement>($"/api/terminals/{id}")).GetProperty("terminal").GetProperty("serial").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PutAsJsonAsync($"/api/terminals/{id}/serial", new { serial = "12 34" })).StatusCode);
        await server.InDb(async (db, s) => { await s.GetRequiredService<Settings>().Set(db, $"terminals.facts.{id}", new { LinkedAt = DateTimeOffset.UtcNow }); return 0; });
        Assert.Equal("Online", await State());
        Assert.Equal(HttpStatusCode.Conflict, (await http.PutAsJsonAsync($"/api/terminals/{id}/serial", new { serial = "9900000000000075" })).StatusCode);
    }

    [Fact]
    public async Task Nobody_leaves_a_new_terminal_without_an_answer()
    {
        var (a, b, _, _) = await World();
        var http = await SignedIn("boss");
        var care = ActivatorUtilities.CreateInstance<FaceMarq.Terminals.Care>(server.Services);
        var bela = await server.InDb(async (db, _) =>
        {
            var e = new Employee { EmpNo = "B7", Name = "Gone Leaver", DeviceNo = 107, UnitId = b, State = EmployeeState.Left, LeftOn = new(2026, 1, 1) };
            db.Employees.Add(e);
            await db.SaveChangesAsync();
            return e.Id;
        });
        // connected long ago, and somebody who has left is on it
        var id = await server.InDb(async (db, s) =>
        {
            var t = new Terminal { Serial = "9900000000000078", Name = "New gate", Family = TerminalFamily.Fa, UnitId = a, LastSeen = DateTimeOffset.UtcNow };
            db.Terminals.Add(t);
            await db.SaveChangesAsync();
            db.TerminalPeople.Add(new TerminalPerson { TerminalId = t.Id, EmployeeId = bela, State = OnTerminal.Present, HasFace = true, UpdatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            await s.GetRequiredService<Settings>().Set(db, $"terminals.facts.{t.Id}", new { LinkedAt = DateTimeOffset.UtcNow.AddDays(-30), ReadAt = DateTimeOffset.UtcNow, Strangers = 0 });
            return t.Id;
        });
        Task<int> Removals() => server.InDb((db, _) => db.TerminalJobs.CountAsync(j => j.TerminalId == id && j.Kind == JobKind.RemovePerson));
        async Task<JsonElement> Question() => (await http.GetFromJsonAsync<JsonElement>($"/api/terminals/{id}")).GetProperty("removals");

        await care.Balance();
        Assert.Equal(0, await Removals());
        Assert.True((await Question()).GetProperty("fresh").GetBoolean());
        // somebody the question did not show stays
        (await http.PostAsJsonAsync($"/api/terminals/{id}/removals", new { employees = Array.Empty<int>() })).EnsureSuccessStatusCode();
        Assert.Equal(0, await Removals());
        // leaving does not get around the question either
        await server.InDb(async (db, s) =>
        {
            await s.GetRequiredService<FaceMarq.People.TerminalLinks>().Remove(await db.Employees.SingleAsync(e => e.Id == bela), t => t.Id == id, 107, ask: true);
            return await db.SaveChangesAsync();
        });
        Assert.Equal(0, await Removals());
        (await http.PostAsJsonAsync($"/api/terminals/{id}/removals", new { employees = (await Question()).GetProperty("employees") })).EnsureSuccessStatusCode();
        Assert.Equal(1, await Removals());

        // the terminal did it: everybody left belongs there, so from now on leavers go by themselves
        await server.InDb(async (db, _) => { await db.TerminalJobs.Where(j => j.TerminalId == id).ExecuteDeleteAsync(); return await db.TerminalPeople.Where(p => p.TerminalId == id && p.EmployeeId == bela).ExecuteDeleteAsync(); });
        await care.Balance();
        await server.InDb(async (db, _) => { db.TerminalPeople.Add(new TerminalPerson { TerminalId = id, EmployeeId = bela, State = OnTerminal.Present, HasFace = true, UpdatedAt = DateTimeOffset.UtcNow }); return await db.SaveChangesAsync(); });
        Assert.Equal(JsonValueKind.Null, (await Question()).ValueKind);
        await care.Balance();
        Assert.Equal(1, await Removals());
        Assert.True(server.Services.GetRequiredService<Settings>().TerminalSettled(id));
    }

    [Fact]
    public async Task Somebody_can_be_on_terminals_of_several_units()
    {
        var (a, b, _, _) = await World();
        var http = await SignedIn("boss");
        var care = ActivatorUtilities.CreateInstance<FaceMarq.Terminals.Care>(server.Services);
        var facts = server.Services.GetRequiredService<FaceMarq.Terminals.Facts>();
        var (here, other, guest) = await server.InDb(async (db, s) =>
        {
            Terminal one = new() { Serial = "9900000000000081", Name = "Gate one", Family = TerminalFamily.Fa, UnitId = a, LastSeen = DateTimeOffset.UtcNow }, two = new() { Serial = "9900000000000082", Name = "Gate two", Family = TerminalFamily.Fa, UnitId = b, LastSeen = DateTimeOffset.UtcNow };
            var e = new Employee { EmpNo = "B8", Name = "Guest Visitor", DeviceNo = 108, UnitId = b, Units = [new() { Since = new(2020, 1, 1), UnitId = b }] };
            db.AddRange(one, two, e);
            await db.SaveChangesAsync();
            db.TerminalPeople.Add(new TerminalPerson { TerminalId = one.Id, EmployeeId = e.Id, State = OnTerminal.Present, HasFace = true, UpdatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            // long settled, when people go without a question
            await s.GetRequiredService<Settings>().Set(db, $"terminals.facts.{one.Id}", new { LinkedAt = DateTimeOffset.UtcNow.AddDays(-30), ReadAt = DateTimeOffset.UtcNow, SettledAt = DateTimeOffset.UtcNow });
            return (one.Id, two.Id, e.Id);
        });
        Task<int> Removals() => server.InDb((db, _) => db.TerminalJobs.CountAsync(j => j.TerminalId == here && j.EmployeeId == guest && j.Kind == JobKind.RemovePerson));
        async Task<JsonElement> Page() => await http.GetFromJsonAsync<JsonElement>($"/api/terminals/{here}");

        await care.Balance();
        Assert.Equal(0, await Removals());
        Assert.Equal(JsonValueKind.Null, (await Page()).GetProperty("removals").ValueKind);
        Assert.Equal(0, (await Page()).GetProperty("terminal").GetProperty("extra").GetInt32());
        Assert.Contains(guest, facts.Picked(here).Kept);

        // a transfer adds terminals and takes none away
        var effect = await (await http.PostAsJsonAsync("/api/people/move/effect", new { ids = new[] { guest }, unitId = a, since = "2026-01-05" })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, effect.GetProperty("leaves").GetArrayLength());
        await server.InDb(async (db, s) =>
        {
            await s.GetRequiredService<FaceMarq.People.TerminalLinks>().Move(await db.Employees.SingleAsync(e => e.Id == guest), b);
            return await db.SaveChangesAsync();
        });
        Assert.Equal(0, await Removals());
        Assert.True(await server.InDb((db, _) => db.TerminalPeople.AnyAsync(p => p.TerminalId == other && p.EmployeeId == guest)));
        // the face is only on the first one, and the second one needs it
        Assert.True(await server.InDb((db, _) => db.TerminalJobs.AnyAsync(j => j.TerminalId == here && j.EmployeeId == guest && j.Kind == JobKind.FetchFace)));

        // by hand somebody can be taken off, and that lasts
        (await http.PostAsJsonAsync($"/api/terminals/{here}/people/remove", new { employees = new[] { guest } })).EnsureSuccessStatusCode();
        Assert.Equal(1, await Removals());
        await care.Balance();
        Assert.DoesNotContain(guest, facts.Picked(here).Kept);
        Assert.Contains(guest, facts.Picked(here).Left);
        await server.InDb(async (db, _) => { await db.TerminalJobs.Where(j => j.TerminalId == here).ExecuteDeleteAsync(); return await db.TerminalPeople.Where(p => p.TerminalId == here && p.EmployeeId == guest).ExecuteDeleteAsync(); });
        await care.Balance();
        Assert.False(await server.InDb((db, _) => db.TerminalJobs.AnyAsync(j => j.TerminalId == here && j.EmployeeId == guest)));
        Assert.Contains(guest, facts.Picked(here).Left);
        // a transfer to its unit ends that
        await server.InDb(async (db, s) =>
        {
            var e = await db.Employees.SingleAsync(x => x.Id == guest);
            e.UnitId = a;
            await s.GetRequiredService<FaceMarq.People.TerminalLinks>().Move(e, a);
            return await db.SaveChangesAsync();
        });
        Assert.DoesNotContain(guest, facts.Picked(here).Left);
        await care.Balance();
        Assert.Equal(0, await Removals());

        // somebody who sees only the person's unit can end it on a terminal of another one
        var hra = await SignedIn("hra");
        Assert.Equal(HttpStatusCode.NotFound, (await hra.DeleteAsync($"/api/people/{guest}/terminals/999999")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await hra.DeleteAsync($"/api/people/{guest}/terminals/{other}")).StatusCode);
        Assert.Contains(guest, facts.Picked(other).Left);
    }

    [Fact]
    public async Task Calls_that_are_not_let_in_are_listed_with_the_reason()
    {
        await World();
        var desk = server.Services.GetRequiredService<FaceMarq.Terminals.Link.LinkDesk>();
        Assert.Null(await desk.Meet("9900000000000099", TerminalFamily.Fa, "192.0.2.7"));
        Assert.Null(await desk.Meet("9900000000000099", TerminalFamily.Fa, "192.0.2.7"));
        var calls = (await (await SignedIn("boss")).GetFromJsonAsync<JsonElement>("/api/terminals/calls")).GetProperty("calls").EnumerateArray().Where(c => c.GetProperty("serial").GetString() == "9900000000000099").ToList();
        Assert.Equal(("NotInstalled", 2), (calls.Single().GetProperty("kind").GetString(), calls.Single().GetProperty("times").GetInt32()));
        Assert.Equal(HttpStatusCode.Forbidden, (await (await SignedIn("anna")).GetAsync("/api/terminals/calls")).StatusCode);
        // one line for each caller, and a flood from one address leaves the others alone
        var log = new FaceMarq.Terminals.Link.CallLog(server.Services.GetRequiredService<Clock>());
        log.Note(FaceMarq.Terminals.Api.CallKind.NotInstalled, "192.0.2.8", "real");
        for (var i = 0; i < 100; i++) log.Note(FaceMarq.Terminals.Api.CallKind.NotInstalled, "192.0.2.9", $"flood{i}");
        Assert.Equal(40, log.Now().Calls.Count);
        Assert.Contains(log.Now().Calls, c => c.Serial == "real");
        log.Note(FaceMarq.Terminals.Api.CallKind.Connected, "192.0.2.8", "real", "Gate");
        Assert.Equal(FaceMarq.Terminals.Api.CallKind.Connected, log.Now().Calls.Single(c => c.Serial == "real").Kind);
    }

    [Fact]
    public async Task Only_an_administrator_can_go_back_a_version()
    {
        await World();
        Assert.Equal(HttpStatusCode.Forbidden, (await (await SignedIn("hra")).PostAsJsonAsync("/api/setup/update/go-back", new { version = "1.0.1" })).StatusCode);
        // this one does not run from the folder of updates, so there is nothing before it
        Assert.Equal(HttpStatusCode.Conflict, (await (await SignedIn("boss")).PostAsJsonAsync("/api/setup/update/go-back", new { version = "1.0.1" })).StatusCode);
    }

    [Fact]
    public void The_address_for_other_devices_comes_from_the_installer()
    {
        static string? Of(string? url, string? name) => Network.WebAddress(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Kestrel:Endpoints:Https:Url"] = url, ["Names:0"] = name }).Build());
        Assert.Equal("https://attendance.example.com", Of("https://*:443", "attendance.example.com"));
        Assert.Equal("https://192.0.2.10:5443", Of("https://*:5443", "192.0.2.10"));
        Assert.Null(Of(null, "attendance.example.com"));
    }

    [Fact]
    public async Task Other_websites_cannot_act_for_a_signed_in_user()
    {
        var http = await SignedIn("boss");
        var r = new HttpRequestMessage(HttpMethod.Post, "/api/alerts/seen") { Headers = { { "Sec-Fetch-Site", "cross-site" } } };
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(r)).StatusCode);
    }

    [Fact]
    public async Task A_unit_user_sees_only_their_unit()
    {
        var (a, _, _, bela) = await World();
        var http = await SignedIn("hra");
        var found = await http.GetFromJsonAsync<JsonElement>("/api/choices/people?q=Test");
        Assert.Equal(["Anna Test"], found.EnumerateArray().Select(p => p.GetProperty("name").GetString()));
        var units = (await http.GetFromJsonAsync<JsonElement>("/api/choices")).GetProperty("units").EnumerateArray().Select(u => u.GetProperty("id").GetInt32());
        Assert.Equal([a], units);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/people/{bela}")).StatusCode);
    }

    [Fact]
    public async Task Employees_cannot_open_office_pages()
    {
        var http = await SignedIn("anna");
        foreach (var path in new[] { "/api/people", "/api/choices/people?q=a", "/api/setup/lists/Department", "/api/terminals" })
            Assert.Equal((path, HttpStatusCode.Forbidden), (path, (await http.GetAsync(path)).StatusCode));
    }

    [Fact]
    public async Task Punches_become_a_day_and_repeats_do_not_count()
    {
        var (_, _, anna, _) = await World();
        var day = await server.InDb(async (db, s) =>
        {
            var door = s.GetRequiredService<PunchIntake>();
            NewPunch At(int h, int m) => new(Day1.ToDateTime(new TimeOnly(h, m)), PunchSource.Terminal) { DeviceNo = 101 };
            // the evening punch arrives first, as it does when a terminal was offline
            var results = await door.AddMany([At(18, 5), At(9, 20), At(9, 20)]);
            Assert.Equal([PunchOutcome.Counted, PunchOutcome.Counted, PunchOutcome.Repeat], results.Select(r => r.Outcome));
            Assert.Equal(PunchOutcome.Unknown, (await door.Add(At(9, 0) with { DeviceNo = 999 })).Outcome);
            return await db.Days.SingleAsync(d => d.EmployeeId == anna && d.Date == Day1);
        });
        Assert.Equal((DayCode.Present, 20, 525, "Lt"), (day.Code, day.LateMinutes, day.WorkMinutes, day.Symbol));
    }

    [Fact]
    public async Task A_closed_month_does_not_change()
    {
        var (_, b, bela, _) = await World() is var w ? (w.UnitA, w.UnitB, w.Bela, 0) : default;
        await server.InDb(async (db, s) =>
        {
            var door = s.GetRequiredService<PunchIntake>();
            var date = new DateOnly(2026, 2, 3);
            await door.Add(new(date.ToDateTime(new TimeOnly(9, 0)), PunchSource.Terminal) { EmployeeId = bela });
            db.MonthLocks.Add(new MonthLock { UnitId = b, Month = new(2026, 2, 1), LockedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            await door.Add(new(date.ToDateTime(new TimeOnly(18, 0)), PunchSource.Terminal) { EmployeeId = bela });
            Assert.Equal(DayCode.OnePunch, (await db.Days.AsNoTracking().SingleAsync(d => d.EmployeeId == bela && d.Date == date)).Code);
            return 0;
        });
    }

    [Fact]
    public async Task Private_values_are_unreadable_in_the_database_and_hidden_in_the_audit_trail()
    {
        var (_, _, anna, _) = await World();
        await server.InDb(async (db, _) =>
        {
            db.EmployeePrivates.Add(new EmployeePrivate { EmployeeId = anna, PanNo = "ABCDE1234F" });
            await db.SaveChangesAsync();
            var raw = await db.Database.SqlQuery<string>($"select pan_no as \"Value\" from employee_privates where employee_id = {anna}").SingleAsync();
            Assert.DoesNotContain("ABCDE", raw);
            db.ChangeTracker.Clear();
            Assert.Equal("ABCDE1234F", (await db.EmployeePrivates.SingleAsync(p => p.EmployeeId == anna)).PanNo);
            Assert.DoesNotContain(await db.AuditEntries.Select(a => a.Changes).ToListAsync(), c => c?.Contains("ABCDE") == true);
            return 0;
        });
    }

    [Fact]
    public async Task Passwords_leave_no_trace_in_the_audit_trail()
    {
        await World();
        await server.InDb(async (db, _) =>
        {
            Assert.True(await db.AuditEntries.AnyAsync(a => a.Entity == "User"));
            Assert.DoesNotContain(await db.AuditEntries.Select(a => a.Changes).ToListAsync(), c => c?.Contains("Hash") == true);
            return 0;
        });
    }

    [Fact]
    public async Task The_migrations_describe_the_whole_model() => await server.InDb((db, _) => { Assert.False(db.Database.HasPendingModelChanges()); return Task.FromResult(0); });

    [Fact]
    public void Start_roles_only_use_known_permissions() => Assert.All(Permissions.StartRoles.SelectMany(r => r.Keys), k => Assert.Contains(Permissions.All, p => p.Key == k));
}
