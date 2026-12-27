using FaceMarq.Data;
using Microsoft.EntityFrameworkCore;

namespace FaceMarq.Platform;

/// <summary>A punch as it arrives. Give the employee, or the number the terminal knows.</summary>
public sealed record NewPunch(DateTime At, PunchSource Source)
{
    public int? EmployeeId { get; init; }
    public long? DeviceNo { get; init; }
    public string? Name { get; init; }
    public int? TerminalId { get; init; }
    public string? SourceRef { get; init; }
    public VerifiedBy Verified { get; init; }
    public float? Score { get; init; }
    public byte[]? Photo { get; init; }
    public double? Latitude { get; init; }
    public double? Longitude { get; init; }
    public string? Note { get; init; }
    /// <summary>Kept, but not counted until someone approves it.</summary>
    public bool NeedsApproval { get; init; }
    public int? CreatedById { get; init; }
}

public enum PunchOutcome { Counted, Waiting, Repeat, Unknown, Blocked, Left, WrongClock }

public sealed record PunchResult(PunchOutcome Outcome, long? PunchId = null, int? EmployeeId = null, string? Name = null);

/// <summary>The one door for punches from everywhere: terminals, kiosks, phones, corrections.</summary>
public sealed class PunchIntake(Db db, DayKeeper days, Clock clock, Files files, Settings settings, Live live)
{
    public async Task<PunchResult> Add(NewPunch n)
    {
        var results = await AddMany([n]);
        return results[0];
    }

    /// <summary>For a terminal that catches up. Days are worked out once at the end.</summary>
    public async Task<IReadOnlyList<PunchResult>> AddMany(IReadOnlyList<NewPunch> list)
    {
        var numbers = list.Where(n => n.DeviceNo is not null).Select(n => n.DeviceNo!.Value).Distinct().ToList();
        var given = list.Where(n => n.EmployeeId is not null).Select(n => n.EmployeeId!.Value).Distinct().ToList();
        var people = await db.Employees.IgnoreQueryFilters().AsNoTracking().Where(e => given.Contains(e.Id) || (e.DeviceNo != null && numbers.Contains(e.DeviceNo.Value)))
            .Select(e => new { e.Id, e.DeviceNo, e.Name, e.EmpNo, e.UnitId, e.LeftOn, e.BlockedFrom, e.BlockedUntil, e.PhotoId }).ToListAsync();
        var results = new PunchResult[list.Count];
        List<(DateTime At, Action Send)> news = [];

        await using var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync() : null;
        await DayKeeper.Lock(db, people.Select(p => p.Id));
        Dictionary<int, (DateOnly From, DateOnly To)> touched = [];
        for (var i = 0; i < list.Count; i++)
        {
            var n = list[i] with { At = new DateTime(list[i].At.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond) };
            var who = people.FirstOrDefault(p => n.EmployeeId is { } id ? p.Id == id : p.DeviceNo == n.DeviceNo);
            var date = DateOnly.FromDateTime(n.At);
            PunchOutcome? refused = n.At > clock.Now.AddMinutes(10) || n.At.Year < 2015 ? PunchOutcome.WrongClock
                : who is null ? PunchOutcome.Unknown
                : who.LeftOn < date ? PunchOutcome.Left
                : who.BlockedFrom <= date && !(who.BlockedUntil < date) ? PunchOutcome.Blocked : null;
            if (refused is { } why)
            {
                if (!await db.PunchIssues.IgnoreQueryFilters().AnyAsync(x => x.At == n.At && x.TerminalId == n.TerminalId && x.DeviceNo == n.DeviceNo))
                {
                    db.PunchIssues.Add(new PunchIssue
                    {
                        At = n.At, TerminalId = n.TerminalId, DeviceNo = n.DeviceNo ?? who?.DeviceNo, Name = who?.Name ?? n.Name?.Trim(), EmployeeId = who?.Id, ReceivedAt = clock.Utc, Note = n.Note,
                        Kind = why switch { PunchOutcome.WrongClock => IssueKind.WrongClock, PunchOutcome.Unknown => IssueKind.UnknownNumber, PunchOutcome.Left => IssueKind.Left, _ => IssueKind.Blocked },
                        PhotoId = n.Photo is null ? null : await files.Add(db, n.Photo, Files.PictureType(n.Photo), "punch", who?.Id, clock.Today.AddDays(30)),
                    });
                    await db.SaveChangesAsync();
                }
                results[i] = new(why, null, who?.Id, who?.Name);
                continue;
            }
            var known = await db.Punches.IgnoreQueryFilters().AsNoTracking().Where(p => p.EmployeeId == who!.Id && p.At == n.At && p.TerminalId == n.TerminalId).Select(p => (long?)p.Id).FirstOrDefaultAsync();
            if (known is not null) { results[i] = new(PunchOutcome.Repeat, known, who!.Id, who.Name); continue; }
            var punch = new Punch
            {
                EmployeeId = who!.Id, At = n.At, Day = date, TerminalId = n.TerminalId, Source = n.Source, SourceRef = n.SourceRef, Verified = n.Verified, Score = n.Score,
                Latitude = n.Latitude, Longitude = n.Longitude, Note = n.Note, State = n.NeedsApproval ? PunchState.Waiting : PunchState.Counted, ReceivedAt = clock.Utc, CreatedById = n.CreatedById,
                PhotoId = n.Photo is null ? null : await files.Add(db, n.Photo, Files.PictureType(n.Photo), "punch", who.Id, clock.Today.AddDays(settings.Int("faces.keepPhotos"))),
            };
            db.Punches.Add(punch);
            await db.SaveChangesAsync();
            results[i] = new(n.NeedsApproval ? PunchOutcome.Waiting : PunchOutcome.Counted, punch.Id, who.Id, who.Name);
            var (from, to) = touched.GetValueOrDefault(who.Id, (date, date));
            touched[who.Id] = (date < from ? date : from, date > to ? date : to);
            news.Add((n.At, () => live.Send(new LiveEvent("punch", who.UnitId, new { id = punch.Id, employeeId = who.Id, name = who.Name, empNo = who.EmpNo, photoId = who.PhotoId, at = n.At, terminalId = n.TerminalId, source = n.Source.ToString(), direction = punch.Direction.ToString() }))));
        }
        foreach (var same in touched.GroupBy(t => t.Value))
            await days.Rebuild([.. same.Select(t => t.Key)], same.Key.From, same.Key.To.AddDays(1));
        if (transaction is not null) await transaction.CommitAsync();
        foreach (var (_, send) in news.OrderByDescending(x => x.At).Take(50).Reverse()) send();
        return results;
    }
}
