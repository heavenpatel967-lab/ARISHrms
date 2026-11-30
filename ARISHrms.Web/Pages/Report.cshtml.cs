using ARISHrms.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ARISHrms.Web.Pages
{
    /// <summary>
    /// The same reports as "Print / PDF" on the PC, as a printable page. On a phone: Print / Share -> Save as PDF.
    /// </summary>
    public class ReportModel : PageModel
    {
        public Report Doc { get; private set; }
        public string BackUrl { get; private set; } = "/";

        public IActionResult OnGet(string kind, string code, string month)
        {
            if (string.Equals(kind, "monthly", StringComparison.OrdinalIgnoreCase))
            {
                var me = MonthlyModel.Find(code);
                if (me == null) { TempData["Err"] = "Employee not found."; return LocalRedirect("/Employees?go=monthly"); }
                var m = new MonthlyModel();
                m.Build(me, month);
                BackUrl = m.MonthUrl(m.Month);
                if (m.Summary == null) { TempData["Err"] = m.Error; return LocalRedirect(BackUrl); }
                Doc = MonthlyAttendance.ToReport(m.Summary, me.DisplayName);
                return Page();
            }

            var e = AppData.FindEmployee(code);
            if (e == null) { TempData["Err"] = "Employee not found."; return LocalRedirect("/Employees"); }
            string ec = Uri.EscapeDataString(e.EmpCode);

            switch ((kind ?? "").ToLowerInvariant())
            {
                case "profile": Doc = ProfileData.For(e).ToReport(); BackUrl = "/Employee/" + ec; break;
                case "advances": Doc = AdvanceData.For(e).ToReport(); BackUrl = "/Advances/" + ec; break;
                case "loans": Doc = LoanData.For(e).ToReport(); BackUrl = "/Loans/" + ec; break;
                default: return NotFound();
            }
            return Page();
        }
    }
}
