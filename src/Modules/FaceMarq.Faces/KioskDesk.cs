using FaceMarq.Faces.Api;

namespace FaceMarq.Faces;

/// <summary>Takes punches from a terminal page. What the device says is checked again before anything counts.</summary>
internal sealed class KioskDesk(Db db, KioskDoor door, FaceIndex index, Attempts attempts, PunchIntake intake, Settings settings, Clock clock)
{
    private const int MostAtOnce = 50, LargestPhoto = 300 * 1024;
    private static readonly TimeSpan Repeat = TimeSpan.FromMinutes(2);

    private IReadOnlyList<KnownFace>? _faces;

    public async Task<IReadOnlyList<KioskResult>> Take(KioskPunches x)
    {
        if (x.Punches is not { Count: > 0 and <= MostAtOnce }) throw new Problem($"Send 1 to {MostAtOnce} punches at a time.");
        List<KioskResult> results = [];
        foreach (var p in x.Punches.OrderBy(p => p.At))
        {
            if (p.Key is not { Length: >= 16 and <= 60 }) throw new Problem("Every punch needs its own key.");
            results.Add(await One(p, DeviceTime.Of(p.At, p.Sure, x.Now, clock.Utc)));
            db.ChangeTracker.Clear();
        }
        return results;
    }

    private async Task<KioskResult> One(KioskPunch p, Moment when)
    {
        KioskResult Say(KioskAnswer a, string? name = null, DateTime? at = null, Direction way = Direction.None) => new(p.Key, a, name, at, way);
        var reference = $"kiosk:{p.Key}";
        // sent before, but the answer was lost on the way; the punch may have been moved or removed since
        var before = await db.Punches.IgnoreQueryFilters().AsNoTracking().Where(x => x.SourceRef == reference).Select(x => new { x.At, x.Direction, x.State, x.Verified, x.Employee!.Name }).FirstOrDefaultAsync();
        if (before is not null) return Say(before.State == PunchState.Waiting ? KioskAnswer.Waiting : KioskAnswer.Counted, before.Verified == VerifiedBy.Face ? before.Name : null, before.At, Way(before.Direction));

        // somebody who is still there can try again; a punch that was promised to be stored is kept for a decision instead
        var live = !p.Kept;
        List<string> doubts = when.Doubt is null ? [] : [when.Doubt];
        Who who;
        VerifiedBy how;
        float? score = null;
        if (p.PersonId is { } claimed)
        {
            // someone who moved to another unit after punching here is still found, but nothing about them is told
            var e = await db.Employees.IgnoreQueryFilters().AsNoTracking().Where(e => e.Id == claimed).Select(e => new Who(e.Id, e.Name, e.UnitId, null)).FirstOrDefaultAsync();
            if (e is null || Vectors.Read(p.Vector) is not { } v) return Say(KioskAnswer.NotSame);
            var belongs = door.Units.Contains(e.UnitId);
            var (verdict, alike) = Matching.Judge(v, claimed, _faces ??= await index.Load(db, door.Faces()), (float)settings.Decimal("faces.match"));
            if (live && (!belongs || verdict != Verdict.Same)) return Say(KioskAnswer.NotSame);
            if (!belongs) doubts.Add("The person belongs to a unit that does not punch at this terminal.");
            else if (verdict != Verdict.Same) doubts.Add(verdict == Verdict.NotAlikeEnough ? "The face did not match again on the server." : "Somebody else looks nearly the same.");
            (who, how, score) = (e, VerifiedBy.Face, alike);
        }
        else
        {
            var number = (p.Number ?? "").Trim();
            // a guessed number would tell who works here
            if (live && !attempts.Allow($"number:{door.Terminal.Id}", 60)) return Say(KioskAnswer.Locked);
            if (await ByNumber(number) is not { } e)
            {
                // nobody can ask the person again, so it goes to the list of punches that need a decision
                if (!live && long.TryParse(number, out var typed))
                    await intake.Add(new NewPunch(clock.ToLocal(when.At), PunchSource.Kiosk) { DeviceNo = typed, TerminalId = door.Terminal.Id, SourceRef = reference, Photo = Picture(p.Photo), Note = "This number was typed while there was no network. It belongs to nobody at this terminal.", NeedsApproval = true });
                return Say(KioskAnswer.UnknownNumber);
            }
            how = VerifiedBy.Unknown;
            doubts.Insert(0, "Punched with the employee number, without a recognised face.");
            if (!string.IsNullOrEmpty(p.Pin) && e.PinHash is not null)
            {
                var tries = $"pin:{e.Id}";
                var open = attempts.Allow(tries, 5);
                if (live && !open) return Say(KioskAnswer.Locked);
                if (open && Passwords.Check(p.Pin, e.PinHash)) (how, doubts[0]) = (VerifiedBy.Pin, "Punched with number and PIN, without a recognised face.");
                else if (live) return Say(KioskAnswer.WrongPin);
                else doubts.Add("The PIN was wrong.");
                if (how == VerifiedBy.Pin) attempts.Forget(tries);
            }
            who = e;
        }

        await using var t = await db.Database.BeginTransactionAsync();
        await DayKeeper.Lock(db, [who.Id]);
        var at = clock.ToLocal(when.At);
        var (from, to) = (at - Repeat, at + Repeat);
        // wherever it was: two gates next to each other must not turn one arrival into in and out
        var near = await db.Punches.IgnoreQueryFilters().AsNoTracking().Where(x => x.EmployeeId == who.Id && x.At > from && x.At < to && (x.State == PunchState.Counted || x.State == PunchState.Waiting)).OrderByDescending(x => x.At).FirstOrDefaultAsync();
        var shown = p.PersonId is null || !door.Units.Contains(who.UnitId) ? null : who.Name;
        if (near is not null) return Say(KioskAnswer.Repeat, shown, near.At, Way(near.Direction));

        var added = await intake.Add(new NewPunch(at, PunchSource.Kiosk)
        {
            EmployeeId = who.Id, TerminalId = door.Terminal.Id, SourceRef = reference, Verified = how, Score = score, Photo = Picture(p.Photo),
            Note = doubts.Count == 0 ? null : string.Join(' ', doubts), NeedsApproval = doubts.Count > 0,
        });
        await db.Terminals.Where(x => x.Id == door.Terminal.Id && (x.LastPunchAt == null || x.LastPunchAt < at)).ExecuteUpdateAsync(s => s.SetProperty(x => x.LastPunchAt, at));
        var way = added.PunchId is { } id ? await db.Punches.IgnoreQueryFilters().Where(x => x.Id == id).Select(x => x.Direction).FirstAsync() : Direction.None;
        await t.CommitAsync();
        return added.Outcome switch
        {
            PunchOutcome.Counted => Say(KioskAnswer.Counted, shown, at, Way(way)),
            PunchOutcome.Waiting or PunchOutcome.Closed => Say(KioskAnswer.Waiting, shown, at),
            PunchOutcome.Repeat => Say(KioskAnswer.Repeat, shown, at, Way(way)),
            _ => Say(KioskAnswer.SeeOffice, shown, at),
        };
    }

