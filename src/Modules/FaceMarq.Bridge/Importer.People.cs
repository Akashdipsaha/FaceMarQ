namespace FaceMarq.Bridge;

internal sealed partial class Importer
{
    public async Task People(DateOnly? from, bool terminals)
    {
        List<(OldPerson Person, OldRule? Rule)> rows = await _old.Read(OldQuery.People, r => (new OldPerson(r.Long("ID")!.Value, r.Text("EmpNo")!, r.Long("TicketNo"), r.Text("CardNo"), r.Text("Name")!, r.Text("Email"), r.Text("MobileNo"), r.Text("AlternateMobileNo"),
                r.Text("Gender"), r.Date("DOB"), r.Date("DOC"), r.Int("Department"), r.Int("Designation"), r.Int("Grade"), r.Int("Batch"), r.Int("Category"), r.Date("RetirementDate"), r.Date("BlackListedOn"), r.Date("BlackListedUpto"), r.Text("BlackListReason"), r.Time("CreatedOn")!.Value,
                r.Text("FatherName"), r.Text("PFNo"), r.Text("ESINo"), r.Text("UAN"), r.Text("PANNo"), r.Long("AadhaarNumber")?.ToString("000000000000"), r.Text("MaritalStatus"), r.Text("BloodGroup"),
                string.Join(", ", new[] { r.Text("AddressLine1"), r.Text("AddressLine2"), r.Text("City"), r.Text("State"), r.Text("Zip") }.OfType<string>()) is { Length: > 0 } address ? address : null),
            ReadRule(r)), _cancel);
        var moves = (await _old.Read(OldQuery.Moves, r => new OldMove(r.Long("ID")!.Value, r.Long("EmployeeID")!.Value, r.Int("OUID")!.Value, r.Date("StartDate")!.Value, r.Time("CreatedOn")!.Value, r.Text("Remarks")), _cancel)).ToLookup(m => m.PersonId);
        var leavings = (await _old.Read(OldQuery.Leavings, r => new OldLeaving(r.Int("ID")!.Value, r.Long("EmployeeID")!.Value, r.Int("RetirementType")!.Value, r.Text("Remarks"), r.Date("RetiredOn")!.Value, r.Time("CreatedOn")!.Value), _cancel)).ToLookup(l => l.PersonId);
        var documents = await _old.Read(OldQuery.Documents, r => new[]
        {
            (DocumentKind.PoliceCheck, r.Date("PoliceVerificationVerifiedOn"), r.Date("PoliceVerificationValidUpto")), (DocumentKind.Medical, r.Date("MedicalCheckupDoneOn"), r.Date("MedicalCheckupValidUpto")),
            (DocumentKind.Training, r.Date("SafetyTrainingDoneOn"), r.Date("SafetyTrainingValidUpto")),
        }.Where(d => d.Item3 is not null).Select(d => new OldDocument(r.Long("EmployeeID")!.Value, d.Item1, d.Item2, d.Item3!.Value)).ToList(), _cancel);
        var deleted = (await _old.Read(OldQuery.HolidayGroups, r => (Id: r.Int("ID")!.Value, Name: r.Text("GroupName")!), _cancel)).ToDictionary(g => g.Id, g => g.Name);

        await Together(async () =>
        {
            var all = await db.Employees.Include(e => e.Private).Include(e => e.Rules).Include(e => e.Units).AsSplitQuery().ToListAsync(_cancel);
            var byId = all.ToDictionary(e => e.Id);
            var byNumber = all.ToDictionary(e => e.EmpNo, StringComparer.OrdinalIgnoreCase);
            var devices = all.Where(e => e.DeviceNo is not null).ToDictionary(e => e.DeviceNo!.Value);
            var cards = all.Where(e => e.CardNo is not null).ToDictionary(e => e.CardNo!, StringComparer.OrdinalIgnoreCase);
            var claimed = rows.Select(r => _links.Of("person", r.Person.Id)).OfType<int>().ToHashSet();
            List<(long Old, Employee Item, bool Fresh)> done = [];
            List<Action> later = [];

            foreach (var (p, rule) in rows)
            {
                var who = $"{p.EmpNo} · {p.Name}";
                var placed = moves[p.Id].Where(m => _links.Of("unit", m.UnitId) is not null).ToList();
                var e = _links.Of("person", p.Id) is { } known ? byId.GetValueOrDefault(known) : null;
                if (e is null && _links.Of("person", p.Id) is not null)
                {
                    _report.Count("People", read: 1, left: 1);
                    _report.Note("deleted", "Deleted in FaceMarQ", "These records were imported before and then deleted here. They were not brought back.", false, who);
                    continue;
                }
                if (e is null && placed.Count == 0)
                {
                    _report.Count("People", read: 1, left: 1);
                    _report.Note("nounit", "People without a unit", "Nobody can work without belonging to a unit, so they were left out. The old system's own administrator record is usually one of them. Give the others a unit in the old system and import again.", true, who);
                    continue;
                }
                var spec = rule is null ? null : Spec(rule, who, p.LeftOn is null, deleted);
                var (print, rulePrint) = (Mapping.Print(p), spec is null ? 0 : Mapping.Print(spec));
                var where = Path(placed);
                var pathPrint = Mapping.Print(where);
                var isNew = false;
                if (e is null && byNumber.TryGetValue(p.EmpNo, out var here) && !claimed.Contains(here.Id) && done.TrueForAll(d => d.Item != here)) e = here;
                if (e is null)
                {
                    isNew = true;
                    e = new Employee { EmpNo = p.EmpNo, Name = p.Name, CreatedAt = Moment(p.CreatedOn), Private = new EmployeePrivate() };
                    db.Employees.Add(e);
                }
                e.Private ??= new EmployeePrivate();
                var changed = false;
                if (!_links.IsSame("person", p.Id, print)) { Fill(e, p); changed = true; }
                if (!_links.IsSame("path", p.Id, pathPrint) && where.Count > 0)
                {
                    changed = true;
                    e.Units.RemoveAll(u => where.TrueForAll(w => w.Since != u.Since));
                    foreach (var w in where)
                    {
                        if (e.Units.Find(u => u.Since == w.Since) is not { } step) e.Units.Add(step = new EmployeeUnit { Since = w.Since, CreatedAt = Moment(w.CreatedOn) });
                        (step.UnitId, step.Note) = (_links.Of("unit", w.UnitId)!.Value, CutOrNull(w.Note, 300));
                    }
                    e.UnitId = (e.Units.Where(u => u.Since <= clock.Today).MaxBy(u => u.Since) ?? e.Units.MinBy(u => u.Since)!).UnitId;
                }
                if (spec is not null && !_links.IsSame("rule", p.Id, rulePrint))
                {
                    changed = true;
                    // the first one holds for all the past; what changes later holds from the day it was noticed
                    var first = new[] { from, where.Count > 0 ? where[0].Since : null, p.Joined, DateOnly.FromDateTime(p.CreatedOn) }.OfType<DateOnly>().Append(clock.Today).Min();
                    var since = e.Rules.Count == 0 ? first : clock.Today;
                    if (e.Rules.Find(r => r.Since == since) is not { } r) e.Rules.Add(r = new WorkRule { Since = since });
                    (r.Mode, r.Rest, r.Hours, r.LateApplies, r.OvertimeApplies, r.OnePunchIsEnough, r.EarlyArrivalCounts) = (spec.Mode, spec.Rest, spec.Hours, spec.Late, spec.Overtime, spec.OnePunch, spec.EarlyArrival);
                    (r.ShiftId, r.AutoGroupId, r.HolidayGroupId) = (_links.Of("shift", spec.Shift), _links.Of("autogroup", spec.Group), _links.Of("holidaygroup", spec.HolidayGroup));
                }
                if (rule is null && isNew) _report.Note("norule", "People without attendance rules", "The old system has no shift or weekly off for them. Give them a rule, otherwise only their hours are counted.", true, who);
                _report.Count("People", read: 1, added: isNew ? 1 : 0, changed: !isNew && changed ? 1 : 0, same: changed ? 0 : 1);
                done.Add((p.Id, e, isNew || changed));
                var (oldId, item) = (p.Id, e);
                later.Add(() => { _links.Set("person", oldId, item.Id); _links.Print("person", oldId, print); _links.Print("path", oldId, pathPrint); if (spec is not null) _links.Print("rule", oldId, rulePrint); });
            }
            await db.SaveChangesAsync(_cancel);
            later.ForEach(l => l());
            Touched.UnionWith(done.Where(d => d.Fresh).Select(d => d.Item.Id));

            await Leavings([.. done.Select(d => (d.Old, d.Item))], leavings, moves);
            await Papers([.. documents.SelectMany(d => d)]);

            void Fill(Employee e, OldPerson p)
            {
                var who = $"{p.EmpNo} · {p.Name}";
                if (!Like(e.EmpNo, p.EmpNo) || e.Id == 0)
                {
                    var number = Cut(p.EmpNo, 40);
                    for (var n = 2; byNumber.TryGetValue(number, out var other) && other != e; n++) number = $"{Cut(p.EmpNo, 34)} ({n})";
                    if (number != p.EmpNo) _report.Note("samenumber", "Employee numbers used twice", "Two people had the same number, apart from blanks. The second one got an addition, because numbers must be unique. Correct it here and in payroll.", true, $"{number} · {p.Name}");
                    byNumber[e.EmpNo = number] = e;
                }
                e.Name = Cut(p.Name, 200);
                if (e.DeviceNo != p.DeviceNo)
                {
                    if (p.DeviceNo is { } d && devices.TryGetValue(d, out var other) && other != e) _report.Note("samedevice", "Terminal numbers used twice", "The second person was brought over without a number for terminals. Without one, their punches cannot be recognised.", true, who, $"{d}, already used by {other.EmpNo}");
                    else { e.DeviceNo = p.DeviceNo; if (p.DeviceNo is { } mine) devices[mine] = e; }
                }
                if (p.CardNo is not null && cards.TryGetValue(p.CardNo, out var holder) && holder != e) _report.Note("samecard", "Card numbers used twice", "The second person was brought over without the card.", true, who, $"Already used by {holder.EmpNo}");
                else if ((e.CardNo = CutOrNull(p.CardNo, 40)) is { } card) cards[card] = e;
                (e.Gender, e.BirthDate, e.JoinDate, e.Phone, e.Email) = (Mapping.Sex(p.Gender), p.Birth, p.Joined, CutOrNull(p.Phone, 30), Mapping.Email(p.Email, p.EmpNo));
                (e.DepartmentId, e.DesignationId, e.GradeId) = (_links.Of("list.Department", p.Department), _links.Of("list.Designation", p.Designation), _links.Of("list.Grade", p.Grade));
                (e.BatchId, e.CategoryId) = (_links.Of("list.Batch", p.Batch), _links.Of("list.Category", p.Category));
                (e.BlockedFrom, e.BlockedUntil, e.BlockReason) = (p.BlockedFrom, p.BlockedFrom is null ? null : p.BlockedUntil, p.BlockedFrom is null ? null : p.BlockReason);
                (e.State, e.LeftOn) = (p.LeftOn <= clock.Today ? EmployeeState.Left : EmployeeState.Active, p.LeftOn);
                if (p.LeftOn is null) e.LeftReason = null;
                var x = e.Private!;
                (x.FatherName, x.Address, x.EmergencyContact, x.PfNo, x.EsiNo, x.Uan, x.PanNo) = (p.Father, p.Address, p.SecondPhone, p.Pf, p.Esi, p.Uan, p.Pan);
                (x.MaritalStatus, x.BloodGroup) = (CutOrNull(p.Marital, 20), CutOrNull(p.Blood, 10));
                if (p.Aadhaar is not null && p.Aadhaar[0] is '0' or '1') _report.Note("aadhaar", "Aadhaar numbers that cannot be right", "Real ones have twelve digits and do not begin with 0 or 1. They were left out.", true, who);
                else (x.AadhaarLast4, x.AadhaarHash) = p.Aadhaar is { } a ? (a[^4..], Vault.Fingerprint(a)) : (null, null);
            }
        });
        if (terminals) await OnTerminals();
    }

