namespace FaceMarq.Bridge;

internal sealed record OldAutoGroup(string Name, IReadOnlyList<OldWindow> Windows, IReadOnlyList<OldWindowShift> Shifts);
internal sealed record OldHolidayInGroups(OldHoliday Holiday, int[] Groups);

internal sealed partial class Importer
{
    private const int SilentDays = 90;

    public async Task Masters()
    {
        var types = await _old.Read(OldQuery.UnitTypes, r => new OldUnitType(r.Int("ID")!.Value, r.Text("OUType")!, r.Int("ParentOUType")), _cancel);
        var contacts = await _old.Read(OldQuery.Contacts, r => new OldContact(r.Long("ID")!.Value, r.Text("Name")!, r.Text("EmailID"), r.Text("MobNo"), r.Text("SecondaryEmailID")), _cancel);
        var units = await _old.Read(OldQuery.Units, r => new OldUnit(r.Int("ID")!.Value, r.Text("OUCode")!, r.Text("OUName")!, r.Int("OUType")!.Value, r.Int("ParentOU"), r.Long("OwnerID"), r.Int("HolidayGroupID")), _cancel);
        var shifts = await _old.Read(OldQuery.Shifts, r => new OldShift(r.Text("Code")!, r.Text("Name")!, Minute(r, "StartTime")!.Value, Minute(r, "EndTime")!.Value, Minute(r, "LateAfter"), Minute(r, "LateCalculatedFrom"), Minute(r, "EarlyExitBefore")), _cancel);
        var windows = await _old.Read(OldQuery.Windows, r => new OldWindow(r.Int("ID")!.Value, r.Text("Name")!, Minute(r, "StartTime")!.Value, Minute(r, "EndTime")!.Value, r.Text("PreferedShift")), _cancel);
        var windowShifts = await _old.Read(OldQuery.WindowShifts, r => new OldWindowShift(r.Int("ID")!.Value, r.Text("NonShiftGroup")!, r.Text("Shift"), Minute(r, "EndThreshold")), _cancel);
        var groups = await _old.Read(OldQuery.HolidayGroups, r => new OldHolidayGroup(r.Int("ID")!.Value, r.Text("GroupName")!, r.Time("DeletedOn") is not null), _cancel);
        var holidays = await _old.Read(OldQuery.Holidays, r => new OldHoliday(r.Int("ID")!.Value, r.Text("Name")!, r.Date("Date")!.Value), _cancel);
        var links = await _old.Read(OldQuery.HolidayLinks, r => new OldHolidayLink(r.Int("GroupID")!.Value, r.Int("HolidayID")!.Value), _cancel);
        var slabs = await _old.Read(OldQuery.OvertimeSlabs, r => new OldSlab(r.Int("ID")!.Value, r.Int("FromMinutes")!.Value, r.Int("ToMinutes")!.Value, r.Int("ApplicableMinutes")!.Value), _cancel);
        (ListKind, OldQuery)[] lists = [(ListKind.Department, OldQuery.Departments), (ListKind.Designation, OldQuery.Designations), (ListKind.Grade, OldQuery.Grades), (ListKind.Batch, OldQuery.Batches), (ListKind.Category, OldQuery.Categories)];
        var items = new Dictionary<ListKind, List<OldListItem>>();
        foreach (var (kind, query) in lists) items[kind] = await _old.Read(query, r => new OldListItem(r.Int("ID")!.Value, r.Text("Code") ?? "", r.Text("Name")), _cancel);

        await Together(async () =>
        {
            Dictionary<string, UnitType> typesHere = [];
            await Sync("unittype", "Unit types", Tree(types, t => t.Id, t => t.ParentId), t => t.Id, t => t.Name, db.UnitTypes, t => t.Id, (o, t) => Like(o.Name, t.Name), o => new UnitType { Name = Cut(o.Name, 60) },
                // the ones FaceMarQ starts with are spelled more nicely
                (t, o) => { if (!Like(t.Name, o.Name)) t.Name = Cut(o.Name, 60); if (o.ParentId is { } p && typesHere.TryGetValue($"{p}", out var parent) && parent != t) t.Parent = parent; }, typesHere);

            Dictionary<string, Contact> contactsHere = [];
            await Sync("contact", "Contacts", contacts, c => c.Id, c => c.Name, db.Contacts, c => c.Id, (o, c) => Like(o.Name, c.Name), o => new Contact { Name = Cut(o.Name, 120) },
                (c, o) => (c.Name, c.Phone, c.Email, c.SecondEmail) = (Cut(o.Name, 120), CutOrNull(o.Phone, 30), o.Email, o.SecondEmail), contactsHere);

            Dictionary<string, Unit> unitsHere = [];
            await Sync("unit", "Units", Tree(units, u => u.Id, u => u.ParentId), u => u.Id, u => u.Name, db.Units, u => u.Id, (o, u) => Like(o.Code, u.Code), o => new Unit { Code = o.Code, Name = o.Name }, (u, o) =>
            {
                (u.Code, u.Name, u.Type) = (o.Code, o.Name, typesHere[$"{o.TypeId}"]);
                u.Parent = o.ParentId is { } p ? unitsHere.GetValueOrDefault($"{p}") : null;
                u.Contact = o.OwnerId is { } c ? contactsHere.GetValueOrDefault($"{c}") : null;
            }, unitsHere);

            foreach (var (kind, _) in lists)
            {
                var codes = await db.ListItems.Where(l => l.Kind == kind).Select(l => l.Code).ToListAsync(_cancel);
                Dictionary<string, ListItem> here = [];
                var named = items[kind].Where(i => !Mapping.IsFiller(i.Name)).ToList();
                await Sync($"list.{kind}", $"{kind}s".Replace("ys", "ies").Replace("chs", "ches"), named, i => i.Id, i => i.Name!, db.ListItems.Where(l => l.Kind == kind), l => l.Id, (o, l) => Like(o.Name, l.Name),
                    o => new ListItem { Kind = kind, Code = "", Name = o.Name! }, (l, o) =>
                    {
                        l.Name = Cut(o.Name!, 160);
                        if (l.Code.Length > 0) return;
                        var code = o.Code.Length > 0 ? Cut(o.Code, 40) : Cut(o.Name!, 40);
                        for (var n = 2; codes.Contains(code, StringComparer.OrdinalIgnoreCase); n++) code = $"{Cut(o.Code.Length > 0 ? o.Code : o.Name!, 35)}-{n}";
                        codes.Add(l.Code = code);
                    }, here, shared: true);
                foreach (var same in here.GroupBy(h => h.Value).Where(g => g.Count() > 1))
                    _report.Note("merged", "Entries with the same name were joined", "The old system had them twice. People of both now share one entry.", false, $"{kind}: {same.Key.Name}", $"{same.Count()} entries");
            }

            Dictionary<string, Shift> shiftsHere = [];
            await Sync("shift", "Shifts", [.. shifts.Where(s => Mapping.IsRealShift(s.Code))], s => s.Code, s => s.Code, db.Shifts, s => s.Id, (o, s) => Like(o.Code, s.Code), o => new Shift { Code = o.Code, Name = o.Name },
                (s, o) => (s.Code, s.Name, s.StartsAt, s.EndsAt, s.LateAfter, s.LateFrom, s.EarlyBefore) = (o.Code, o.Name, o.Start, o.End, o.LateAfter, o.LateFrom, o.EarlyBefore), shiftsHere);
            Shift? Known(string? code) => code is null ? null : shiftsHere.GetValueOrDefault(code);

            List<OldAutoGroup> auto = [];
            foreach (var g in windows.Select(w => w.Group).Concat(windowShifts.Select(s => s.Group)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var group = new OldAutoGroup(g, [.. windows.Where(w => Like(w.Group, g) && Known(w.Shift) is not null)], [.. windowShifts.Where(s => Like(s.Group, g) && Known(s.Shift) is not null)]);
                if (group.Windows.Count + group.Shifts.Count > 0) auto.Add(group);
                else _report.Note("autogroup", "Automatic shift groups without shifts", "They were not brought over, because there is nothing to choose from.", false, g);
            }
            await Sync("autogroup", "Automatic shift groups", auto, g => g.Name, g => g.Name, db.AutoGroups.Include(g => g.Windows).Include(g => g.Shifts).AsSplitQuery(), g => g.Id, (o, g) => Like(o.Name, g.Name), o => new AutoGroup { Name = Cut(o.Name, 100) }, (g, o) =>
            {
                // the first shift of the list is the one the old system shows on days without punches
                g.DefaultShift = Known(o.Shifts.Count > 0 ? o.Shifts[0].Shift : o.Windows[0].Shift);
                g.Windows.Clear();
                g.Windows.AddRange(o.Windows.Select(w => new AutoWindow { FromTime = w.From, ToTime = w.To, ShiftId = Known(w.Shift)!.Id }));
                var limits = o.Shifts.DistinctBy(s => s.Shift).ToDictionary(s => Known(s.Shift)!.Id, s => s.OutLimit ?? 0);
                g.Shifts.RemoveAll(s => !limits.ContainsKey(s.ShiftId));
                foreach (var (shift, limit) in limits)
                    if (g.Shifts.Find(s => s.ShiftId == shift) is { } s) s.OutLimit = limit;
                    else g.Shifts.Add(new AutoShift { ShiftId = shift, OutLimit = limit });
            }, []);

            Dictionary<string, HolidayGroup> groupsHere = [];
            await Sync("holidaygroup", "Holiday calendars", [.. groups.Where(g => !g.Deleted)], g => g.Id, g => g.Name, db.HolidayGroups, g => g.Id, (o, g) => Like(o.Name, g.Name), o => new HolidayGroup { Name = o.Name }, (g, o) => g.Name = Cut(o.Name, 100), groupsHere);
            var dated = holidays.Select(h => new OldHolidayInGroups(h, [.. links.Where(l => l.HolidayId == h.Id && groupsHere.ContainsKey($"{l.GroupId}")).Select(l => l.GroupId)])).Where(h => h.Groups.Length > 0).ToList();
            await Sync("holiday", "Holidays", dated, h => h.Holiday.Id, h => h.Holiday.Name, db.Holidays.Include(h => h.Groups), h => h.Id, (o, h) => Like(o.Holiday.Name, h.Name) && o.Holiday.Date == h.Date, o => new Holiday { Name = o.Holiday.Name }, (h, o) =>
            {
                (h.Name, h.Date) = (Cut(o.Holiday.Name, 120), o.Holiday.Date);
                var wanted = o.Groups.Select(g => groupsHere[$"{g}"]).ToHashSet();
                h.Groups.RemoveAll(g => !wanted.Contains(g));
                h.Groups.AddRange(wanted.Except(h.Groups));
            }, []);
            foreach (var u in units.Where(u => u.HolidayGroupId is not null && unitsHere.ContainsKey($"{u.Id}")))
                if (groupsHere.TryGetValue($"{u.HolidayGroupId}", out var calendar) && unitsHere[$"{u.Id}"] is { HolidayGroupId: null } unit) unit.HolidayGroup = calendar;

            await Sync("slab", "Overtime ranges", slabs, s => s.Id, s => $"{s.From} to {s.To}", db.OvertimeRanges, s => s.Id, (o, s) => o.From == s.FromMinutes && o.To == s.ToMinutes, _ => new OvertimeRange(),
                (s, o) => (s.FromMinutes, s.ToMinutes, s.Counts) = (o.From, o.To, o.Counts), []);
        });
    }

    public async Task Terminals()
    {
        var rows = await _old.Read(OldQuery.Terminals, r => new OldTerminal(r.Int("ID")!.Value, r.Text("CPUID")!, r.Text("Name")!, r.Int("DeviceMode")!.Value, r.Text("TypeName") ?? "", r.Long("OwnerID"), r.Int("UnitID"), r.Time("CreatedOn")!.Value, r.Time("LastSync")), _cancel);
        var fallback = await db.Units.OrderBy(u => u.ParentId != null).ThenBy(u => u.Id).Select(u => (int?)u.Id).FirstOrDefaultAsync(_cancel) ?? throw new Problem("The old system has no units, so there is nothing to import.");
        // the time of contact changes all the time and is not a reason to write the terminal again
        Dictionary<int, DateTime?> contact = rows.ToDictionary(r => r.Id, r => r.LastSync);
        rows = [.. rows.Where(r => Mapping.Terminal(r.Type) is not null).Select(r => r with { LastSync = null })];
        await Together(async () =>
        {
            Dictionary<string, Terminal> here = [];
            await Sync("terminal", "Terminals", rows, t => t.Id, t => t.Name, db.Terminals, t => t.Id, (o, t) => Like(o.Serial, t.Serial), o => new Terminal { Serial = o.Serial, Name = o.Name, CreatedAt = Moment(o.CreatedOn) }, (t, o) =>
            {
                var (family, model) = Mapping.Terminal(o.Type)!.Value;
                (t.Serial, t.Name, t.Family, t.Model, t.Mode) = (o.Serial, o.Name, family, CutOrNull(model, 60), Mapping.TerminalMode(o.Mode));
                t.UnitId = _links.Of("unit", o.UnitId) ?? fallback;
                t.ContactId = _links.Of("contact", o.OwnerId);
                if (_links.Of("unit", o.UnitId) is null) _report.Note("terminalunit", "Terminals without a unit", "They were put into the top unit. Open the terminal and choose the right one.", true, o.Name);
                // only at the first import: somebody may have put it back into use since
                if (t.Id == 0 && contact[o.Id] is { } last && clock.Utc - Moment(last) > TimeSpan.FromDays(SilentDays)) t.RetiredAt = clock.Utc;
            }, here);
            foreach (var t in here.Values.Where(t => t.RetiredAt is not null).OrderBy(t => t.Name))
                _report.Note("silent", $"Terminals without contact for more than {SilentDays} days", "They were brought over as retired, so they do not cause alerts. Restore the ones that are still in use.", true, t.Name, null, $"/terminals/{t.Id}");
        });
    }

    private static int? Minute(OldRow r, string column) => r.Clock(column) is { } t ? Mapping.Minutes(t) : null;

    /// <summary>Parents before children.</summary>
    private static List<T> Tree<T>(List<T> rows, Func<T, int> id, Func<T, int?> parent)
    {
        List<T> sorted = [];
        HashSet<int> placed = [], known = [.. rows.Select(id)];
        while (sorted.Count < rows.Count)
        {
            var next = rows.Where(r => !placed.Contains(id(r)) && (parent(r) is not { } p || placed.Contains(p) || !known.Contains(p))).ToList();
            // a ring of parents cannot be built, so it is opened at any point
            if (next.Count == 0) next = [rows.First(r => !placed.Contains(id(r)))];
            foreach (var r in next) { placed.Add(id(r)); sorted.Add(r); }
        }
        return sorted;
    }
}
