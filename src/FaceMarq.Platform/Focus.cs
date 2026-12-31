using System.Text.RegularExpressions;
using FaceMarq.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace FaceMarq.Platform;

/// <summary>
/// The company or unit somebody chose at the top of the page. Lists, figures, reports and exports are then answered as if the
/// user only had that unit and those below it. It never adds a right, and it does not touch forms, setup or saving:
/// a form that got shortened lists would write them back shortened.
/// </summary>
public static partial class Focus
{
    public const string Cookie = "fm_focus";

    [GeneratedRegex(@"^/api/(live|today(/.*)?|time(/.*)?|people(/.*)?|faces(/(summary|people))?|terminals(/(jobs|send/people))?|reports(/.*)?|requests(/(export|leave/.*))?)/?$")]
    private static partial Regex Lists();
    // one person or terminal, rules of the whole company, and things that are changed on the same page
    [GeneratedRegex(@"/\d+(/|$)|^/api/(people/(new|import/fields)|reports/(schedules|payroll/(setup|layouts))|time/(holidays|shifts|auto-groups|overtime-slabs|roster/patterns))(/|$)")]
    private static partial Regex Whole();

    public static bool Counts(string method, string path) => HttpMethods.IsGet(method) ? Lists().IsMatch(path) && !Whole().IsMatch(path) : path == "/api/reports/payroll/export";

    /// <summary>Narrows what this request sees. A unit the user may not see, or that is gone, changes nothing.</summary>
    internal static async Task Apply(HttpContext http, Db db, Me me)
    {
        if (!Counts(http.Request.Method, http.Request.Path.Value ?? "") || !int.TryParse(http.Request.Cookies[Cookie], out var id) || !me.Sees(id)) return;
        if (await db.Units.Where(u => u.Id == id && u.ArchivedAt == null).Select(u => u.Name).FirstOrDefaultAsync() is not { } name) return;
        var below = await UnitTree.Below(db, [id]);
        me.Units = me.Units is { } mine ? [.. below.Intersect(mine)] : below;
        (me.Focus, me.FocusUnits) = (name, me.Units);
        db.VisibleUnits = me.Units;
    }
}
