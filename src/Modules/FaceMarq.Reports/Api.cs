namespace FaceMarq.Reports.Api;

/* ---------------------------------------------------------------- what there is */

/// <summary>What a cell holds. Hours and Minutes are whole minutes; Time and Moment are local; Lines are pieces of text below each other.</summary>
public enum ReportCell { Text, Number, Days, Hours, Minutes, Date, Time, Moment, Symbol, Lines, YesNo }

public sealed record ReportOption(string Value, string Label);
/// <summary>A smallest value people can ask for, such as "at least 30 minutes".</summary>
public sealed record ReportLeast(string Label, string Unit, int Default);
public sealed record ReportNote(string Term, string Text);
public sealed record ReportColumnChoice(string Key, string Head, string? Help, bool On);
/// <param name="Question">The question it answers. The gallery is grouped by it.</param>
/// <param name="Period">Chosen until somebody chooses another. Empty for reports that show how things are now.</param>
/// <param name="Only">Label of the switch that leaves only what needs attention.</param>
/// <param name="Lines">What can stand in one cell of the register.</param>
public sealed record ReportInfo(string Key, string Title, string Question, string About, string Icon, string Words, string? Period, int MaxDays, bool Future, bool HasShift, IReadOnlyList<ReportOption> Show, ReportLeast? Least, string? Only,
    IReadOnlyList<ReportOption> Per, IReadOnlyList<ReportOption> Lines, IReadOnlyList<ReportOption> Symbols, IReadOnlyList<ReportOption> Groups, string? Group, IReadOnlyList<ReportColumnChoice> Columns, IReadOnlyList<ReportNote> Notes);

/// <param name="Query">The choices, as they stand in the address of the report page.</param>
public sealed record ReportView(string Id, string Name, string Report, string Query);
public sealed record ReportGallery(IReadOnlyList<ReportInfo> Reports, IReadOnlyList<string> Favourites, IReadOnlyList<string> Recent, IReadOnlyList<ReportView> Views, string Company);
public sealed record ReportViewInput(string? Name, string? Report, string? Query);
public sealed record ReportStarInput(string Report, bool On);

public sealed record ReportPerson(int Id, string Name, string EmpNo, string Unit);

/* ---------------------------------------------------------------- one report */

public sealed record ReportColumn(string Key, string Head, ReportCell Type, int Width, string? Help, bool Pinned);
public sealed record ReportLine(int? Person, DateOnly? Date, IReadOnlyList<object?> Cells);
/// <param name="First">Number of its first line, counted from 0.</param>
public sealed record ReportGroup(string Title, int First, int Count, IReadOnlyList<object?> Totals);
public sealed record ReportFigure(string Label, decimal Value, ReportCell Type, string? Tone, string? Detail);
public sealed record ReportSeries(string Name, string Tone);
public sealed record ReportPoint(string Label, string Full, IReadOnlyList<decimal> Values);
/// <param name="Hours">The values are minutes.</param>
public sealed record ReportChart(string Label, bool Stacked, bool Hours, IReadOnlyList<ReportSeries> Series, IReadOnlyList<ReportPoint> Points);
public sealed record ReportSymbol(string Symbol, string Name);
/// <param name="Groups">Only with the first lines, like the totals, the figures and the chart.</param>
public sealed record ReportPage(DateOnly? From, DateOnly? To, IReadOnlyList<ReportColumn> Columns, IReadOnlyList<ReportLine> Rows, int Total, int People, IReadOnlyList<ReportGroup> Groups, IReadOnlyList<object?>? Totals,
    IReadOnlyList<ReportFigure> Figures, ReportChart? Chart, IReadOnlyList<ReportSymbol> Legend, IReadOnlyList<string> Filters, string? Warning);

/* ---------------------------------------------------------------- sent by themselves */

public enum ScheduleRhythm { Daily, Weekly, Monthly }
/// <param name="Day">Weekday 1 to 7 from Monday, or day of the month 1 to 31.</param>
/// <param name="SendAt">Minutes after midnight.</param>
public sealed record ReportScheduleInput(string? Name, string Report, string? Query, ScheduleRhythm Rhythm, int? Day, int? SendAt, IReadOnlyList<string>? Recipients, string Format, bool Enabled);
/// <param name="Next">Local time. Empty while it is switched off.</param>
/// <param name="Covers">The period it will show, in words.</param>
public sealed record ReportScheduleRow(int Id, string Name, string Report, string ReportTitle, string Query, string Covers, ScheduleRhythm Rhythm, int? Day, int SendAt, IReadOnlyList<string> Recipients, string Format, bool Enabled, string Owner, bool Mine,
    DateTime? Next, DateTimeOffset? LastSent, string? Problem, DateTime? RetryAt);
public sealed record ReportScheduleList(IReadOnlyList<ReportScheduleRow> Rows, bool MailReady);
public sealed record ReportSending(DateTimeOffset At, string Action, string By, string? Detail);

/* ---------------------------------------------------------------- payroll */

public enum PayrollRow { Person, Day, Punch }
public sealed record PayrollColumn(string Field, string Head);
/// <param name="Decimals">Hours as 8.50 instead of 8:30.</param>
/// <param name="Digits">Fills employee numbers with zeros up to this length. 0 leaves them as they are.</param>
/// <param name="Separator">Between the values of a CSV file: comma, semicolon or tab.</param>
/// <param name="Codes">What to write instead of our letters, by letter.</param>
public sealed record PayrollLayout(string Id, string Name, PayrollRow Row, IReadOnlyList<PayrollColumn> Columns, bool Heads, bool Decimals, int Digits, string Separator, string DateFormat, IReadOnlyDictionary<string, string> Codes);
public sealed record PayrollField(string Key, string Head, string Group, string? Help);
public sealed record PayrollSetup(IReadOnlyList<PayrollLayout> Layouts, IReadOnlyList<PayrollField> PersonFields, IReadOnlyList<PayrollField> DayFields, IReadOnlyList<PayrollField> PunchFields, IReadOnlyList<ReportSymbol> Symbols);

public enum CheckState { Ok, Warning, Stop }
/// <param name="Link">Where it can be put right.</param>
public sealed record PayrollCheck(string Key, CheckState State, string Title, string Text, int Count, string? Link);
public sealed record PayrollExportRow(long Id, DateTimeOffset At, string By, string Month, string Units, string Layout, string Format, int People, decimal PaidDays, bool WithWarnings);
/// <param name="ChangedSince">The last export of the same units had other paid days.</param>
public sealed record PayrollMonth(DateOnly Month, IReadOnlyList<PayrollCheck> Checks, int People, decimal PaidDays, decimal UnpaidDays, int WorkMinutes, int OvertimeMinutes, PayrollExportRow? Last, bool ChangedSince);
/// <param name="Accept">The open checks were seen, and it is exported anyway.</param>
public sealed record PayrollExportInput(string Month, int[]? Units, string Layout, string Format, bool Accept);