    internal static OldRule? ReadRule(OldRow r) => r.Long("RuleOf") is null ? null : new(r.Int("ShiftType"), r.Text("Shift"), r.Raw("AltShiftWO"), r.Text("AltHoliday"), r.Text("NonShiftGroup"), r.Int("HolidayGroupID"),
        r.Int("CalculateWorkHour") ?? 1, r.Yes("LateApplicable"), r.Yes("ShiftEarlyAsExtra"), r.Yes("SinglePunchAllowed"), r.Yes("OverTimeApplicable"));

    /// <summary>One line per date on which the unit changed. When a date was entered twice, the later entry counts.</summary>
    internal static List<OldMove> Path(IEnumerable<OldMove> moves)
    {
        List<OldMove> path = [];
        foreach (var m in moves.GroupBy(m => m.Since).OrderBy(g => g.Key).Select(g => g.MaxBy(m => (m.CreatedOn, m.Id))!))
            if (path.Count == 0 || path[^1].UnitId != m.UnitId) path.Add(m);
        return path;
    }

    private RuleSpec Spec(OldRule r, string who, bool active, Dictionary<int, string> calendars)
    {
        var mode = Mapping.Mode(r.ShiftType);
        var shift = _links.Of("shift", r.Shift) is not null ? r.Shift : null;
        var group = mode == ShiftMode.Auto ? _links.Of("autogroup", r.Group) is not null ? r.Group : _links.OfKind("autogroup").Select(g => g.Old).FirstOrDefault() : null;
        string rest;
        try
        {
            (rest, var others) = Mapping.Rest(r.Weekdays, r.OtherOffs);
            if (mode == ShiftMode.Fixed && others.Where(o => o.Shift != shift).ToList() is { Count: > 0 } odd && active)
                _report.Note("weekdayshift", "Another shift on certain weekdays", "FaceMarQ plans one shift per person; other days belong into the roster. They got their main shift.", true, who, string.Join(", ", odd.Select(o => $"{o.Shift} on {System.Globalization.CultureInfo.InvariantCulture.DateTimeFormat.GetDayName((DayOfWeek)(o.Day % 7))}")));
        }
        catch (FormatException)
        {
            rest = Mapping.Rest(r.Weekdays, null).Offs;
            _report.Note("rest", "Weekly offs that cannot be read", "Only the offs of every week were taken over. Check the rule of these people.", true, who, r.OtherOffs);
        }
        if (active && r.HolidayGroupId is { } calendar && _links.Of("holidaygroup", calendar) is null)
            _report.Note("calendar", "People with a deleted holiday calendar", "The old system gives them no holidays either, because their calendar was deleted there. They were brought over without a calendar of their own, so the one of their unit applies as soon as the unit has one.", true, who, calendars.GetValueOrDefault(calendar, "unknown calendar"));
        if (active && mode == ShiftMode.Fixed && shift is null) _report.Note("noshift", "Fixed shift, but no shift given", "Their hours are counted, but nobody can be late or early. Choose a shift for them.", true, who);
        if (active && mode == ShiftMode.Auto && group is null) _report.Note("nogroup", "Automatic shift without a group", "Without a group no shift can be found. Choose one for them.", true, who);
        return new(mode, mode == ShiftMode.Fixed ? shift : null, group, rest, r.HolidayGroupId is { } h && _links.Of("holidaygroup", h) is not null ? h : null, Mapping.Hours(r.Hours), r.Late, r.Overtime, r.OnePunch, r.EarlyCounts);
    }

