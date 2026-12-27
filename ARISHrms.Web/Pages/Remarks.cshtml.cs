using ARISHrms.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ARISHrms.Web.Pages
{
    /// <summary>Add / delete good and bad remarks (posted from the track-record block on any page).</summary>
    public class RemarksModel : PageModel
    {
        public IActionResult OnGet() => LocalRedirect("/");

        public IActionResult OnPostAdd(string code, string date, string kind, string text, string returnUrl)
        {
            var e = AppData.FindEmployee(code);
            if (e == null) TempData["Err"] = "Employee not found.";
            else if (string.IsNullOrWhiteSpace(text)) TempData["Err"] = "Please write the remark first.";
            else
            {
                try
                {
                    string t = text.Trim();
                    if (t.Length > 500) t = t.Substring(0, 500);
                    var day = AppData.ParseDate(date) ?? DateTime.Today;
                    int id = RemarkStore.Add(e.EmpCode, day, kind == "BAD", t);
                    TempData["Msg"] = "Remark added.";
                    // the remark then shows who added it (admins)
                    ActivityLog.Record(HttpContext, "remark", id);
                    ActivityLog.Note(HttpContext, $"{(kind == "BAD" ? "BAD" : "GOOD")} remark dated {Ui.Date(day)}: {t}");
                }
                catch (Exception ex) { TempData["Err"] = "Could not save the remark: " + ex.Message; }
            }
            return Back(returnUrl);
        }

        public IActionResult OnPostDelete(string code, int id, string returnUrl)
        {
            var e = AppData.FindEmployee(code);
            try
            {
                // only a remark that belongs to this employee
                var r = e == null ? null : RemarkStore.ForEmployee(e.EmpCode).FirstOrDefault(x => x.Id == id);
                if (r != null)
                {
                    RemarkStore.Delete(id);
                    TempData["Msg"] = "Remark deleted.";
                    ActivityLog.Record(HttpContext, "remark", id);
                    ActivityLog.Note(HttpContext, $"{r.KindLabel} remark dated {r.DateDisplay}: {r.Text}");
                    if (ActivityLog.RemarkAuthors(new[] { id }).TryGetValue(id, out var a))
                        ActivityLog.Note(HttpContext, $"It was added by {a.UserName} on {a.AtDisplay}");
                }
                else TempData["Err"] = "Remark not found.";
            }
            catch (Exception ex) { TempData["Err"] = "Could not delete the remark: " + ex.Message; }
            return Back(returnUrl);
        }

        private IActionResult Back(string returnUrl) => LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl : "/");
    }
}
