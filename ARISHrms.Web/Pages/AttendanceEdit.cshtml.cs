using System.Globalization;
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
            catch (Exception ex) { TempData["Err"] = "Could not save: " + ex.Message; return LocalRedirect(back); }

            // activity log: old → new punches of every record (a problem reading them back never undoes the saved edit)
            try
            {
                var after = AttendanceTools.ByIds(rows.Select(r => r.Id)).ToDictionary(r => r.Id);
                foreach (var r in rows.OrderBy(x => x.WorkDate).ThenBy(x => x.EmpCode))
                    if (after.TryGetValue(r.Id, out var a)) ActivityLog.Note(HttpContext, PunchChanges(r, a));
            }
            catch (Exception ex) { ActivityLog.Note(HttpContext, $"{rows.Count} record(s) saved; could not read them back for this log: {ex.Message}"); }
            var codes = rows.Select(r => r.EmpCode).Distinct().ToList();
            if (codes.Count == 1) ActivityLog.About(HttpContext, codes[0]);
            return LocalRedirect(back);
        }

        private static string PunchChanges(DailyAttendance before, DailyAttendance after)
        {
            string[] labels = { "In", "L-Out", "L-In", "Out", "P5", "P6", "P7", "P8" };
            DateTime?[] b = { before.PunchIn, before.LunchOut, before.LunchIn, before.PunchOut, before.Punch5, before.Punch6, before.Punch7, before.Punch8 };
            DateTime?[] a = { after.PunchIn, after.LunchOut, after.LunchIn, after.PunchOut, after.Punch5, after.Punch6, after.Punch7, after.Punch8 };
            string Show(DateTime? x) => x.HasValue ? Ui.Hm(x, before.WorkDate) : "-";
            var parts = new List<string>();
            for (int i = 0; i < 8; i++)
                if (b[i] != a[i]) parts.Add($"{labels[i]} {Show(b[i])} → {Show(a[i])}");
            string head = $"{before.EmpCode} {before.FullName} · {before.WorkDate.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)}: ";
            return head + (parts.Count == 0 ? "no time changed" : string.Join(", ", parts)) + (before.IsException ? " (was an exception)" : "");
        }
    }
}