    private async Task Leavings(List<(long Old, Employee Item)> people, ILookup<long, OldLeaving> leavings, ILookup<long, OldMove> moves)
    {
        var here = await db.Leavings.ToDictionaryAsync(l => l.Id, _cancel);
        List<(OldLeaving Old, Leaving Item)> fresh = [];
        foreach (var (old, e) in people)
            foreach (var l in leavings[old].OrderBy(l => l.On))
            {
                // the date of return is not kept in the old system; the next unit is the best sign of it
                DateOnly? back = e.LeftOn is not null && l == leavings[old].MaxBy(x => x.On) ? null : moves[old].Where(m => m.Since > l.On).Select(m => (DateOnly?)m.Since).Min() ?? l.On.AddDays(1);
                var print = Mapping.Print(new { l, back });
                if (_links.Of("leaving", l.Id) is { } id && (!here.ContainsKey(id) || _links.IsSame("leaving", l.Id, print))) { _report.Count("Leavings", read: 1, same: 1); continue; }
                var item = _links.Of("leaving", l.Id) is { } known ? here[known] : here.Values.FirstOrDefault(x => x.EmployeeId == e.Id && x.LeftOn == l.On);
                _report.Count("Leavings", read: 1, added: item is null ? 1 : 0, changed: item is null ? 0 : 1);
                if (item is null) db.Leavings.Add(item = new Leaving { EmployeeId = e.Id, CreatedAt = Moment(l.CreatedOn) });
                (item.LeftOn, item.Reason, item.Note, item.ReturnedOn) = (l.On, Mapping.Reason(l.Type), l.Note, back);
                if (back is null) e.LeftReason = item.Reason;
                fresh.Add((l, item));
                _links.Print("leaving", l.Id, print);
            }
        await db.SaveChangesAsync(_cancel);
        foreach (var (l, item) in fresh) _links.Set("leaving", l.Id, item.Id);
    }

