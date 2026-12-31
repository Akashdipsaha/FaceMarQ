using FaceMarq.Core.Access;
using FaceMarq.Data;
using FaceMarq.Platform;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;

namespace FaceMarq.Server;

public static class Start
{
    public static readonly FileExtensionContentTypeProvider FileTypes = new() { Mappings = { [".onnx"] = "application/octet-stream", [".wasm"] = "application/wasm", [".mjs"] = "text/javascript", [".webmanifest"] = "application/manifest+json" } };

    /// <summary>Brings the database up to date and adds what every installation starts with.</summary>
    public static async Task Prepare(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Db>();
        await db.Database.MigrateAsync();
        if (!await db.Roles.AnyAsync())
        {
            db.Roles.AddRange(Permissions.StartRoles.Select(r => new Role { Name = r.Name, Description = r.Description, IsAdmin = r.IsAdmin, Permissions = r.Keys }));
            var company = new UnitType { Name = "Company" };
            var branch = new UnitType { Name = "Branch", Parent = company };
            db.UnitTypes.AddRange(company, branch, new UnitType { Name = "Department", Parent = branch });
            db.LeaveTypes.AddRange(
                new LeaveType { Code = "CL", Name = "Casual leave", DaysPerYear = 10 }, new LeaveType { Code = "SL", Name = "Sick leave", DaysPerYear = 7 },
                new LeaveType { Code = "EL", Name = "Earned leave", DaysPerYear = 15 }, new LeaveType { Code = "CO", Name = "Compensatory off" }, new LeaveType { Code = "LWP", Name = "Leave without pay", Paid = false });
            await db.SaveChangesAsync();
        }
        await NewWords(db);
        var clock = scope.ServiceProvider.GetRequiredService<Clock>();
        clock.Zone = TimeZoneInfo.FindSystemTimeZoneById(scope.ServiceProvider.GetRequiredService<Settings>().Text("company.zone"));
        // work that was running when the server stopped will not go on by itself
        await db.TaskRuns.Where(t => t.State == "Running").ExecuteUpdateAsync(s => s.SetProperty(t => t.State, "Failed").SetProperty(t => t.Message, "The server was restarted. Please start it again.").SetProperty(t => t.FinishedAt, DateTimeOffset.UtcNow));
    }

    /// <summary>Devices were called terminals before. What installations have stored under the old word gets the new one.</summary>
    private static async Task NewWords(Db db)
    {
        if (!await db.Roles.AnyAsync(r => r.Name == "Device technician"))
            await db.Roles.Where(r => r.Name == "Terminal technician").ExecuteUpdateAsync(s => s.SetProperty(r => r.Name, "Device technician").SetProperty(r => r.Description, r => r.Description == "Looks after the terminals" ? "Looks after the devices" : r.Description));
        await db.Alerts.Where(a => a.Link!.StartsWith("/terminals")).ExecuteUpdateAsync(s => s
            .SetProperty(a => a.Link, a => "/devices" + a.Link!.Substring(10))
            // whole sentences only: names of devices and people stay as they were typed
            .SetProperty(a => a.Title, a => a.Title.Replace("A new terminal is calling in", "A new device is calling in"))
            .SetProperty(a => a.Text, a => a.Text!.Replace("Punches stay on the terminal and", "Punches stay on the device and")));
    }

    /// <summary>For updates that bring a wish of the customer along. What somebody chose on the settings page stays.</summary>
    public static async Task<bool> DefaultSetting(IServiceProvider services, string key, string value)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Db>();
        if (SettingList.All.FirstOrDefault(s => s.Key == key) is not { Type: SettingType.Text or SettingType.Emails }) { Console.WriteLine($"There is no text setting '{key}'."); return false; }
        if (!await db.Settings.AnyAsync(s => s.Key == key)) await scope.ServiceProvider.GetRequiredService<Settings>().Set(db, key, value);
        return true;
    }

    public static async Task ResetPassword(IServiceProvider services, string name)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Db>();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Name == name.ToLowerInvariant());
        if (user is null) { Console.WriteLine($"There is no user '{name}'."); return; }
        Console.Write("New password: ");
        var password = Console.ReadLine();
        try { PlatformModule.CheckPassword(scope.ServiceProvider.GetRequiredService<Settings>(), password); }
        catch (Problem p) { Console.WriteLine(p.Message); return; }
        (user.PasswordHash, user.LockedUntil, user.FailedCount, user.Disabled, user.MustChangePassword) = (Passwords.Hash(password!), null, 0, false, true);
        // an end date that has passed would keep the user out, whatever the password
        if (user.ValidUntil < DateOnly.FromDateTime(DateTime.Now)) user.ValidUntil = null;
        db.Audit("Reset password", "User", user.Name, user.Id);
        await db.SaveChangesAsync();
        await db.Sessions.Where(s => s.UserId == user.Id).ExecuteDeleteAsync();
        Console.WriteLine("Done. The user has to choose a new one at the next sign-in.");
    }

    /// <summary>Development only: pages come from the Vite server, the API from here.</summary>
    public static void ForwardTo(WebApplication app, string web)
    {
        var client = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = new Uri(web) };
        app.MapFallback("{**path}", async http =>
        {
            using var ask = new HttpRequestMessage(HttpMethod.Get, http.Request.Path + http.Request.QueryString);
            if (http.Request.Headers.Accept.ToString() is { Length: > 0 } accept) ask.Headers.TryAddWithoutValidation("Accept", accept);
            using var got = await client.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, http.RequestAborted);
            http.Response.StatusCode = (int)got.StatusCode;
            http.Response.ContentType = got.Content.Headers.ContentType?.ToString();
            await got.Content.CopyToAsync(http.Response.Body, http.RequestAborted);
        });
    }
}
