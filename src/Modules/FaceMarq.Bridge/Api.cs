namespace FaceMarq.Bridge.Api;

/// <summary>The password is never sent to the page.</summary>
public sealed record CopyLogin(string Server, string Database, string User, bool CheckCertificate);
/// <param name="Password">Empty keeps the stored one, as long as server and user stay the same.</param>
public sealed record CopyConnect(string? Server, string? Database, string? User, string? Password, bool CheckCertificate);
/// <summary>What the database holds.</summary>
public sealed record CopyFound(DateTimeOffset At, int Units, int People, int Active, int Terminals, long Punches, DateTime? FirstPunch, DateTime? LastPunch);

/// <param name="From">Punches and days before this date stay behind. Empty: everything.</param>
/// <param name="KeepUntil">First day of the last month whose days are copied as the old system worked them out, and closed. Later days are worked out by FaceMarq.</param>
/// <param name="FixClock">Put punches right that were stored hours too early.</param>
public sealed record CopyChoices(DateOnly? From, DateOnly KeepUntil, bool Faces, bool Punches, bool FixClock, bool Days, bool Users, bool Photos);

public enum StageState { Waiting, Running, Done, Skipped }
public sealed record CopyStage(string Title, StageState State, int Done, int Total);
public sealed record CopyRun(DateTimeOffset StartedAt, bool Stopping, IReadOnlyList<CopyStage> Stages);

public enum ImportState { Running, Done, Stopped, Failed }
/// <param name="Read">Records the old system has.</param>
/// <param name="Same">Already here and unchanged in the old system since the last import.</param>
public sealed record ImportCount(string Name, int Read, int Added, int Changed, int Same, int Left);
public sealed record ImportNoteLine(string Text, string? Detail, string? Link);
/// <summary>Something to look at after an import.</summary>
/// <param name="Total">How many there are; only the first ones are listed.</param>
public sealed record ImportNote(string Key, string Title, string Meaning, bool Decide, int Total, IReadOnlyList<ImportNoteLine> Lines);
/// <summary>Sums over one month: as read from the old system, and as stored here.</summary>
public sealed record MonthSums(int Days, int Present, int Absent, int OnePunch, int Late, int Early, long WorkMinutes, long OvertimeMinutes);
public sealed record MonthCheck(DateOnly Month, MonthSums Old, MonthSums Here);
public sealed record AgreementLine(string What, int Days, string? Example);
/// <summary>Days of closed months worked out again by FaceMarq from the punches, next to what the old system had stored. Nothing of it is kept.</summary>
public sealed record Agreement(DateOnly From, DateOnly To, int People, int Days, int Same, IReadOnlyList<AgreementLine> Differences);
public sealed record CopyResult(ImportState State, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, string? Message, IReadOnlyList<ImportCount> Counts, IReadOnlyList<MonthCheck> Months, Agreement? Agreement, IReadOnlyList<ImportNote> Notes);

public sealed record FollowState(bool On, int Minutes, DateTimeOffset? LastGood, DateTimeOffset? LastTry, string? Problem, int NewPunches, int ChangedRecords);
public sealed record FollowChange(bool On, int Minutes);

/// <param name="Before">Records already here that did not come from the old system, so the page can warn.</param>
public sealed record CopyState(CopyLogin? Login, CopyFound? Found, CopyChoices Choices, DateOnly LastClosedMonth, CopyRun? Run, CopyResult? Result, FollowState Follow, int Before);