    private async Task Papers(List<OldDocument> documents)
    {
        var known = documents.Where(d => _links.Of("person", d.PersonId) is not null).ToList();
        await Sync("document", "Documents", known, d => $"{d.PersonId}:{d.Kind}", d => d.Kind.ToString(), db.EmployeeDocuments, d => d.Id, (o, d) => d.EmployeeId == _links.Of("person", o.PersonId) && d.Kind == o.Kind && d.ValidUntil == o.Until,
            o => new EmployeeDocument { EmployeeId = _links.Of("person", o.PersonId)!.Value, Kind = o.Kind }, (d, o) => (d.ValidFrom, d.ValidUntil) = (o.From, o.Until), []);
    }

    /// <summary>Who is stored on which terminal, and which units share a terminal of another unit.</summary>
    private async Task OnTerminals()
    {
        var rows = await _old.Read(OldQuery.OnTerminals, r => new OldOnTerminal(r.Int("DeviceID")!.Value, r.Long("EmployeeID")!.Value, r.Int("Status") ?? 0), _cancel);
        await Together(async () =>
        {
            var people = await db.Employees.AsNoTracking().Select(e => new { e.Id, e.EmpNo, e.Name, e.UnitId, e.State }).ToDictionaryAsync(e => e.Id, _cancel);
            var terminals = await db.Terminals.AsNoTracking().ToDictionaryAsync(t => t.Id, _cancel);
            var here = await db.TerminalPeople.ToDictionaryAsync(p => (p.TerminalId, p.EmployeeId), _cancel);
            Dictionary<(int Unit, int Terminal), int> visitors = [];
            List<(int Terminal, int Person, int Unit)> guests = [];
            foreach (var row in rows)
            {
                if (_links.Of("terminal", row.TerminalId) is not { } t || _links.Of("person", row.PersonId) is not { } p || !terminals.TryGetValue(t, out var terminal) || !people.TryGetValue(p, out var person)) continue;
                if (person.State == EmployeeState.Left)
                {
                    _report.Count("People on terminals", read: 1, left: 1);
                    if (terminal.RetiredAt is null) _report.Note("ghosts", "Left, but still stored on a terminal", "They could still punch there. Remove them at the terminal, or let FaceMarQ do it after the switch-over.", true, $"{person.EmpNo} · {person.Name}", terminal.Name, $"/people/{p}");
                    continue;
                }
                if (person.UnitId != terminal.UnitId) visitors[(person.UnitId, t)] = visitors.GetValueOrDefault((person.UnitId, t)) + 1;
                // 0 is name and number only, 1 was enrolled there, 2 was sent there
                var face = row.Status is 1 or 2;
                if (here.TryGetValue((t, p), out var known))
                {
                    _report.Count("People on terminals", read: 1, same: known.HasFace == face ? 1 : 0, changed: known.HasFace == face ? 0 : 1);
                    if (known.HasFace != face) (known.HasFace, known.UpdatedAt) = (face, clock.Utc);
                    continue;
                }
                _report.Count("People on terminals", read: 1, added: 1);
                db.TerminalPeople.Add(new TerminalPerson { TerminalId = t, EmployeeId = p, State = OnTerminal.Present, HasFace = face, UpdatedAt = clock.Utc });
                if (person.UnitId != terminal.UnitId) guests.Add((t, p, person.UnitId));
            }
            // a few visitors do not make a shared terminal: every colleague would be sent there
            var size = people.Values.Where(p => p.State == EmployeeState.Active).CountBy(p => p.UnitId).ToDictionary();
            var shared = await db.UnitTerminals.Select(u => new { u.UnitId, u.TerminalId }).ToListAsync(_cancel);
            foreach (var ((unit, t), n) in visitors)
                if (n * 2 >= size[unit] && shared.TrueForAll(s => (s.UnitId, s.TerminalId) != (unit, t))) db.UnitTerminals.Add(new UnitTerminal { UnitId = unit, TerminalId = t });
            await db.SaveChangesAsync(_cancel);
            // the others go on punching there as well; without this they would be taken off as people of a foreign unit.
            // only when they are new here: somebody may have taken them off since
            var also = (await db.UnitTerminals.Select(u => new { u.UnitId, u.TerminalId }).ToListAsync(_cancel)).Select(u => (u.TerminalId, u.UnitId)).ToHashSet();
            foreach (var g in guests.Where(g => !also.Contains((g.Terminal, g.Unit))).GroupBy(g => g.Terminal, g => g.Person))
            {
                var picked = settings.Private<HandPicked>(HandPicked.Key(g.Key)) ?? HandPicked.None;
                await settings.Set(db, HandPicked.Key(g.Key), picked with { Kept = [.. picked.Kept.Union(g.Except(picked.Left)).Order()] });
            }
        });
    }

