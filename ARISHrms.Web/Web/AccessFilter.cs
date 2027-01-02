using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;

namespace ARISHrms.Web
{
    /// <summary>
    /// Runs before every page and every button of the web version (Program.cs):
    /// 1. refuses what the signed-in user may not open or change (see Access), even if someone sends it without the button;
    /// 2. writes the activity log: every change, every refused attempt and every download.
    /// A page or button that is not listed in AccessRules is for admins only, so nothing new is ever open by mistake.
    /// </summary>
    public sealed class AccessFilter : IAsyncPageFilter
    {
        public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context) => Task.CompletedTask;

        public async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext ctx, PageHandlerExecutionDelegate next)
        {
            var http = ctx.HttpContext;
            // not signed in: only Login / Setup / Error get here (Program.cs sends everything else to the sign-in page)
            if (http.User?.Identity?.IsAuthenticated != true) { await next(); return; }

            bool post = !HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method);
            var rule = AccessRules.For(ctx.ActionDescriptor.ViewEnginePath, ctx.HandlerMethod?.Name, post, http);
            var page = ctx.HandlerInstance as PageModel;

            if (!rule.Allowed(http.User))
            {
                var refused = ActivityLog.For(http, rule.ScreenName, rule.Action ?? "Opened " + rule.ScreenName);
                refused.Outcome = ActivityLog.Refused;
                refused.Message = "No permission";
                refused.EmpCode = EmpCode(http);
                refused.Details = ActivityLog.Summarize(http.Request);
                ActivityLog.Write(refused);

                if (page != null)
                    page.TempData["Err"] = post
                        ? "You are not allowed to do this (" + (rule.Action ?? rule.ScreenName) + "). Ask an admin."
                        : "You don't have access to " + rule.ScreenName + ".";
                ctx.Result = new LocalRedirectResult(post ? BackUrl(http) : "/");
                return;
            }

            if (rule.Action == null) { await next(); return; }      // opening a page is not logged

            // a message left over from an earlier request is not this button's result
            string msgBefore = page?.TempData.Peek("Msg") as string;
            string errBefore = page?.TempData.Peek("Err") as string;

            var done = await next();

            var a = ActivityLog.Current(http);
            var e = ActivityLog.For(http, rule.ScreenName, rule.Action);
            string err = page?.TempData.Peek("Err") as string;
            string msg = page?.TempData.Peek("Msg") as string;
            if (err == errBefore) err = null;
            if (msg == msgBefore) msg = null;

            if (done.Exception != null && !done.ExceptionHandled)
            {
                e.Outcome = ActivityLog.Failed;
                e.Message = done.Exception.Message;
            }
            else
            {
                e.Outcome = a.Outcome ?? (err != null ? ActivityLog.Failed : rule.Download ? ActivityLog.Downloaded : ActivityLog.Done);
                e.Message = a.Message ?? err ?? msg;
            }
            e.EmpCode = a.EmpCode ?? EmpCode(http);
            e.Details = a.Notes.Count > 0 ? string.Join("\n", a.Notes) : ActivityLog.Summarize(http.Request);
            e.RecordType = a.RecordType;
            e.RecordId = a.RecordId;
            ActivityLog.Write(e);
        }

        /// <summary>The employee in the address or the form ("code"), if any.</summary>
        private static string EmpCode(HttpContext http)
        {
            string code = http.GetRouteValue("code") as string;
            if (string.IsNullOrWhiteSpace(code) && http.Request.HasFormContentType) code = http.Request.Form["code"].ToString();
            if (string.IsNullOrWhiteSpace(code)) code = http.Request.Query["code"].ToString();
            code = (code ?? "").Trim();
            return code.Length == 0 || code.Length > 30 ? null : code;
        }

        /// <summary>After a refused button: the page it came from.</summary>
        private static string BackUrl(HttpContext http)
        {
            string back = http.Request.HasFormContentType ? http.Request.Form["returnUrl"].ToString() : "";
            if (!string.IsNullOrEmpty(back) && back.StartsWith("/") && !back.StartsWith("//") && !back.StartsWith("/\\")) return back;
            string path = http.Request.Path.Value;
            return string.IsNullOrEmpty(path) || path.StartsWith("/Remarks", StringComparison.OrdinalIgnoreCase) ? "/" : path;
        }
    }

    /// <summary>What every page and every button needs. Keys are from Access; "admin" = admins only, null = every signed-in user.</summary>
    public static class AccessRules
    {
        public const string Admin = "admin";

        public sealed class Rule
        {
            public string ScreenName { get; set; } = "";
            public string ScreenNeed { get; set; }
            public string Need { get; set; }
            /// <summary>What the activity log calls it; null = not logged (opening a page).</summary>
            public string Action { get; set; }
            public bool Download { get; set; }

            public bool Allowed(System.Security.Claims.ClaimsPrincipal user) => Has(user, ScreenNeed) && Has(user, Need);

            /// <summary>"a+b" = needs both.</summary>
            private static bool Has(System.Security.Claims.ClaimsPrincipal user, string need) =>
                need == null || need.Split('+').All(n => n == Admin ? Ui.IsAdmin(user) : Access.Can(user, n));
        }

        private sealed class PageRule
        {
            public string Name;
            public string Screen;                                  // needed to open the page
            public Func<HttpContext, string> ScreenFor;            // when it depends on the request
            public string ViewNeed;                                // also needed to open the page
            public Func<HttpContext, string> ViewNeedFor;          // the same, when it depends on the request
            public string ViewLogged;                              // opening the page itself is logged as a download (Print / PDF)
            public Dictionary<string, (string need, string action)> Posts = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, (string need, string action)> Gets = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        }

        private static PageRule P(string name, string screen) => new PageRule { Name = name, Screen = screen };

        private static PageRule Post(this PageRule r, string handler, string need, string action) { r.Posts[handler] = (need, action); return r; }

        /// <summary>A GET button that downloads something (Excel, .zip, a document); need null = the page's screen.</summary>
        private static PageRule Get(this PageRule r, string handler, string action, string need = null) { r.Gets[handler] = (need, action); return r; }

        private static string PickerScreen(HttpContext http) => http.Request.Query["go"].ToString() switch
        {
            "advances" => "advances",
            "loans" => "loans",
            "monthly" => "monthly",
            "leaves" => "leaves",
            "documents" => "documents",
            "history" => "reports",
            "late" => "late",
            _ => "employees"
        };

        private static string ReportScreen(HttpContext http) => ((http.GetRouteValue("kind") as string) ?? "").ToLowerInvariant() switch
        {
            "profile" => "employees",
            "advances" => "advances",
            "loans" => "loans",
            "monthly" => "monthly",
            _ => Admin
        };

        private static readonly Dictionary<string, PageRule> Pages = new Dictionary<string, PageRule>(StringComparer.OrdinalIgnoreCase)
        {
            ["/Index"] = P("Home", null),
            ["/Error"] = P("Error", null).Post("", null, null),
            // these two write their own log rows (sign-in, wrong password, first admin)
            ["/Login"] = P(ActivityLog.SignInScreen, null).Post("", null, null),
            ["/Setup"] = P(ActivityLog.SignInScreen, null).Post("", null, null),
            ["/Account"] = P("Change my password", null).Post("", null, "Changed own password"),
            ["/Logout"] = P("Sign out", null).Post("", null, "Signed out"),

            ["/Dashboard"] = P("Dashboard", "dashboard"),

            ["/Employees"] = new PageRule { Name = "Employee Master", ScreenFor = PickerScreen }
                .Get("Export", "Downloaded Employee Master Excel", "employees"),
            ["/Employee"] = P("Employee Master", "employees")
                .Post("Edit", "employees.edit", "Edited employee details"),
            // the 360 report shows loan and advance figures, so it also needs both ledgers
            ["/Report"] = new PageRule
            {
                Name = "Print / PDF", ScreenFor = ReportScreen, ViewLogged = "Opened Print / PDF report",
                ViewNeedFor = http => ReportScreen(http) == "employees" ? "advances+loans" : null
            },

            ["/Remarks"] = P("Remarks", null)
                .Post("Add", "remarks.add", ActivityLog.AddedRemark)
                .Post("Delete", "remarks.delete", "Deleted remark"),

            ["/Leaves"] = P("Village Visit / Leaves", "leaves")
                .Post("Add", "visits.edit", "Added village visit")
                .Post("Return", "visits.edit", "Saved return date")
                .Post("Delete", "visits.delete", "Deleted village visit")
                .Post("Upload", "visits.import", "Checked village visits CSV")
                .Post("Import", "visits.import", "Imported village visits CSV")
                .Post("Replace", Admin, "Replaced all village visits from CSV")
                .Get("Backup", "Downloaded village visits backup", Admin),
            ["/LeaveMarks"] = P("Village Visit / Leaves", "leaves")
                .Post("Set", "leavemarks.edit", "Marked leave")
                .Post("Remove", "leavemarks.edit", "Removed leave date")
                .Post("Add", "leavemarks.edit", "Added leave date"),

            ["/Documents"] = P("Document Manager", "documents")
                .Post("Upload", "documents.upload", "Uploaded document")
                .Post("Delete", "documents.delete", "Deleted document")
                .Get("Download", "Opened / downloaded document"),

            ["/Advances"] = P("Advance Ledger", "advances")
                .Post("Tick", "advances.edit", "Ticked advance as taken")
                .Post("Untick", "advances.edit", "Removed advance tick")
                .Post("Date", "advances.edit", "Changed advance taken date")
                .Post("Add", "advances.edit", "Added advance")
                .Post("Limit", "advances.limit", "Changed monthly limit")
                .Get("Excel", "Downloaded Advance Ledger Excel"),
            ["/Loans"] = P("Loan Ledger", "loans")
                .Get("Excel", "Downloaded Loan Ledger Excel"),

            ["/Attendance"] = P("Attendance & Punches", "attendance")
                .Post("ImportUpload", "attendance.import", "Imported punches (upload)")
                .Post("ImportFolder", "attendance.import", "Imported punches (office PC folder)")
                .Post("ImportDbf", "attendance.dbf", "Imported employee master (.dbf)")
                .Post("Reprocess", "attendance.import", "Processed punches again")
                .Post("AutoCorrect", "attendance.autofill", "Auto-Fill OUTs")
                .Post("ImportFolderPath", Admin, "Changed import folder")
                .Post("Clear", Admin, "Cleared all punches")
                .Post("ExportFolder", Admin, "Saved final .ddd files on the PC")
                .Post("NightFormat", Admin, "Changed the .ddd format for overtime after midnight")
                .Get("ExportZip", "Downloaded final .ddd zip")
                .Get("Audit", "Downloaded Auto-Fill audit CSV"),
            ["/AttendanceEdit"] = new PageRule { Name = "Attendance & Punches", Screen = "attendance", ViewNeed = "attendance.edit" }
                .Post("", "attendance.edit", "Edited punches"),
            ["/AttendanceSettings"] = P("Attendance Settings", Admin)
                .Post("Add", Admin, "Added attendance rule")
                .Post("Remove", Admin, "Removed attendance rule")
                .Post("Swap", Admin, "Moved punches to another date"),

            ["/Monthly"] = P("Monthly summary", "monthly")
                .Post("WeekOff", "monthly.settings", "Changed week off")
                .Post("Rounding", "monthly.settings", "Changed OT rounding")
                .Get("Excel", "Downloaded monthly summary Excel"),
            ["/Reports"] = P("Late / Absent / History", "reports")
                .Post("MonData", Admin, "Changed MONDATA path")
                .Get("ExportDaily", "Downloaded late / absent Excel")
                .Get("ExportHistory", "Downloaded history Excel"),

            ["/Late"] = P("Late coming", "late")
                .Post("Add", "late.add", ActivityLog.AddedLate)
                .Post("Delete", "late.delete", "Deleted late entry")
                .Get("Excel", "Downloaded late coming Excel"),

            ["/Data"] = P("Data & Imports", Admin)
                .Post("Scan", Admin, "Checked DBFS folder")
                .Post("Sync", Admin, "Synced DBFS folder")
                .Post("SingleDbf", Admin, "Imported single .DBF")
                .Post("PhonesUpload", Admin, "Checked phones file")
                .Post("PhonesApply", Admin, "Imported phone numbers")
                .Post("Limits", Admin, "Imported advance limits CSV"),
            ["/Users"] = P("Web users", Admin)
                .Post("Add", Admin, "Added web user")
                .Post("Access", Admin, "Changed user access")
                .Post("Reset", Admin, "Set a user's password")
                .Post("Delete", Admin, "Deleted web user"),
            ["/Activity"] = P("Activity log", Admin)
                .Get("Excel", "Downloaded activity log Excel"),
        };

        /// <summary>"/Users" → "Web users", for the activity log.</summary>
        public static string NameOf(string path) =>
            Pages.TryGetValue((path ?? "").TrimEnd('/'), out var p) ? p.Name : path;

        public static Rule For(string pagePath, string handler, bool post, HttpContext http)
        {
            handler ??= "";
            if (!Pages.TryGetValue(pagePath ?? "", out var p))
                return new Rule { ScreenName = pagePath ?? "?", ScreenNeed = Admin, Action = post ? (pagePath + " " + handler).Trim() : null };

            string screen = p.ScreenFor != null ? p.ScreenFor(http) : p.Screen;
            string name = p.Name;
            // the employee picker and the printable reports belong to the screen they were opened for
            if (p.ScreenFor != null && screen != Admin) name = p.ViewLogged != null ? p.Name + " · " + Access.Label(screen) : Access.Label(screen);

            var rule = new Rule { ScreenName = name, ScreenNeed = screen };
            if (post)
            {
                // a button that is not listed: admins only
                if (p.Posts.TryGetValue(handler, out var b)) { rule.Need = b.need; rule.Action = b.action; }
                else { rule.Need = Admin; rule.Action = handler.Length == 0 ? "Saved" : handler; }
            }
            else
            {
                rule.Need = p.ViewNeedFor != null ? p.ViewNeedFor(http) : p.ViewNeed;
                if (handler.Length > 0)
                {
                    // a GET button (download); one that is not listed: admins only
                    if (p.Gets.TryGetValue(handler, out var g)) { if (g.need != null) rule.ScreenNeed = g.need; rule.Action = g.action; }
                    else { rule.ScreenNeed = Admin; rule.Action = "Downloaded (" + handler + ")"; }
                    rule.Download = true;
                }
                else if (p.ViewLogged != null) { rule.Action = p.ViewLogged; rule.Download = true; }
            }
            return rule;
        }
    }
}
