using System.Security.Claims;
using ARISHrms.Data;
using ARISHrms.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

// content root = the program folder, so appsettings.json is found however the program is started
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

// ---- the desktop app's database: must already exist (never create an empty one by mistake) ----
string dbPath = builder.Configuration["ArisHrms:DatabasePath"];
if (string.IsNullOrWhiteSpace(dbPath) || !File.Exists(dbPath))
{
    string msg = "ArisHRMS.db not found: " + (dbPath ?? "(not set)") + Environment.NewLine +
                 "Open appsettings.json (next to ARISHrms.Web.exe) and set ArisHrms:DatabasePath to the" + Environment.NewLine +
                 "ArisHRMS.db in the desktop app's folder, e.g.  \"C:\\\\ARISHrms\\\\ArisHRMS.db\"  (use double backslashes).";
    Console.Error.WriteLine(msg);
    // when it runs as a Windows service there is no window - leave the reason in a file next to the program
    try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "STARTUP-ERROR.txt"), DateTime.Now + Environment.NewLine + msg); } catch { }
    if (Environment.UserInteractive)
    {
        Console.Error.WriteLine("Press Enter to close.");
        Console.ReadLine();
    }
    return 1;
}
try { File.Delete(Path.Combine(AppContext.BaseDirectory, "STARTUP-ERROR.txt")); } catch { }

// Runs as a Windows service (starts when the PC is switched on, nobody has to sign in to Windows).
// Started by double-click it still runs in a normal window.
builder.Services.AddWindowsService(o => o.ServiceName = "ARISHrmsWeb");

// Sign-in keys kept next to the program, so phones stay signed in after a restart
var keys = builder.Services.AddDataProtection()
    .SetApplicationName("ARISHrms.Web")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(AppContext.BaseDirectory, "keys")));
if (OperatingSystem.IsWindows()) keys.ProtectKeysWithDpapi(protectToLocalMachine: true);

DatabaseInitializer.UseDatabaseFile(dbPath);
DatabaseInitializer.Initialize();          // same safe CREATE IF NOT EXISTS / add-column-if-missing as the desktop app
WebUserStore.EnsureTable();                // web logins and what each user may see and change
ActivityLog.EnsureTable();                 // who did what and when (menu → Activity log, admins only)
SetupCode.CreateIfNoUsers();

// ---- sign-in ----
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/Login";
        o.LogoutPath = "/Logout";
        o.AccessDeniedPath = "/Login";
        o.ExpireTimeSpan = TimeSpan.FromDays(14);
        o.SlidingExpiration = true;
        o.Cookie.Name = "aris.auth";
        o.Cookie.HttpOnly = true;
        o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.Events = new CookieAuthenticationEvents
        {
            // a signed-in user opened an admin screen: back to Home with a message (not the sign-in page), and it is logged
            OnRedirectToAccessDenied = ctx =>
            {
                string page = AccessRules.NameOf(ctx.Request.Path);
                var e = ActivityLog.For(ctx.HttpContext, page, "Opened " + page);
                e.Outcome = ActivityLog.Refused;
                e.Message = "Admins only";
                ActivityLog.Write(e);
                var temp = ctx.HttpContext.RequestServices.GetRequiredService<ITempDataDictionaryFactory>().GetTempData(ctx.HttpContext);
                temp["Err"] = "Only an admin can open that.";
                temp.Save();
                ctx.Response.Redirect("/");
                return Task.CompletedTask;
            },
            // a deleted user, or a changed password, ends every old sign-in at once
            OnValidatePrincipal = async ctx =>
            {
                string id = ctx.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                string stamp = ctx.Principal?.FindFirst(WebUserStore.StampClaim)?.Value;
                var user = int.TryParse(id, out int uid) ? WebUserStore.ForCookie(uid, stamp) : null;
                if (user == null)
                {
                    ctx.RejectPrincipal();
                    await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    return;
                }
                // an admin changed this user's access: it counts from the next tap, without signing in again
                if (ctx.Principal.FindFirst(WebUserStore.AdminClaim)?.Value != (user.Admin ? "1" : "0") ||
                    (ctx.Principal.FindFirst(Access.Claim)?.Value ?? "") != (user.Access ?? ""))
                {
                    ctx.ReplacePrincipal(WebUserStore.Principal(user));
                    ctx.ShouldRenew = true;
                }
            }
        };
    });

builder.Services.AddAuthorization(o =>
    o.AddPolicy("Admin", p => p.RequireClaim(WebUserStore.AdminClaim, "1")));

builder.Services.AddRazorPages(o =>
{
    o.Conventions.AuthorizeFolder("/");
    o.Conventions.AllowAnonymousToPage("/Login");
    o.Conventions.AllowAnonymousToPage("/Setup");
    o.Conventions.AllowAnonymousToPage("/Error");
    o.Conventions.AuthorizePage("/Users", "Admin");
    o.Conventions.AuthorizePage("/Data", "Admin");
    o.Conventions.AuthorizePage("/AttendanceSettings", "Admin");
    o.Conventions.AuthorizePage("/Activity", "Admin");
    // what each user may open and change, and the activity log (Web/AccessFilter.cs)
    o.Conventions.ConfigureFilter(new AccessFilter());
});

// Cloudflare Tunnel (cloudflared on this PC) forwards https requests to http://localhost
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
});

var app = builder.Build();

app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
    app.UseExceptionHandler("/Error");

app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Referrer-Policy"] = "no-referrer";
    await next();
});

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

// "Add to Home screen" on Android / iOS
app.MapGet("/manifest.webmanifest", () => Results.Text(WebAssets.Manifest, "application/manifest+json")).AllowAnonymous();
app.MapGet("/icon.svg", () => Results.Text(WebAssets.IconSvg, "image/svg+xml")).AllowAnonymous();

app.MapRazorPages();

Console.WriteLine("ARIS HRMS web is running. Database: " + DatabaseInitializer.DbPath);
if (Environment.UserInteractive)
    Console.WriteLine("Keep this window open - or run install-service.cmd once, so it starts with the PC (see README-WEB.md).");
try
{
    app.Run();
}
catch (IOException ex) when (ex.InnerException is Microsoft.AspNetCore.Connections.AddressInUseException || ex.Message.Contains("address already in use", StringComparison.OrdinalIgnoreCase))
{
    // usually the Windows service (or another window) is already running - that copy is the one to use
    string msg = "ARIS HRMS web is ALREADY RUNNING on this PC (probably as the Windows service, or in another window)." + Environment.NewLine +
                 "Close this window and open http://localhost:5080 - the setup code is in SETUP-CODE.txt.";
    Console.Error.WriteLine(msg);
    try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "STARTUP-ERROR.txt"), DateTime.Now + Environment.NewLine + msg); } catch { }
    if (Environment.UserInteractive) { Console.Error.WriteLine("Press Enter to close."); Console.ReadLine(); }
    return 1;
}
return 0;