    /// <summary>Faces of people who still work here. What belongs to leavers is not copied, because nobody needs it any more.</summary>
    public async Task Faces()
    {
        var list = await _old.Read(OldQuery.TemplateList, r => new OldTemplateInfo(r.Long("ID")!.Value, r.Long("EmployeeID")!.Value, r.Time("CreatedOn")!.Value, r.Long("Size") ?? 0, r.Long("PictureSize") ?? 0), _cancel);
        var active = (await db.Employees.Where(e => e.State == EmployeeState.Active).Select(e => e.Id).ToListAsync(_cancel)).ToHashSet();
        var refused = (await db.Consents.GroupBy(c => c.EmployeeId).Where(g => g.All(c => c.WithdrawnAt != null)).Select(g => g.Key).ToListAsync(_cancel)).ToHashSet();
        var mine = list.Where(t => _links.Of("person", t.PersonId) is { } p && active.Contains(p) && !refused.Contains(p)).ToList();
        _report.Count("Faces", read: list.Count, left: list.Count - mine.Count);
        var wanted = mine.Where(t => !_links.IsSame("template", t.Id, Mapping.Print(t))).ToList();
        _report.Count("Faces", same: mine.Count - wanted.Count);
        var done = 0;
        foreach (var part in wanted.Chunk(OldQuery.Keys))
        {
            var rows = (await _old.Lookup(OldQuery.Templates, [.. part.Select(t => t.Id)], 0L, r => new OldTemplate(r.Long("ID")!.Value, r.Text("Picture"), r.Text("FaceTemplate"), r.Text("AttendanceInfo")), _cancel)).ToDictionary(t => t.Id);
            var ids = part.Select(t => _links.Of("person", t.PersonId)!.Value).ToList();
            List<Guid> replaced = [];
            await Together(async () =>
            {
                var people = await db.Employees.Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, _cancel);
                var here = await db.DeviceTemplates.Where(t => ids.Contains(t.EmployeeId)).ToListAsync(_cancel);
                foreach (var info in part)
                {
                    if (!rows.TryGetValue(info.Id, out var row)) continue;
                    var e = people[_links.Of("person", info.PersonId)!.Value];
                    var any = false;
                    foreach (var (family, data) in new[] { (TerminalFamily.Fa, Mapping.FaTemplate(row)), (TerminalFamily.Vf, Mapping.VfTemplate(row)) })
                    {
                        if (data is null) continue;
                        any = true;
                        // a face taken by FaceMarQ in the meantime is newer than this one
                        var before = here.Where(t => t.EmployeeId == e.Id && t.Family == family).ToList();
                        if (before.Exists(t => t.CreatedAt > Moment(info.CreatedOn))) continue;
                        db.DeviceTemplates.RemoveRange(before);
                        db.DeviceTemplates.Add(new DeviceTemplate { EmployeeId = e.Id, Family = family, Data = data, CreatedAt = Moment(info.CreatedOn) });
                    }
                    if (!any) _report.Note("noface", "Faces that cannot be used", "The old system has a record for them, but no face in it that a terminal accepts. Take their face again.", true, $"{e.EmpNo} · {e.Name}", null, $"/people/{e.Id}");
                    // only a photo that came from the old system itself is replaced
                    var again = e.PhotoId is { } now && _links.IsSame("photo", info.PersonId, Mapping.Print(now));
                    if (Mapping.Picture(row.Picture) is { } picture && (e.PhotoId is null || again))
                    {
                        if (e.PhotoId is { } old) replaced.Add(old);
                        e.PhotoId = await files.Add(db, picture, Files.PictureType(picture), "photo", e.Id);
                        _links.Print("photo", info.PersonId, Mapping.Print(e.PhotoId.Value));
                    }
                    _links.Print("template", info.Id, Mapping.Print(info));
                    _report.Count("Faces", added: any ? 1 : 0, left: any ? 0 : 1);
                }
                await db.SaveChangesAsync(_cancel);
            });
            if (replaced.Count > 0) await files.Remove(db, replaced);
            _progress(done += part.Length, wanted.Count);
        }
    }
}
