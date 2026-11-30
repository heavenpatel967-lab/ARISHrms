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
                    RemarkStore.Add(e.EmpCode, AppData.ParseDate(date) ?? DateTime.Today, kind == "BAD", t);
                    TempData["Msg"] = "Remark added.";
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
                if (e != null && RemarkStore.ForEmployee(e.EmpCode).Any(r => r.Id == id))
                {
                    RemarkStore.Delete(id);
                    TempData["Msg"] = "Remark deleted.";
                }
                else TempData["Err"] = "Remark not found.";
            }
            catch (Exception ex) { TempData["Err"] = "Could not delete the remark: " + ex.Message; }
            return Back(returnUrl);
        }

        private IActionResult Back(string returnUrl) => LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl : "/");
    }
}
