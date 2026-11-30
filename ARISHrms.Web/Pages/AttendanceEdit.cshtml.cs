using ARISHrms.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ARISHrms.Web.Pages
{
    /// <summary>"Edit Selected" - one set of times applied to every ticked record.</summary>
    public class AttendanceEditModel : PageModel
    {
        public List<DailyAttendance> Rows { get; private set; } = new List<DailyAttendance>();
        public string[] Prefill { get; private set; } = new string[8];
        public string ReturnUrl { get; private set; } = "/Attendance";

        public IActionResult OnGet(List<int> ids, string returnUrl)
        {
            ReturnUrl = Url.IsLocalUrl(returnUrl) ? returnUrl : "/Attendance";
            Rows = AttendanceTools.ByIds(ids ?? new List<int>()).OrderByDescending(r => r.WorkDate).ThenBy(r => r.EmpCode).ToList();
            if (Rows.Count == 0)
            {
                TempData["Err"] = "Please select at least one employee using the checkboxes.";
                return LocalRedirect(ReturnUrl);
            }
            if (Rows.Count == 1)
            {
                var r = Rows[0];
                Prefill = new[] { Ui.Hm(r.PunchIn), Ui.Hm(r.LunchOut), Ui.Hm(r.LunchIn), Ui.Hm(r.PunchOut), Ui.Hm(r.Punch5), Ui.Hm(r.Punch6), Ui.Hm(r.Punch7), Ui.Hm(r.Punch8) };
            }
            return Page();
        }

        public IActionResult OnPost(List<int> ids, string[] t, bool keepBlank, string returnUrl)
        {
            string back = Url.IsLocalUrl(returnUrl) ? returnUrl : "/Attendance";
            var rows = AttendanceTools.ByIds(ids ?? new List<int>());
            if (rows.Count == 0) { TempData["Err"] = "No records selected."; return LocalRedirect(back); }

            // an entry that is typed but not a time would silently clear the punch - refuse it instead
            for (int i = 0; i < 8; i++)
            {
                string v = t != null && i < t.Length ? (t[i] ?? "").Trim() : "";
                if (v.Length > 0 && AttendanceTools.ParseTime(DateTime.Today, v) == null)
                {
                    TempData["Err"] = $"'{v}' is not a time (use HH:mm). Nothing was changed.";
                    return LocalRedirect(back);
                }
            }

            try
            {
                int n = AttendanceTools.BatchEdit(rows, t, keepBlank);
                TempData["Msg"] = $"Successfully updated {n} records.";
            }
            catch (Exception ex) { TempData["Err"] = "Could not save: " + ex.Message; }
            return LocalRedirect(back);
        }
    }
}
