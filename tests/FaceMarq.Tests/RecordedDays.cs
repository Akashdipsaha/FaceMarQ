using System.Globalization;
using System.Text.Json;
using FaceMarq.Core.Attendance;

namespace FaceMarq.Tests;

/// <summary>
/// Employee-days recorded in a mill, replayed here. The file comes from a live company, so it is
/// not in the repository; without it this check is skipped and <see cref="EngineTests"/> covers the rules.
/// </summary>
public class RecordedDays
{
    [Fact]
    public void Same_figures_as_recorded()
    {
        var file = Find("data/study/attendance-vectors.json");
        Assert.SkipWhen(file is null, "data/study/attendance-vectors.json is not on this computer");
        using var doc = JsonDocument.Parse(File.ReadAllText(file!));
        var masters = doc.RootElement.GetProperty("masters");

        Dictionary<string, ShiftTimes> byCode = [];
        foreach (var s in masters.GetProperty("shifts").EnumerateArray())
            byCode[Text(s, "Code")!] = new ShiftTimes(byCode.Count + 1, Text(s, "Code")!, Clock(s, "StartTime") ?? 0, Clock(s, "EndTime") ?? 0, Clock(s, "LateAfter"), Clock(s, "LateCalculatedFrom"), Clock(s, "EarlyExitBefore"));
        var windows = masters.GetProperty("autoShiftWindows").EnumerateArray()
            .Select(w => new ShiftWindow(Clock(w, "from")!.Value, Clock(w, "to")!.Value, byCode[Text(w, "shift")!].Id)).ToList();
        var limits = masters.GetProperty("autoShiftSelected").EnumerateArray()
            .ToDictionary(x => byCode[Text(x, "Shift")!].Id, x => Clock(x, "EndThreshold")!.Value);
        var group = new AutoShifts(byCode[masters.GetProperty("defaultAutoShift").GetString()!].Id, windows, limits);
        var holidays = masters.GetProperty("holidays").EnumerateArray()
            .Select(h => (h.GetProperty("HolidayGroupID").GetInt32(), DateOnly.Parse(Text(h, "Date")!, CultureInfo.InvariantCulture))).ToHashSet();
        var engine = new Engine(byCode.Values.ToDictionary(s => s.Id), new Policy { AllowNegativeHours = true });

        List<string> wrong = [];
        var count = 0;
        foreach (var v in doc.RootElement.GetProperty("vectors").EnumerateArray())
        {
            count++;
            var e = v.GetProperty("employee");
            var mode = (ShiftMode)e.GetProperty("ShiftType").GetInt32();
            var rules = new PersonRules
            {
                Mode = mode,
                ShiftId = mode == ShiftMode.Fixed ? byCode[Text(e, "Shift")!].Id : null,
                Group = mode == ShiftMode.Auto ? group : null,
                Rest = RestDays.Parse(Weekly(Text(e, "AltShiftWO")) + ";" + Text(e, "AltHoliday")),
                Hours = (HoursMode)e.GetProperty("CalculateWorkHour").GetInt32(),
                LateApplies = e.GetProperty("LateApplicable").GetBoolean(),
                OvertimeApplies = e.GetProperty("OverTimeApplicable").GetBoolean(),
                OnePunchIsEnough = e.GetProperty("SinglePunchAllowed").GetBoolean(),
                EarlyArrivalCounts = e.GetProperty("ShiftEarlyAsExtra").GetBoolean(),
            };
            var holidayGroup = e.GetProperty("HolidayGroupID") is { ValueKind: JsonValueKind.Number } g ? g.GetInt32() : -1;
            DayPlan Plan(DateOnly d) => new(null, rules.Rest.Includes(d), holidays.Contains((holidayGroup, d)));

            var date = DateOnly.Parse(Text(v, "attendanceDate")!, CultureInfo.InvariantCulture);
            var punches = v.GetProperty("punches").EnumerateArray().Select(p => DateTime.Parse(Text(p, "time")!, CultureInfo.InvariantCulture)).ToList();
            var day = engine.Replay(_ => rules, Plan, punches).FirstOrDefault(d => d.Date == date) ?? engine.Empty(rules, date, Plan(date));
            // days the old system stored wrongly carry the figures its own rules should have given
            var want = v.GetProperty(v.GetProperty("followsRules").GetBoolean() ? "expected" : "recalculated");

            void Check(string field, object? expected, object? actual)
            {
                if (!Equals(expected, actual)) wrong.Add($"{Text(v, "id")} {Text(v, "category")}: {field} should be {expected ?? "empty"}, is {actual ?? "empty"}");
            }
            Check("in", Text(want, "InTime"), day.In?.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
            Check("out", Text(want, "OutTime"), day.Out?.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
            Check("last punch", Text(want, "LastPunch"), day.LastPunch?.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
            // who came after midnight was never late in the old system and got overtime from the next evening. Here that is
            // different on purpose, and EngineTests has the figures
            var nextDay = day.In is { } first && DateOnly.FromDateTime(first) > date;
            if (!nextDay) Check("late", Number(want, "LateIn") ?? 0, day.LateMinutes);
            Check("early", Number(want, "EarlyOut") ?? 0, day.EarlyMinutes);
            Check("work", Number(want, "WorkingTime"), day.WorkMinutes);
            if (!nextDay) Check("overtime", Number(want, "OverTime") ?? 0, day.OvertimeMinutes);
            Check("pay", want.GetProperty("ApplicablePayFactor").GetDecimal(), day.Pay);
            var status = Text(want, "AttendanceStatus")!.PadRight(12);
            Check("code", status[..2].Trim() switch { "P" => DayCode.Present, "PX" => DayCode.OnePunch, _ => DayCode.Absent }, day.Code);
            Check("holiday", status[2..4] == "HO", day.Plan.IsHoliday);
            Check("weekly off", status[4..6] == "WO", day.Plan.IsRest);
            if (Text(want, "ShiftReported") is { } worked && worked is not ("--" or "WO")) Check("shift", byCode[worked].Id, day.ShiftId);
            if (rules.Hours == HoursMode.EveryPair) Check("after", Number(want, "EndExtraTime") ?? 0, day.MinutesAfter);
            else if (!nextDay) Check("before", Number(want, "EntryExtraTime") ?? 0, day.MinutesBefore);
        }
        Assert.True(wrong.Count == 0, $"{wrong.Count} differences in {count} days:\n" + string.Join('\n', wrong));
        Assert.True(count > 100);
    }

    /// <summary>Fourteen characters, two per weekday from Monday: "WO" where every such day is off.</summary>
    private static string Weekly(string? s) =>
        string.Join(';', Enumerable.Range(1, 7).Where(d => (s ?? "").PadRight(14).Substring(d * 2 - 2, 2) == "WO"));

    private static string? Text(JsonElement e, string name) => e.GetProperty(name).ValueKind == JsonValueKind.String ? e.GetProperty(name).GetString() : null;
    private static int? Number(JsonElement e, string name) => e.GetProperty(name).ValueKind == JsonValueKind.Number ? e.GetProperty(name).GetInt32() : null;
    private static int? Clock(JsonElement e, string name) => Text(e, name) is { } t ? int.Parse(t[..2], CultureInfo.InvariantCulture) * 60 + int.Parse(t[3..5], CultureInfo.InvariantCulture) : null;

    public static string? Find(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, relative))) return Path.Combine(dir.FullName, relative);
        return null;
    }
}
