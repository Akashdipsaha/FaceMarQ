using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using FaceMarq.Core.Access;
using FaceMarq.Data;
using FaceMarq.Platform;
using FaceMarq.Terminals.Link;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FaceMarq.Tests;

/// <summary>What must stay hidden from people who are signed in, and from devices that are not.</summary>
public sealed class AccessTests(TestServer server) : IClassFixture<TestServer>
{
    private const string Password = "a long test sentence";
    private static readonly string Hash = Passwords.Hash(Password);

    private Task<HttpResponseMessage> TrySignIn(HttpClient http, string name, string password) => http.PostAsJsonAsync("/api/auth/sign-in", new { name, password });

    /// <summary>A new user with a role made of these permissions, signed in, for these units.</summary>
    private Task<HttpClient> As(string[] permissions, params int[] units) => As(new CookieContainer(), permissions, units);
    private async Task<HttpClient> As(CookieContainer jar, string[] permissions, int[] units)
    {
        var name = $"u{Guid.NewGuid():N}";
        await server.InDb(async (db, _) =>
        {
            db.Users.Add(new User { Name = name, DisplayName = name, PasswordHash = Hash, Role = new Role { Name = name, Permissions = permissions }, Units = [.. units.Select(u => new UserUnit { UnitId = u })] });
            return await db.SaveChangesAsync();
        });
        var http = server.CreateDefaultClient(new CookieContainerHandler(jar));
        (await TrySignIn(http, name, Password)).EnsureSuccessStatusCode();
        return http;
    }

    private Task<Terminal> NewTerminal() => server.InDb(async (db, _) =>
    {
        var code = Guid.NewGuid().ToString("N")[..12];
        var t = new Terminal { Serial = code, Name = $"Gate {code}", Family = TerminalFamily.Fa, Unit = new Unit { Code = code, Name = $"Unit {code}", TypeId = (await db.UnitTypes.FirstAsync()).Id } };
        db.Terminals.Add(t);
        await db.SaveChangesAsync();
        return t;
    });

