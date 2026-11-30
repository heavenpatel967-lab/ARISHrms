using System.Security.Claims;
using ARISHrms.Data;
using ARISHrms.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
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
    Console.Error.WriteLine("ArisHRMS.db not found: " + (dbPath ?? "(not set)"));
    Console.Error.WriteLine("Open appsettings.json (next to ARISHrms.Web.exe) and set ArisHrms:DatabasePath to the");
    Console.Error.WriteLine("ArisHRMS.db in the desktop app's folder, e.g.  \"C:\\\\ARISHrms\\\\ArisHRMS.db\"  (use double backslashes).");
    Console.Error.WriteLine("Press Enter to close.");
    Console.ReadLine();
    return 1;
}

DatabaseInitializer.UseDatabaseFile(dbPath);
DatabaseInitializer.Initialize();          // same safe CREATE IF NOT EXISTS / add-column-if-missing as the desktop app
WebUserStore.EnsureTable();                // the only new table: web logins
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
            // a deleted user, or a changed password, ends every old sign-in at once
            OnValidatePrincipal = async ctx =>
            {
                string id = ctx.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                string stamp = ctx.Principal?.FindFirst(WebUserStore.StampClaim)?.Value;
                if (!int.TryParse(id, out int uid) || !WebUserStore.IsValid(uid, stamp))
                {
                    ctx.RejectPrincipal();
                    await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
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
Console.WriteLine("Keep this window open (or start it automatically - see ARISHrms.Web\\README-WEB.md).");
app.Run();
return 0;
