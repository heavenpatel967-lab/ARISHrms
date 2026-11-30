using System.Globalization;
using ARISHrms.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ARISHrms.Web.Pages
{
    /// <summary>Attendance "Settings": always auto-fill, early lunch, week-off date swap. Admins only (Program.cs).</summary>
    public class AttendanceSettingsModel : PageModel
    {
        public List<string> AutoFill { get; private set; } = new List<string>();
        public List<string> EarlyLunch { get; private set; } = new List<string>();

        public void OnGet()
        {
            AutoFill = AttendanceTools.Rules("AutoFillAll");
            EarlyLunch = AttendanceTools.Rules("ShiftEarlyLunch");
        }

        private static string RuleType(string kind) => kind == "early" ? "ShiftEarlyLunch" : kind == "auto" ? "AutoFillAll" : null;

        public IActionResult OnPostAdd(string kind, string code)
        {
            string type = RuleType(kind);
            code = (code ?? "").Trim();
            if (type == null || code.Length != 4) TempData["Err"] = "Enter valid 4-digit code.";
            else
            {
                try { AttendanceTools.AddRule(type, code); TempData["Msg"] = $"{code} added."; }
                catch (Exception ex) { TempData["Err"] = ex.Message; }
            }
            return RedirectToPage();
        }

        public IActionResult OnPostRemove(string kind, string code)
        {
            string type = RuleType(kind);
            if (type != null && !string.IsNullOrWhiteSpace(code))
            {
                try { AttendanceTools.RemoveRule(type, code); TempData["Msg"] = $"{code} removed."; }
                catch (Exception ex) { TempData["Err"] = ex.Message; }
            }
            return RedirectToPage();
        }

        public IActionResult OnPostSwap(string from, string to)
        {
            var f = AppData.ParseDate(from);
            var t = AppData.ParseDate(to);
            if (f == null || t == null) { TempData["Err"] = "Please enter both dates."; return RedirectToPage(); }
            if (f == t) { TempData["Err"] = "The two dates are the same."; return RedirectToPage(); }
            try
            {
                int n = AttendanceTools.DateSwap(f.Value, t.Value);
                TempData["Msg"] = $"Successfully moved {n} records to {t.Value.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)}!";
            }
            catch (Exception ex)
            {
                TempData["Err"] = "Nothing was moved: " + ex.Message +
                                  " (an employee may already have punches on the new date).";
            }
            return RedirectToPage();
        }
    }
}
