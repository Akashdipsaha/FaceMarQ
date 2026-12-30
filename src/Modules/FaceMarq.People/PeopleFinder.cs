using FaceMarq.People.Api;

namespace FaceMarq.People;

/// <summary>The filters of the directory, as they stand in the address.</summary>
internal sealed record PeopleFilter(string? Q, int[]? Unit, bool? OnlyUnit, int[]? Department, int[]? Designation, int[]? Grade, int[]? Batch, int[]? Category, string? Rule, string? State, bool? NoFace, bool? NeverPunched, int? NotSeen, int? Documents, DateOnly? JoinedFrom, DateOnly? LeftFrom, string? Sort, bool? Desc);

/// <summary>Finds people by the directory's filters and gathers what a list shows about them.</summary>
public sealed class PeopleFinder(Db db, Clock clock)
{
    internal async Task<IQueryable<Employee>> Find(PeopleFilter f)
    {
        var today = clock.Today;
        var q = db.Employees.AsNoTracking();
        if (f.Unit is { Length: > 0 } roots)
        {
            var units = f.OnlyUnit == true ? roots : await UnitTree.Below(db, roots);
            q = q.Where(e => units.Contains(e.UnitId));
        }
        if (f.Department is { Length: > 0 } dep) q = q.Where(e => e.DepartmentId != null && dep.Contains(e.DepartmentId.Value));
        if (f.Designation is { Length: > 0 } des) q = q.Where(e => e.DesignationId != null && des.Contains(e.DesignationId.Value));
        if (f.Grade is { Length: > 0 } grade) q = q.Where(e => e.GradeId != null && grade.Contains(e.GradeId.Value));
        if (f.Batch is { Length: > 0 } batch) q = q.Where(e => e.BatchId != null && batch.Contains(e.BatchId.Value));
        if (f.Category is { Length: > 0 } cat) q = q.Where(e => e.CategoryId != null && cat.Contains(e.CategoryId.Value));
        q = f.State switch
        {
            "all" => q,
            "left" => q.Where(e => e.State == EmployeeState.Left),
            "blocked" => q.Where(e => e.State == EmployeeState.Active && e.BlockedFrom != null && (e.BlockedUntil == null || e.BlockedUntil >= today)),
            _ => q.Where(e => e.State == EmployeeState.Active),
        };
        if ((f.Q ?? "").Trim() is { Length: > 0 } text)
            foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(6))
            {
                var like = $"%{word.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
                q = q.Where(e => EF.Functions.ILike(e.Name, like) || EF.Functions.ILike(e.EmpNo, like) || EF.Functions.ILike(e.CardNo!, like) || EF.Functions.ILike(e.Phone!, like) || e.DeviceNo.ToString() == word);
            }
        if (f.Rule is { Length: > 0 } rule)
        {
            var number = int.TryParse(rule.AsSpan(1), out var n) ? n : 0;
            var current = db.WorkRules.Where(r => r.Since <= today && !db.WorkRules.Any(o => o.EmployeeId == r.EmployeeId && o.Since <= today && o.Since > r.Since));
            q = rule switch
            {
                "none" => q.Where(e => !current.Any(r => r.EmployeeId == e.Id)),
                "flexible" => q.Where(e => current.Any(r => r.EmployeeId == e.Id && r.Mode == ShiftMode.Flexible)),
                ['s', ..] => q.Where(e => current.Any(r => r.EmployeeId == e.Id && r.Mode == ShiftMode.Fixed && r.ShiftId == number)),
                _ => q.Where(e => current.Any(r => r.EmployeeId == e.Id && r.Mode == ShiftMode.Auto && r.AutoGroupId == number)),
            };
        }
        if (f.NoFace == true) q = NoFace(q);
        if (f.NeverPunched == true) q = q.Where(e => !db.Punches.Any(p => p.EmployeeId == e.Id && p.State != PunchState.Removed));
        if (f.NotSeen is > 0 and var days) q = NotSeen(q, days);
        if (f.Documents is >= 0 and var ahead) q = DocumentsEnding(q, ahead);
        if (f.JoinedFrom is { } joined) q = q.Where(e => e.JoinDate >= joined && e.JoinDate <= today);
        if (f.LeftFrom is { } left) q = q.Where(e => e.LeftOn >= left && e.LeftOn <= today);
        return q;
    }

    /// <summary>No face stored here, and no terminal reports one.</summary>
    internal IQueryable<Employee> NoFace(IQueryable<Employee> q) => q.Where(e => !db.Faces.Any(x => x.EmployeeId == e.Id) && !db.DeviceTemplates.Any(x => x.EmployeeId == e.Id) && !db.TerminalPeople.Any(x => x.EmployeeId == e.Id && x.HasFace));

    internal IQueryable<Employee> NotSeen(IQueryable<Employee> q, int days)
    {
        var since = clock.Today.AddDays(-days);
        var from = since.ToDateTime(TimeOnly.MinValue);
        return q.Where(e => (e.JoinDate == null || e.JoinDate <= since) && !db.Punches.Any(p => p.EmployeeId == e.Id && p.At >= from && p.State != PunchState.Removed));
    }

    /// <summary>The newest document of a kind counts; one that was renewed is no reason to act.</summary>
    internal IQueryable<Employee> DocumentsEnding(IQueryable<Employee> q, int days)
    {
        var until = clock.Today.AddDays(days);
        return q.Where(e => db.EmployeeDocuments.Any(d => d.EmployeeId == e.Id && d.ValidUntil <= until && !db.EmployeeDocuments.Any(o => o.EmployeeId == e.Id && o.Kind == d.Kind && o.ValidUntil > d.ValidUntil)));
    }

    internal IQueryable<int> Sort(IQueryable<Employee> q, string? key, bool desc)
    {
        IOrderedQueryable<Employee> By<T>(System.Linq.Expressions.Expression<Func<Employee, T>> value) => desc ? q.OrderByDescending(value) : q.OrderBy(value);
        IOrderedQueryable<Employee> Last<T>(System.Linq.Expressions.Expression<Func<Employee, bool>> empty, System.Linq.Expressions.Expression<Func<Employee, T>> value) => desc ? q.OrderBy(empty).ThenByDescending(value) : q.OrderBy(empty).ThenBy(value);
        var sorted = key switch
        {
            "empNo" => By(e => e.EmpNo),
            "deviceNo" => Last(e => e.DeviceNo == null, e => e.DeviceNo),
            "unit" => By(e => e.Unit!.Name),
            "department" => Last(e => e.DepartmentId == null, e => e.Department!.Name),
            "designation" => Last(e => e.DesignationId == null, e => e.Designation!.Name),
            "grade" => Last(e => e.GradeId == null, e => e.Grade!.Name),
            "batch" => Last(e => e.BatchId == null, e => e.Batch!.Name),
            "category" => Last(e => e.CategoryId == null, e => e.Category!.Name),
            "joinDate" => Last(e => e.JoinDate == null, e => e.JoinDate),
            "birthDate" => Last(e => e.BirthDate == null, e => e.BirthDate),
            "leftOn" => Last(e => e.LeftOn == null, e => e.LeftOn),
            "lastPunch" => Last(e => !db.Punches.Any(p => p.EmployeeId == e.Id && p.State != PunchState.Removed), e => db.Punches.Where(p => p.EmployeeId == e.Id && p.State != PunchState.Removed).Max(p => (DateTime?)p.At)),
            _ => By(e => e.Name),
        };
        return sorted.ThenBy(e => e.Name).ThenBy(e => e.Id).Select(e => e.Id);
    }

    /// <summary>Everything a list may show, in the order of the ids given.</summary>
    internal async Task<List<PersonRow>> Rows(IReadOnlyList<int> ids)
    {
        var today = clock.Today;
        var people = await db.Employees.AsNoTracking().Where(e => ids.Contains(e.Id)).Select(e => new
        {
            e.Id, e.EmpNo, e.DeviceNo, e.CardNo, e.Name, e.PhotoId, e.UnitId, Unit = e.Unit!.Name, Department = e.Department!.Name, Designation = e.Designation!.Name, Grade = e.Grade!.Name, Batch = e.Batch!.Name, Category = e.Category!.Name,
            e.Gender, e.BirthDate, e.JoinDate, e.Phone, e.Email, e.MayPunchByPhone, e.State, e.LeftOn, e.LeftReason, e.BlockedFrom, e.BlockedUntil,
            HasFace = db.Faces.Any(x => x.EmployeeId == e.Id) || db.DeviceTemplates.Any(x => x.EmployeeId == e.Id) || db.TerminalPeople.Any(x => x.EmployeeId == e.Id && x.HasFace),
            LastPunch = db.Punches.Where(p => p.EmployeeId == e.Id && p.State != PunchState.Removed).Max(p => (DateTime?)p.At),
        }).ToDictionaryAsync(e => e.Id);
        var rules = (await db.WorkRules.AsNoTracking().Include(r => r.Shift).Include(r => r.AutoGroup).Include(r => r.HolidayGroup).Where(r => ids.Contains(r.EmployeeId) && r.Since <= today).ToListAsync()).GroupBy(r => r.EmployeeId).ToDictionary(g => g.Key, g => g.MaxBy(r => r.Since)!);
        var moves = (await db.EmployeeUnits.AsNoTracking().Where(u => ids.Contains(u.EmployeeId) && u.Since > today).ToListAsync()).GroupBy(u => u.EmployeeId).ToDictionary(g => g.Key, g => g.MinBy(u => u.Since)!);
        var documents = (await db.EmployeeDocuments.AsNoTracking().Where(d => ids.Contains(d.EmployeeId)).Select(d => new { d.EmployeeId, d.Kind, d.ValidUntil }).ToListAsync()).GroupBy(d => (d.EmployeeId, d.Kind)).Select(g => g.MaxBy(d => d.ValidUntil)!).GroupBy(d => d.EmployeeId).ToDictionary(g => g.Key, g => g.MinBy(d => d.ValidUntil)!);
        var names = moves.Count > 0 ? await UnitNames() : [];
        return [.. ids.Where(people.ContainsKey).Select(id =>
        {
            var e = people[id];
            var move = moves.GetValueOrDefault(id);
            var paper = documents.GetValueOrDefault(id);
            return new PersonRow(id, e.EmpNo, e.DeviceNo, e.CardNo, e.Name, e.PhotoId, e.UnitId, e.Unit, e.Department, e.Designation, e.Grade, e.Batch, e.Category, e.Gender, e.BirthDate, e.JoinDate, e.Phone, e.Email, e.MayPunchByPhone,
                e.State, e.LeftOn, e.LeftReason, e.BlockedFrom, e.BlockedUntil, e.HasFace, e.LastPunch, rules.TryGetValue(id, out var r) ? Show(r) : null, move?.Since, move is null ? null : names.GetValueOrDefault(move.UnitId), paper?.Kind, paper?.ValidUntil);
        })];
    }

    /// <summary>Of every unit: a person may come from or go to one the user does not see, and its name is needed to say so.</summary>
    internal Task<Dictionary<int, string>> UnitNames() => db.Units.IgnoreQueryFilters().AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Name);

    internal static PersonRule Show(WorkRule r) => new(r.Since, r.Mode, r.ShiftId, r.Shift?.Code, r.Shift?.Name, r.Shift?.EarlyBefore is null ? null : r.Shift.StartsAt, r.Shift?.EarlyBefore is null ? null : r.Shift.EndsAt,
        r.AutoGroupId, r.AutoGroup?.Name, r.Rest, r.HolidayGroupId, r.HolidayGroup?.Name, r.Hours, r.LateApplies, r.OvertimeApplies, r.OnePunchIsEnough, r.EarlyArrivalCounts);
}
