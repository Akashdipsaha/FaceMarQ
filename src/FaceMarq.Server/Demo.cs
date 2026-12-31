using FaceMarq.Core.Access;
using FaceMarq.Core.Attendance;
using FaceMarq.Data;
using FaceMarq.Platform;
using Microsoft.EntityFrameworkCore;

namespace FaceMarq.Server;

/// <summary>A made-up textile company with ten weeks of attendance, for trying FaceMarQ out. Nobody in it exists.</summary>
public static class Demo
{
    private static readonly string[] First = ["Asha", "Biren", "Chandan", "Dipa", "Elias", "Farida", "Gopal", "Hema", "Imran", "Jyoti", "Kiran", "Lata", "Mohan", "Nila", "Omar", "Priya", "Rafiq", "Sunita", "Tarun", "Uma", "Vikram", "Wahida", "Yusuf", "Zoya", "Anil", "Bina", "Debu", "Esha", "Ganesh", "Ira"];
    private static readonly string[] Last = ["Verma", "Kalita", "Rao", "Nath", "Tudu", "Khatun", "Shaw", "Pillai", "Ali", "Das", "Oraon", "Bose", "Mondal", "Singh", "Lama", "Roy", "Hansda", "Joshi", "Sheikh", "Murmu"];

    public static async Task Fill(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Db>();
        var clock = scope.ServiceProvider.GetRequiredService<Clock>();
        if (await db.Employees.AnyAsync()) { Console.WriteLine("This database already has people in it. The demo needs an empty one."); return; }
        var r = new Random(42);
        var today = clock.Today;
        var start = today.AddDays(-70);
        var now = DateTimeOffset.UtcNow;

        var types = await db.UnitTypes.OrderBy(t => t.Id).ToListAsync();
        var contact = new Contact { Name = "Meera Sen", Phone = "+91 90000 00000", Email = "meera@example.com" };
        var calendar = new HolidayGroup { Name = "Bluewater holidays", Holidays = [new() { Name = "Founders' Day", Date = today.AddDays(-24) }, new() { Name = "Harvest Festival", Date = today.AddDays(-45) }, new() { Name = "Republic Day", Date = new DateOnly(today.Year + 1, 1, 26) }] };
        var company = new Unit { Code = "BWT", Name = "Bluewater Textiles", Type = types[0], Contact = contact, HolidayGroup = calendar };
        Unit Branch(string code, string name) => new() { Code = code, Name = name, Type = types[1], Parent = company, Contact = contact, HolidayGroup = calendar };
        Unit[] units = [Branch("NM", "North Mill"), Branch("RM", "River Mill"), Branch("HO", "Head Office"), Branch("WS", "Workshop")];
        db.Units.Add(company); db.Units.AddRange(units);

        Shift S(string code, string name, int from, int to, int grace = 15) => new() { Code = code, Name = name, StartsAt = from, EndsAt = to, LateAfter = from + grace, LateFrom = from, EarlyBefore = to };
        var (a, b, c, g) = (S("A", "Morning", 360, 840), S("B", "Afternoon", 840, 1320), S("C", "Night", 1320, 360), S("G", "General", 570, 1080));
        db.Shifts.AddRange(a, b, c, g);
        ListItem L(ListKind k, string code, string name) => db.ListItems.Add(new ListItem { Kind = k, Code = code, Name = name }).Entity;
        ListItem[] mill = [L(ListKind.Department, "SPN", "Spinning"), L(ListKind.Department, "WVG", "Weaving"), L(ListKind.Department, "BAT", "Batching"), L(ListKind.Department, "FIN", "Finishing"), L(ListKind.Department, "MNT", "Maintenance")];
        ListItem[] office = [L(ListKind.Department, "ACC", "Accounts"), L(ListKind.Department, "HR", "Human Resources"), L(ListKind.Department, "IT", "IT"), L(ListKind.Department, "SAL", "Sales")];
        ListItem[] jobs = [L(ListKind.Designation, "OPR", "Operator"), L(ListKind.Designation, "HLP", "Helper"), L(ListKind.Designation, "FIT", "Fitter"), L(ListKind.Designation, "SUP", "Supervisor")];
        ListItem[] desks = [L(ListKind.Designation, "OFF", "Officer"), L(ListKind.Designation, "MGR", "Manager"), L(ListKind.Designation, "CLK", "Clerk")];
        var staff = L(ListKind.Category, "STF", "Staff"); var worker = L(ListKind.Category, "WRK", "Worker");
        L(ListKind.Grade, "G1", "Grade 1"); L(ListKind.Batch, "PRM", "Permanent");
        await db.SaveChangesAsync();

        var auto = new AutoGroup
        {
            Name = "Mill shifts", DefaultShiftId = a.Id, Shifts = [new() { ShiftId = a.Id, OutLimit = 240 }, new() { ShiftId = b.Id, OutLimit = 240 }, new() { ShiftId = c.Id, OutLimit = 240 }],
            Windows = [new() { FromTime = 0, ToTime = 239, ShiftId = c.Id }, new() { FromTime = 240, ToTime = 719, ShiftId = a.Id }, new() { FromTime = 720, ToTime = 1199, ShiftId = b.Id }, new() { FromTime = 1200, ToTime = 1439, ShiftId = c.Id }],
        };
        db.AutoGroups.Add(auto);
        Terminal T(string serial, string name, Unit unit, TerminalFamily f, string model, double minutesAgo) => db.Terminals.Add(new Terminal { Serial = serial, Name = name, Unit = unit, Family = f, Model = model, Contact = contact, CreatedAt = now.AddDays(-200), LastSeen = now.AddMinutes(-minutesAgo), Address = "192.0.2." + r.Next(10, 90) }).Entity;
        Terminal[] terminals = [T("9900000000000001", "North Mill gate", units[0], TerminalFamily.Fa, "FT200W", 1), T("9900000000000002", "River Mill gate", units[1], TerminalFamily.Fa, "FT200W", 2), T("9900000000000003", "Head Office door", units[2], TerminalFamily.Vf, "VF100X", 1), T("9900000000000004", "Workshop", units[3], TerminalFamily.Fa, "F710X", 60 * 30)];
        await db.SaveChangesAsync();
        // they have called this server itself; without that they would count as not connected yet
        var settings = scope.ServiceProvider.GetRequiredService<Settings>();
        foreach (var t in terminals) await settings.Set(db, $"terminals.facts.{t.Id}", new { LinkedAt = t.CreatedAt, Strangers = 0, SettledAt = t.CreatedAt });

        List<(Employee E, Unit Unit, bool Office, int Turn, double Care)> people = [];
        for (var i = 0; i < 180; i++)
        {
            var unit = i < 80 ? units[0] : i < 135 ? units[1] : i < 160 ? units[2] : units[3];
            var desk = unit == units[2];
            var joined = today.AddDays(-r.Next(60, 4000));
            var e = new Employee
            {
                EmpNo = $"{unit.Code}{1001 + i}", DeviceNo = 1001 + i, Name = $"{First[i * 7 % First.Length]} {Last[(i * 3 + i / 30) % Last.Length]}", UnitId = unit.Id, JoinDate = joined, CreatedAt = now.AddDays(-100),
                Gender = r.Next(3) == 0 ? Gender.Female : Gender.Male, Department = desk ? office[i % 4] : mill[i % 5], Designation = desk ? desks[i % 3] : i % 14 == 0 ? jobs[3] : jobs[i % 3], Category = desk ? staff : worker, MayPunchByPhone = desk && i % 4 == 0,
                Rules = [new WorkRule { Since = joined, Mode = desk || i % 9 == 0 ? ShiftMode.Fixed : ShiftMode.Auto, ShiftId = desk || i % 9 == 0 ? g.Id : null, AutoGroupId = desk || i % 9 == 0 ? null : auto.Id, Rest = desk ? "7;2:6;4:6" : $"{1 + i % 7}", Hours = desk ? HoursMode.FirstInToLastOut : HoursMode.EveryPair, OvertimeApplies = !desk }],
                Units = [new EmployeeUnit { UnitId = unit.Id, Since = joined, CreatedAt = now }],
            };
            db.Employees.Add(e);
            people.Add((e, unit, desk || i % 9 == 0, i % 3, 0.86 + r.NextDouble() * 0.13));
        }
        await db.SaveChangesAsync();
        db.TerminalPeople.AddRange(people.Select((p, i) => new TerminalPerson { TerminalId = terminals[Array.IndexOf(units, p.Unit)].Id, EmployeeId = p.E.Id, State = OnTerminal.Present, HasFace = i % 17 != 0, UpdatedAt = now }));

        var gone = people[^1].E;
        (gone.State, gone.LeftOn, gone.LeftReason) = (EmployeeState.Left, today.AddDays(-20), LeavingReason.Resigned);
        db.Leavings.Add(new Leaving { EmployeeId = gone.Id, LeftOn = gone.LeftOn.Value, Reason = LeavingReason.Resigned, CreatedAt = now });

        HashSet<(int, DateTime)> seen = [];
        foreach (var (e, unit, desk, turn, care) in people)
        {
            var rest = RestDays.Parse(e.Rules[0].Rest);
            for (var d = start; d <= today; d = d.AddDays(1))
            {
                var off = rest.Includes(d) || calendar.Holidays.Any(h => h.Date == d);
                if (r.NextDouble() > (off ? 0.04 : care) || d > gone.LeftOn && e == gone) continue;
                var shift = desk ? g : ((turn + (d.DayNumber - start.DayNumber) / 7) % 3) switch { 0 => a, 1 => b, _ => c };
                var length = shift.EndsAt > shift.StartsAt ? shift.EndsAt - shift.StartsAt : shift.EndsAt + 1440 - shift.StartsAt;
                var began = d.ToDateTime(TimeOnly.MinValue).AddMinutes(shift.StartsAt + (r.Next(9) == 0 ? r.Next(18, 55) : r.Next(-16, 10))).AddSeconds(r.Next(60));
                List<DateTime> times = [began];
                if (r.Next(28) != 0) times.Add(began.Date.AddMinutes(began.TimeOfDay.TotalMinutes).AddMinutes(length + (r.Next(12) == 0 ? -r.Next(25, 90) : r.Next(8) == 0 ? r.Next(40, 130) : r.Next(12, 24))));
                foreach (var t in times.Where(t => t <= clock.Now && seen.Add((e.Id, t))))
                    db.Punches.Add(new Punch { EmployeeId = e.Id, At = t, Day = d, TerminalId = terminals[Array.IndexOf(units, unit)].Id, Source = PunchSource.Terminal, Verified = VerifiedBy.Face, ReceivedAt = clock.ToUtc(t).AddSeconds(20) });
            }
        }
        for (var i = 0; i < 6; i++)
            db.PunchIssues.Add(new PunchIssue { At = clock.Now.AddHours(-3 * i - 1), TerminalId = terminals[i % 3].Id, DeviceNo = 7000 + i, Kind = i % 3 == 0 ? IssueKind.NotRecognised : IssueKind.UnknownNumber, ReceivedAt = now });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        foreach (var (t, last) in (await db.Punches.GroupBy(p => p.TerminalId).Select(x => new { x.Key, Last = x.Max(p => p.At) }).ToListAsync()).Select(x => (x.Key, x.Last)))
            await db.Terminals.Where(x => x.Id == t).ExecuteUpdateAsync(s => s.SetProperty(x => x.LastPunchAt, last));

        // accounts for each kind of user; the password only exists in demo databases
        var hash = Passwords.Hash("bluewater-demo");
        var roles = await db.Roles.ToDictionaryAsync(x => x.Name);
        User U(string name, string shown, string role, int? employee, params Unit[] sees) => new() { Name = name, DisplayName = shown, PasswordHash = hash, RoleId = roles[role].Id, EmployeeId = employee, CreatedAt = now, Units = [.. sees.Select(u => new UserUnit { UnitId = u.Id })] };
        var boss = people[136].E; var worker1 = people[5].E;
        db.Users.AddRange(U("admin", "Demo Admin", "Administrator", null), U("hr", boss.Name, "HR manager", boss.Id, company), U("northhr", "North Mill HR", "Unit HR", null, units[0]), U("tech", "Terminal Technician", "Terminal technician", null, company), U("worker", worker1.Name, "Employee", worker1.Id));
        await db.SaveChangesAsync();
        var hr = await db.Users.SingleAsync(u => u.Name == "hr");
        db.Approvers.Add(new Approver { UserId = hr.Id, UnitId = company.Id });
        var leave = await db.LeaveTypes.OrderBy(l => l.Id).FirstAsync();
        db.Requests.AddRange(
            new Request { Kind = RequestKind.Leave, EmployeeId = worker1.Id, FirstDay = today.AddDays(3), LastDay = today.AddDays(4), LeaveTypeId = leave.Id, Reason = "Family wedding", CreatedAt = now.AddHours(-5) },
            new Request { Kind = RequestKind.MissedPunch, EmployeeId = people[20].E.Id, FirstDay = today.AddDays(-2), LastDay = today.AddDays(-2), OutAt = today.AddDays(-2).ToDateTime(new TimeOnly(18, 5)), Reason = "Terminal queue was long, I forgot to punch out", CreatedAt = now.AddHours(-20) },
            new Request { Kind = RequestKind.Duty, EmployeeId = people[140].E.Id, FirstDay = today.AddDays(1), LastDay = today.AddDays(1), Reason = "Visit to a supplier", CreatedAt = now.AddHours(-2) });
        await db.SaveChangesAsync();
        await scope.ServiceProvider.GetRequiredService<Settings>().Set(db, "company.name", "Bluewater Textiles");
        await scope.ServiceProvider.GetRequiredService<DayKeeper>().Rebuild([.. people.Select(p => p.E.Id)], start, today);
        Console.WriteLine($"Demo ready: {people.Count} made-up people, {seen.Count} punches. Users admin, hr, northhr, tech and worker; the password is in docs/demo.md.");
    }
}