    private static async Task<string> Message(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString()!;

    [Fact]
    public async Task Many_tries_at_once_get_no_more_than_five_and_nobody_learns_which_accounts_exist()
    {
        await server.InDb(async (db, _) =>
        {
            db.Users.Add(new User { Name = "hurried", DisplayName = "Hurried", PasswordHash = Hash, Role = new Role { Name = "Hurried", Permissions = [] } });
            return await db.SaveChangesAsync();
        });
        var http = server.CreateClient();
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => TrySignIn(http, "hurried", "wrong")));
        var locked = await TrySignIn(http, "hurried", Password);
        var unknown = await TrySignIn(http, "nobody-here", Password);
        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized), (locked.StatusCode, unknown.StatusCode));
        Assert.Equal(await Message(unknown), await Message(locked));
    }

    [Fact]
    public async Task A_chosen_unit_narrows_lists_but_never_forms_or_rights()
    {
        var (mine, below, other) = await server.InDb(async (db, _) =>
        {
            var type = (await db.UnitTypes.FirstAsync()).Id;
            Unit New(Unit? parent = null) { var c = Guid.NewGuid().ToString("N")[..12]; return new() { Code = c, Name = $"Unit {c}", TypeId = type, Parent = parent }; }
            var top = New(); var sub = New(top); var far = New();
            db.Units.AddRange(top, sub, far);
            foreach (var u in new[] { top, sub, far }) db.Employees.Add(new Employee { EmpNo = u.Code, Name = "Focus Person", Unit = u, State = EmployeeState.Active });
            await db.SaveChangesAsync();
            return (top, sub, far);
        });
        var jar = new CookieContainer();
        Task<string> Read(HttpClient http, string path, int focus)
        {
            jar.Add(new Cookie(Focus.Cookie, $"{focus}", "/", http.BaseAddress!.Host));
            return http.GetStringAsync(path);
        }
        var all = await As(jar, [Permissions.PeopleView], [mine.Id, below.Id, other.Id]);
        const string list = "/api/people?size=200&q=Focus";
        var text = await Read(all, list, mine.Id);
        Assert.Contains(mine.Code, text); Assert.Contains(below.Code, text); Assert.DoesNotContain(other.Code, text);
        Assert.Contains(other.Code, await Read(all, list, 0));
        // forms still know every unit
        Assert.Contains(other.Code, await Read(all, "/api/choices", mine.Id));
        // somebody else's unit opens nothing, and is not a way around one's own
        jar = new CookieContainer();
        var few = await As(jar, [Permissions.PeopleView], [below.Id]);
        text = await Read(few, list, other.Id);
        Assert.DoesNotContain(other.Code, text); Assert.Contains(below.Code, text);
        Assert.DoesNotContain(mine.Code, await Read(few, list, mine.Id));
    }

    [Theory]
    [InlineData("GET", "/api/today/day", true), InlineData("GET", "/api/people", true), InlineData("GET", "/api/time/muster/export", true), InlineData("GET", "/api/reports/run/late/file", true), InlineData("GET", "/api/requests", true)]
    [InlineData("GET", "/api/reports/payroll/month", true), InlineData("POST", "/api/reports/payroll/export", true), InlineData("GET", "/api/terminals", true), InlineData("GET", "/api/live", true)]
    [InlineData("GET", "/api/people/12", false), InlineData("GET", "/api/setup/users", false), InlineData("GET", "/api/sharing", false), InlineData("GET", "/api/time/holidays", false), InlineData("GET", "/api/choices", false)]
    [InlineData("GET", "/api/terminals/3/people", false), InlineData("GET", "/api/bridge/state", false), InlineData("POST", "/api/people", false), InlineData("GET", "/api/reports/schedules", false), InlineData("GET", "/api/me/month", false)]
    public void Only_lists_follow_the_chosen_unit(string method, string path, bool narrowed) => Assert.Equal(narrowed, Focus.Counts(method, path));

    [Fact]
    public async Task A_right_password_forgets_the_wrong_ones()
    {
        await server.InDb(async (db, _) =>
        {
            db.Users.Add(new User { Name = "forgetful", DisplayName = "Forgetful", PasswordHash = Hash, Role = new Role { Name = "Forgetful", Permissions = [] } });
            return await db.SaveChangesAsync();
        });
        var http = server.CreateClient();
        for (var round = 0; round < 2; round++)
        {
            for (var i = 0; i < 4; i++) Assert.Equal(HttpStatusCode.Unauthorized, (await TrySignIn(http, "forgetful", "wrong")).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await TrySignIn(http, "forgetful", Password)).StatusCode);
        }
    }

    [Fact]
    public async Task Private_details_in_the_audit_trail_need_their_own_permission()
    {
        await server.InDb(async (db, _) =>
        {
            var unit = new Unit { Code = "P", Name = "Private", TypeId = (await db.UnitTypes.FirstAsync()).Id };
            db.Employees.Add(new Employee { EmpNo = "P1", Name = "Pia Test", Unit = unit, Private = new EmployeePrivate { AadhaarLast4 = "9876", BloodGroup = "AB-" } });
            return await db.SaveChangesAsync();
        });
        var units = await server.InDb((db, _) => db.Units.Select(u => u.Id).ToArrayAsync());
        async Task<string> Read(params string[] permissions) => await (await As(permissions, units)).GetStringAsync("/api/setup/audit?kind=EmployeePrivate");
        var (without, with) = (await Read("audit.view"), await Read("audit.view", "people.private"));
        Assert.Contains("9876", with);
        Assert.Contains("Aadhaar", without);
        Assert.DoesNotContain("9876", without);
        Assert.DoesNotContain("AB-", without);
    }

    [Fact]
    public async Task A_picture_of_somebody_unknown_is_only_for_the_unit_of_the_terminal()
    {
        var (here, elsewhere) = (await NewTerminal(), await NewTerminal());
        var file = await server.InDb(async (db, s) =>
        {
            await s.GetRequiredService<PunchIntake>().Add(new(new DateTime(2026, 3, 2, 9, 0, 0), PunchSource.Terminal) { DeviceNo = 987_654, TerminalId = here.Id, Photo = [0xFF, 0xD8, 0xFF, 0xE0] });
            return await db.PunchIssues.Where(i => i.TerminalId == here.Id).Select(i => i.PhotoId).SingleAsync();
        });
        Assert.Equal(HttpStatusCode.OK, (await (await As(["time.view"], here.UnitId)).GetAsync($"/api/files/{file}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await As(["time.view"], elsewhere.UnitId)).GetAsync($"/api/files/{file}")).StatusCode);
    }

    [Fact]
    public async Task The_short_lists_do_not_give_away_serial_numbers()
    {
        var t = await NewTerminal();
        var choices = await (await As([], t.UnitId)).GetFromJsonAsync<JsonElement>("/api/choices");
        Assert.False(choices.TryGetProperty("terminals", out _));
    }

    [Fact]
    public async Task A_second_device_with_the_serial_of_a_working_terminal_is_refused()
    {
        var t = await NewTerminal();
        var desk = server.Services.GetRequiredService<LinkDesk>();
        Task<Caller?> From(string address) => desk.Meet(t.Serial, TerminalFamily.Fa, address);
        Task<int> Open() => server.InDb((db, _) => db.Alerts.CountAsync(a => a.Key == $"terminal-double:{t.Id}" && a.ResolvedAt == null));

        Assert.NotNull(await From("192.0.2.20"));
        Assert.Null(await From("192.0.2.66"));
        Assert.NotNull(await From("192.0.2.20"));
        Assert.Equal(1, await Open());
        // also after a restart, when only the database remembers
        desk.Forget();
        Assert.Null(await From("192.0.2.66"));

        // silent for a while, then back with a new address
        await server.InDb((db, _) => db.Terminals.Where(x => x.Id == t.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.LastSeen, DateTimeOffset.UtcNow.AddMinutes(-6))));
        desk.Forget();
        Assert.NotNull(await From("192.0.2.66"));
        Assert.Equal(0, await Open());
    }

    [Fact]
    public async Task What_everybody_hears_says_nothing()
    {
        var live = server.Services.GetRequiredService<Live>();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var heard = live.Listen(stop.Token).GetAsyncEnumerator(stop.Token);
        var next = heard.MoveNextAsync();
        await server.InDb(async (_, s) => { await s.GetRequiredService<Alerts>().Raise("test-secret", Severity.Info, "A secret title"); return 0; });
        // other tests may send something for their own units meanwhile
        while (await next && heard.Current is not { Topic: "alert", UnitId: null }) next = heard.MoveNextAsync();
        Assert.Equal("{}", JsonSerializer.Serialize(heard.Current.Data));
    }

    [Fact]
    public async Task The_stored_mail_password_goes_to_no_other_server_and_never_unencrypted()
    {
        var http = await As(["setup.system"]);
        Task<HttpResponseMessage> Save(object values) => http.PutAsJsonAsync("/api/setup/settings", new { values });
        using var smtp = new TcpListener(IPAddress.Loopback, 0);
        smtp.Start();
        var port = ((IPEndPoint)smtp.LocalEndpoint).Port;
        Assert.Equal(HttpStatusCode.OK, (await Save(new Dictionary<string, object> { ["mail.host"] = "127.0.0.1", ["mail.port"] = port, ["mail.user"] = "sender", ["mail.password"] = "stored secret", ["mail.from"] = "sender@example.com" })).StatusCode);

        var refused = await Save(new Dictionary<string, object> { ["mail.host"] = "mail.example.com" });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("mail.password", await refused.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await Save(new Dictionary<string, object> { ["mail.from"] = "other@example.com" })).StatusCode);

        // a server that offers to sign in but no encryption
        List<string> said = [];
        var talk = Task.Run(async () =>
        {
            using var client = await smtp.AcceptTcpClientAsync();
            using var reader = new StreamReader(client.GetStream(), Encoding.ASCII);
            await using var writer = new StreamWriter(client.GetStream(), Encoding.ASCII) { AutoFlush = true, NewLine = "\r\n" };
            await writer.WriteLineAsync("220 test");
            while (await reader.ReadLineAsync() is { } line)
            {
                said.Add(line);
                await writer.WriteLineAsync(line.StartsWith("EHLO", StringComparison.Ordinal) ? "250-test\r\n250 AUTH PLAIN LOGIN" : "250 ok");
            }
        });
        var sent = await http.PostAsJsonAsync("/api/setup/settings/test-mail", new { to = "someone@example.com" });
        Assert.Equal(HttpStatusCode.Conflict, sent.StatusCode);
        Assert.Contains("no encryption", await Message(sent));
        try { await talk.WaitAsync(TimeSpan.FromSeconds(10)); } catch (IOException) { }
        Assert.DoesNotContain(said, l => l.StartsWith("AUTH", StringComparison.Ordinal));

        Assert.Equal(HttpStatusCode.OK, (await Save(new Dictionary<string, object> { ["mail.host"] = "" })).StatusCode);
    }

    [Fact]
    public async Task Only_administrators_make_administrators_and_there_can_be_several()
    {
        var (unit, adminRole, plain, boss) = await server.InDb(async (db, _) =>
        {
            var code = Guid.NewGuid().ToString("N")[..12];
            var u = new Unit { Code = code, Name = code, TypeId = (await db.UnitTypes.FirstAsync()).Id };
            var (role, admin) = (new Role { Name = code, Permissions = [] }, await db.Roles.FirstAsync(r => r.IsAdmin));
            var first = new User { Name = $"b{code}", DisplayName = "Boss", PasswordHash = Hash, Role = admin };
            db.AddRange(u, role, first);
            await db.SaveChangesAsync();
            return (u.Id, admin.Id, role.Id, first);
        });
        object Input(string name, int role) => new { name, displayName = name, roleId = role, employeeId = (int?)null, units = new[] { new { unitId = unit, withSubUnits = true } }, disabled = false, validUntil = (DateOnly?)null };
        static string New() => $"n{Guid.NewGuid():N}";
        async Task<JsonElement> Made(HttpResponseMessage r) { r.EnsureSuccessStatusCode(); return await r.Content.ReadFromJsonAsync<JsonElement>(); }

        // every right there is, but not an administrator
        var hr = await As([.. Permissions.All.Select(p => p.Key)], unit);
        await server.InDb(async (db, _) => await db.Set<UserUnit>().Where(x => x.UnitId == unit).ExecuteUpdateAsync(x => x.SetProperty(y => y.WithSubUnits, true)));
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.PostAsJsonAsync("/api/setup/users", Input(New(), adminRole))).StatusCode);
        var name = New();
        var made = await Made(await hr.PostAsJsonAsync("/api/setup/users", Input(name, plain)));
        var (id, known) = (made.GetProperty("id").GetInt32(), made.GetProperty("password").GetString()!);
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.PutAsJsonAsync($"/api/setup/users/{id}", Input(name, adminRole))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await hr.PostAsync($"/api/setup/users/{boss.Id}/password", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await hr.PutAsJsonAsync($"/api/setup/users/{boss.Id}", Input(boss.Name, plain))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.PutAsJsonAsync($"/api/setup/roles/{adminRole}", new { name = "Mine", description = "", permissions = Array.Empty<string>() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.PostAsJsonAsync("/api/bridge/import", new { users = true })).StatusCode);

        // administrators make others, who can do the same
        var http = server.CreateClient();
        (await TrySignIn(http, boss.Name, Password)).EnsureSuccessStatusCode();
        await Made(await http.PostAsJsonAsync("/api/setup/users", Input(New(), adminRole)));
        // whoever made the account knows its password, even after choosing "their own", and may still be signed in with it
        var asRavi = server.CreateDefaultClient(new CookieContainerHandler(new CookieContainer()));
        (await TrySignIn(asRavi, name, known)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await asRavi.PostAsJsonAsync("/api/auth/password", new { current = known, @new = "chosen by somebody else" })).StatusCode);
        await server.InDb(async (db, _) => { db.Add(new ReportSchedule { Name = name, Report = "daily", Options = "{}", UserId = id, Recipients = ["somebody@example.com"] }); return await db.SaveChangesAsync(); });
        var promoted = await Made(await http.PutAsJsonAsync($"/api/setup/users/{id}", Input(name, adminRole)));
        Assert.False(await server.InDb((db, _) => db.ReportSchedules.Where(s => s.UserId == id).Select(s => s.Enabled).SingleAsync()));
        Assert.Equal(HttpStatusCode.Unauthorized, (await asRavi.GetAsync("/api/setup/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await TrySignIn(server.CreateClient(), name, "chosen by somebody else")).StatusCode);
        (await TrySignIn(server.CreateClient(), name, promoted.GetProperty("password").GetString()!)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await hr.PostAsync($"/api/setup/users/{id}/password", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await http.PutAsJsonAsync($"/api/setup/users/{id}", Input(name, plain))).StatusCode);
    }
}

/// <summary>A server where nobody has an account yet.</summary>
public sealed class FirstAccountTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task Without_the_code_only_this_computer_makes_the_first_account()
    {
        var http = server.CreateClient();
        async Task<bool> NeedsCode(string host) => (await (await http.SendAsync(new(HttpMethod.Get, "/api/auth/state") { Headers = { Host = host } })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("needsCode").GetBoolean();
        Assert.False(await NeedsCode("localhost:5080"));
        Assert.False(await NeedsCode("127.0.0.1:5080"));
        // a proxy on this computer, or a website whose name points to it
        Assert.True(await NeedsCode("attendance.example.com"));
        var r = await http.SendAsync(new(HttpMethod.Post, "/api/auth/setup") { Headers = { Host = "attendance.example.com" }, Content = JsonContent.Create(new { displayName = "Someone", name = "someone", password = "a long test sentence", code = "123456" }) });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.False(await server.InDb((db, _) => db.Users.AnyAsync()));
        // nobody is asked for a company: the top units give the name until one is entered
        await server.InDb(async (db, _) =>
        {
            var type = (await db.UnitTypes.FirstAsync()).Id;
            var top = new Unit { Code = "B", Name = "Beta Mills", TypeId = type };
            db.Units.AddRange(top, new Unit { Code = "A", Name = "Alpha Mills", TypeId = type }, new Unit { Code = "C", Name = "Below", TypeId = type, Parent = top });
            return await db.SaveChangesAsync();
        });
        Assert.Equal("Alpha Mills, Beta Mills", (await http.GetFromJsonAsync<JsonElement>("/api/auth/state")).GetProperty("company").GetString());
        // the sign-in page can say something else, or nothing
        foreach (var (line, shown) in new[] { ("Welcome", "Welcome"), ("-", ""), ("", "Alpha Mills, Beta Mills") })
        {
            await server.InDb(async (db, s) => { await s.GetRequiredService<FaceMarq.Platform.Settings>().Set(db, "company.signIn", line); return 0; });
            Assert.Equal(shown, (await http.GetFromJsonAsync<JsonElement>("/api/auth/state")).GetProperty("company").GetString());
        }

        // the only administrator can neither end some day nor be switched off
        var me = await server.InDb(async (db, _) =>
        {
            var u = new User { Name = "only", DisplayName = "Only", PasswordHash = Passwords.Hash("a long test sentence"), RoleId = (await db.Roles.FirstAsync(r => r.IsAdmin)).Id };
            db.Users.Add(u);
            await db.SaveChangesAsync();
            return u;
        });
        (await http.PostAsJsonAsync("/api/auth/sign-in", new { name = "only", password = "a long test sentence" })).EnsureSuccessStatusCode();
        var ending = await http.PutAsJsonAsync($"/api/setup/users/{me.Id}", new { name = "only", displayName = "Only", roleId = me.RoleId, employeeId = (int?)null, units = Array.Empty<object>(), disabled = false, validUntil = DateOnly.FromDateTime(DateTime.Now).AddDays(30) });
        Assert.Equal(HttpStatusCode.Conflict, ending.StatusCode);
        Assert.Null(await server.InDb((db, _) => db.Users.Where(u => u.Id == me.Id).Select(u => u.ValidUntil).SingleAsync()));
    }

    [Fact]
    public void Alerts_that_come_together_go_out_in_one_mail()
    {
        Assert.Equal(["a@example.com", "b@example.com"], FaceMarq.Platform.AlertPost.Addresses(" a@example.com \r\nb@example.com\n"));
        var one = FaceMarq.Platform.AlertPost.Letter([("Gate 1 is offline", "No contact since 08:10.")]);
        Assert.Equal("FaceMarQ: Gate 1 is offline", one.Subject);
        Assert.StartsWith("Gate 1 is offline\nNo contact since 08:10.\n\n", one.Text);
        Assert.Equal("FaceMarQ: 2 alerts", FaceMarq.Platform.AlertPost.Letter([("A", null), ("B", null)]).Subject);
    }
}
