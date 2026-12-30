namespace FaceMarq.Terminals.Link;

/// <summary>One command to a terminal. A job is one or more of these.</summary>
public abstract record Step
{
    /// <summary>How long the terminal may take to answer.</summary>
    public virtual TimeSpan Patience => TimeSpan.FromSeconds(45);
    /// <summary>The job goes on when only this command is refused.</summary>
    public bool Optional { get; init; }

    public string Write(TerminalFamily family) => family == TerminalFamily.Vf ? Vf.Answer("GetRequest", Command, ForVf()) : Fa.Write(Command, ForFa());
    protected abstract string Command { get; }
    protected abstract IEnumerable<(string, string)> ForFa();
    protected virtual IEnumerable<KeyValuePair<string, object>> ForVf() => ForFa().Select(f => new KeyValuePair<string, object>(f.Item1, f.Item2));
    protected const string ClockFormat = "yyyy-MM-dd HH:mm:ss";
}

public sealed record AddName(long Number, string Name, string EmpNo) : Step
{
    protected override string Command => "AddNameTable";
    protected override IEnumerable<(string, string)> ForFa() => [($"{Number}", Fa.Name(Name, EmpNo))];
    protected override IEnumerable<KeyValuePair<string, object>> ForVf() => [new("nameTable", new[] { new Dictionary<string, string> { ["name"] = Name, ["id"] = $"{Number}" } })];
}

/// <summary>A person with a face. The text family gets back what one of its terminals sent; the JSON family works from a picture.</summary>
public sealed record SetPerson(long Number, string Name, string EmpNo, string? Template, byte[]? Picture) : Step
{
    // identity comes from FaceMarq; what only one device knew is not passed on
    private static readonly HashSet<string> Ours = ["result", "reason", "notify", "id", "name", "sn", "type", "alg_edition", "dev_id", "password", "holidayex"];
    private static readonly (string Key, string Start)[] Kept = [("authority", "0X0"), ("card_num", "0Xffffffff"), ("calid", "0"), ("check_type", "face"), ("opendoor_type", "face")];
    protected override string Command => "SetEmployee";

    protected override IEnumerable<(string, string)> ForFa()
    {
        var stored = Fa.Read(Template ?? throw new InvalidOperationException("There is no face to send."));
        yield return ("id", $"{Number}");
        yield return ("name", Fa.Name(Name, EmpNo));
        foreach (var (key, start) in Kept) yield return (key, stored[key] ?? start);
        yield return ("password", "");
        yield return ("holidayex", "false");
        foreach (var f in stored.Fields.Where(f => !Ours.Contains(f.Key) && Kept.All(k => k.Key != f.Key))) yield return (f.Key, f.Value);
    }

    protected override IEnumerable<KeyValuePair<string, object>> ForVf()
    {
        var picture = Template is null ? null : Vf.Read(Template)["capturejpg"];
        return
        [
            new("id", $"{Number}"), new("name", Name), new("capturejpg", picture ?? Convert.ToBase64String(Picture ?? throw new InvalidOperationException("There is no face to send."))),
            new("finger_data", Array.Empty<string>()), new("userType", 1), new("job_num", EmpNo), new("recogPermission", 0), new("recogType", 0),
        ];
    }
}

public sealed record DeletePerson(long Number) : Step
{
    protected override string Command => "DeleteEmployee";
    protected override IEnumerable<(string, string)> ForFa() => [("id", $"{Number}")];
}

public sealed record DeleteName(long Number) : Step
{
    protected override string Command => "DeleteNameTable";
    protected override IEnumerable<(string, string)> ForFa() => [("id", $"{Number}")];
}

public sealed record EnrolPerson(long Number, string Name, string EmpNo) : Step
{
    // somebody has to walk up to the terminal
    public override TimeSpan Patience => TimeSpan.FromMinutes(5);
    protected override string Command => "EnrollEmployee";
    protected override IEnumerable<(string, string)> ForFa() => [("id", $"{Number}"), ("name", Fa.Name(Name, EmpNo).TrimEnd()), ("dutyrule", "1"), ("photo", "1"), ("save", "1"), ("authority", "17")];
    protected override IEnumerable<KeyValuePair<string, object>> ForVf() => [new("id", $"{Number}"), new("name", Name), new("userType", 1)];
}

public sealed record GetPerson(long Number) : Step
{
    protected override string Command => "GetEmployee";
    protected override IEnumerable<(string, string)> ForFa() => [("id", $"{Number}")];
    protected override IEnumerable<KeyValuePair<string, object>> ForVf() => [new("id", $"{Number}"), new("userType", 1)];
}

public sealed record GetPunches(DateTime From, DateTime To) : Step
{
    public override TimeSpan Patience => TimeSpan.FromMinutes(5);
    protected override string Command => "GetRecord";
    protected override IEnumerable<(string, string)> ForFa() => [("start_time", From.ToString(ClockFormat)), ("end_time", To.ToString(ClockFormat))];
}

public sealed record ListPeople : Step
{
    public override TimeSpan Patience => TimeSpan.FromMinutes(2);
    protected override string Command => "GetEmployeeID";
    protected override IEnumerable<(string, string)> ForFa() => [];
}

public sealed record ListManagers : Step
{
    protected override string Command => "GetManagerID";
    protected override IEnumerable<(string, string)> ForFa() => [];
}

public sealed record DeleteManager(string Number) : Step
{
    protected override string Command => "DeleteManager";
    protected override IEnumerable<(string, string)> ForFa() => [("id", Number)];
}

/// <summary>The time is filled in when the command is written, not when the job was made.</summary>
public sealed record SetTime(Func<DateTime> Now) : Step
{
    protected override string Command => "SetDeviceInfo";
    protected override IEnumerable<(string, string)> ForFa()
    {
        var now = Now();
        return [("time", now.ToString(ClockFormat)), ("week", $"{(now.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)now.DayOfWeek)}")];
    }
}

public sealed record GetInfo : Step
{
    protected override string Command => "GetDeviceInfo";
    protected override IEnumerable<(string, string)> ForFa() => [];
}
