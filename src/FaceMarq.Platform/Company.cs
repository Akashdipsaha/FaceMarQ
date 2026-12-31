using FaceMarq.Data;
using Microsoft.EntityFrameworkCore;

namespace FaceMarq.Platform;

public static class Company
{
    /// <summary>What the sign-in page says to people who have not signed in yet.</summary>
    public static async Task<string> Greeting(Db db, Settings settings) => settings.Text("company.signIn").Trim() switch { "" => await Name(db, settings), "-" => "", var line => line };

    /// <summary>The name at the top of reports: the one in the settings, or else the companies at the top of the units.</summary>
    public static async Task<string> Name(Db db, Settings settings)
    {
        var set = settings.Text("company.name");
        if (!set.Equals("FaceMarQ", StringComparison.OrdinalIgnoreCase)) return set;
        var top = await db.Units.IgnoreQueryFilters().Where(u => u.ParentId == null && u.ArchivedAt == null).OrderBy(u => u.Name).Select(u => u.Name).Take(4).ToListAsync();
        return top.Count is > 0 and < 4 ? string.Join(", ", top) : set;
    }
}