    /// <summary>At an entry or exit terminal people read what the terminal is for, also when the order of their punches says otherwise.</summary>
    private Direction Way(Direction counted) => door.Terminal.Mode switch { TerminalMode.In => Direction.In, TerminalMode.Out => Direction.Out, _ => counted };

    private sealed record Who(int Id, string Name, int UnitId, string? PinHash);

    /// <summary>The employee number as it is printed, only its digits, or the number on wall terminals. It has to fit exactly one person.</summary>
    private async Task<Who?> ByNumber(string text)
    {
        if (text.Length is 0 or > 40) return null;
        var device = long.TryParse(text, out var n) ? n : -1;
        var like = "%" + text.Replace("\\", "").Replace("%", "").Replace("_", "\\_");
        var near = await db.Employees.AsNoTracking().Where(e => e.State == EmployeeState.Active && (e.DeviceNo == device || EF.Functions.ILike(e.EmpNo, like))).Select(e => new { e.Id, e.Name, e.UnitId, e.PinHash, e.EmpNo, e.DeviceNo }).ToListAsync();
        var exact = near.Where(e => string.Equals(e.EmpNo, text, StringComparison.OrdinalIgnoreCase)).ToList();
        var fits = exact.Count > 0 ? exact : [.. near.Where(e => e.DeviceNo == device || new string([.. e.EmpNo.Where(char.IsAsciiDigit)]) == text)];
        return fits.Count == 1 ? new Who(fits[0].Id, fits[0].Name, fits[0].UnitId, fits[0].PinHash) : null;
    }

    private static byte[]? Picture(string? base64)
    {
        if (base64 is null || base64.Length > LargestPhoto * 4 / 3 || !System.Buffers.Text.Base64.IsValid(base64)) return null;
        var bytes = Convert.FromBase64String(base64);
        // a damaged picture is no reason to lose a punch
        try { Files.PictureType(bytes); return bytes; } catch (Problem) { return null; }
    }
}
