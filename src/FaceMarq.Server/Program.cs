using System.Reflection;
using System.Text.Json.Serialization;
using FaceMarq.Data;
using FaceMarq.Platform;
using FaceMarq.Server;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;

// facemarq                          run the server
// facemarq prepare                  bring the database up to date and end; the installer does this before it starts the service
// facemarq demo                     fill an empty database with a made-up company
// facemarq import                   copy the old records, see ImportCommand
// facemarq reset-password <user>    set a new password from the server's console
// facemarq default-setting <key> <value>   fill in a setting that nobody has chosen yet
// facemarq types <folder>           write the TypeScript types of the API
var command = args.FirstOrDefault(a => a is "prepare" or "demo" or "import" or "reset-password" or "default-setting" or "types");

var modules = Directory.GetFiles(AppContext.BaseDirectory, "FaceMarq.*.dll").Select(f => Assembly.Load(Path.GetFileNameWithoutExtension(f)))
    .SelectMany(a => a.GetExportedTypes()).Where(t => typeof(IModule).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false })
    .Select(t => (IModule)Activator.CreateInstance(t)!).OrderBy(m => m.Name == "Platform" ? "" : m.Name, StringComparer.Ordinal).ToList();

if (command == "types")
{
    Directory.CreateDirectory(args[^1]);
    foreach (var m in modules) File.WriteAllText(Path.Combine(args[^1], m.Name.ToLowerInvariant() + ".ts"), TypeScript.From(m.GetType().Assembly));
    return;
}

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true).AddEnvironmentVariables("FACEMARQ_").AddCommandLine(args);
builder.Host.UseWindowsService(o => o.ServiceName = "FaceMarQ");
builder.WebHost.ConfigureKestrel(k => { k.AddServerHeader = false; k.Limits.MaxRequestBodySize = 20 * 1024 * 1024; });
Vault.Open(Path.Combine(Files.Folder(builder.Configuration), "facemarq.key"));

builder.Services.AddDbContext<Db>(o => DbForMigrations.Setup((DbContextOptionsBuilder<Db>)o, builder.Configuration.GetConnectionString("Default")!));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddResponseCompression(o => o.EnableForHttps = true);
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // behind Docker the proxy is not on this computer
    if (builder.Configuration["Proxy"] is { Length: > 0 } net) o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(net));
});
foreach (var m in modules) m.AddServices(builder.Services, builder.Configuration);

var app = builder.Build();
await Start.Prepare(app.Services);
if (command == "prepare") return;
if (command == "demo") { await Demo.Fill(app.Services); return; }
if (command == "import") { Environment.ExitCode = await FaceMarq.Bridge.ImportCommand.Run(app.Services, app.Configuration) ? 0 : 1; return; }
if (command == "reset-password") { await Start.ResetPassword(app.Services, args[^1]); return; }
if (command == "default-setting") { Environment.ExitCode = await Start.DefaultSetting(app.Services, args[^2], args[^1]) ? 0 : 1; return; }

var hsts = app.Configuration.GetValue<bool>("Hsts");
app.UseForwardedHeaders();
app.UseResponseCompression();
// tells open pages that they belong to an older version, without giving away which one runs here
var sign = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(FaceMarq.Setup.Updates.Current + FaceMarq.Setup.Updates.Full)))[..8];
app.Use((http, next) =>
{
    var h = http.Response.Headers;
    if (http.Request.Path.StartsWithSegments("/api")) h["X-Version"] = sign;
    h.XContentTypeOptions = "nosniff";
    h["Referrer-Policy"] = "same-origin";
    h["Permissions-Policy"] = "camera=(self), geolocation=(self), microphone=()";
    h.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data: blob:; media-src 'self' blob:; style-src 'self' 'unsafe-inline'; script-src 'self' 'wasm-unsafe-eval'" + (app.Environment.IsDevelopment() ? " 'unsafe-inline'" : "") + "; connect-src 'self'" + (app.Environment.IsDevelopment() ? " ws:" : "") + "; worker-src 'self' blob:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    // only with a public certificate: browsers apply it to every port of this name, so an old website on the same server
    // would stop opening, and nobody could go on when the self-made certificate has run out
    if (hsts && http.Request.IsHttps) h.StrictTransportSecurity = "max-age=31536000";
    return next(http);
});
app.UseMiddleware<ProblemMiddleware>();
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions { ContentTypeProvider = Start.FileTypes, OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = c.Context.Request.Path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache" });
app.UseRouting();
app.UseMiddleware<SessionMiddleware>();

var api = app.MapGroup("/api");
foreach (var m in modules) m.Map(api);
app.MapGet("/health", async (Db db) => await db.Database.CanConnectAsync() ? Results.Text("ok") : Results.StatusCode(503));
app.MapFallback("/api/{**rest}", () => Results.NotFound(new { message = "There is no such address in the API." })).Open();
if (app.Configuration["Web"] is { Length: > 0 } web) Start.ForwardTo(app, web);
else app.MapFallbackToFile("index.html");
app.Run();

public partial class Program;
