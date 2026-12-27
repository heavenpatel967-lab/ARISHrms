using System.Globalization;
using ARISHrms.Models;
using ARISHrms.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ARISHrms.Web.Pages
{
    /// <summary>Informed / without-informing leaves, one month at a time - same as "Edit" on the PC.</summary>
    public class LeaveMarksModel : PageModel
    {
        public class DayRow
        {
            public DateTime Date { get; set; }
            public bool Informed { get; set; }
            public bool InAttendance { get; set; }       // absent in MONDATA
            public bool Marked { get; set; }             // has a saved mark
            public string DateDisplay => Date.ToString("dd-MMM-yyyy (ddd)", CultureInfo.InvariantCulture);
            public bool CanRemove => !InAttendance && Marked;
        }

        public Employee Emp { get; private set; }
        public DateTime Month { get; private set; }
        public string Source { get; private set; } = "";
        public List<DayRow> Days { get; private set; } = new List<DayRow>();
        public string MonthText => Month.ToString("MMM-yyyy", CultureInfo.InvariantCulture);
        public string MonthParam(DateTime m) => m.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        public string AddDefault => Month.Year == DateTime.Today.Year && Month.Month == DateTime.Today.Month ? AppData.Iso(DateTime.Today) : AppData.Iso(Month);

        public IActionResult OnGet(string code, string month)
        {
            Emp = AppData.FindEmployee(code);
            if (Emp == null) { TempData["Err"] = "Employee not found."; return LocalRedirect("/Employees"); }

            var absent = AppData.AbsentDays(Emp.EmpCode, out string source);
            Source = absent == null ? "MONDATA.DBF not found - only hand-added dates are listed" : $"Absent days from {source}";

            List<AbsenceMark> marks;
            try { marks = AbsenceStore.ForEmployee(Emp.EmpCode); }
            catch (Exception ex) { TempData["Err"] = "Could not read leaves: " + ex.Message; marks = new List<AbsenceMark>(); }

            // open on the month asked for, otherwise the most recent month that has a leave
            DateTime m;
            if (!DateTime.TryParseExact(month ?? "", "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out m))
            {
                var past = (absent ?? new List<DateTime>()).Concat(marks.Select(x => x.AbsenceDate)).Where(x => x.Date <= DateTime.Today).ToList();
                m = past.Count == 0 ? DateTime.Today : past.Max();
            }
            Month = new DateTime(m.Year, m.Month, 1);
            var next = Month.AddMonths(1);

            var markByDate = marks.GroupBy(x => x.AbsenceDate.Date).ToDictionary(g => g.Key, g => g.OrderBy(x => x.Id).Last());
            var absentSet = new HashSet<DateTime>((absent ?? new List<DateTime>()).Select(x => x.Date));

            var days = new HashSet<DateTime>(absentSet.Where(x => x >= Month && x < next));
            foreach (var x in markByDate.Keys) if (x >= Month && x < next) days.Add(x);

            Days = days.OrderBy(x => x).Select(x => new DayRow
            {
                Date = x,
                InAttendance = absentSet.Contains(x),
                Marked = markByDate.ContainsKey(x),
                Informed = !markByDate.TryGetValue(x, out var mk) || mk.Informed
            }).ToList();
            return Page();
        }

        public IActionResult OnPostSet(string code, string date, bool informed)
        {
            var e = AppData.FindEmployee(code);
            var d = AppData.ParseDate(date);
            if (e == null || d == null) { TempData["Err"] = "Employee or date not found."; return LocalRedirect("/Employees"); }
            string before = MarkText(e, d.Value), after = informed ? "Informed" : "Without informing";
            if (before == after) ActivityLog.Unchanged(HttpContext, $"{Ui.Date(d.Value)} was already marked {after}");
            else ActivityLog.Note(HttpContext, $"{Ui.Date(d.Value)}: {before} → {after}");
            try { AbsenceStore.Set(e.EmpCode, d.Value, informed, ""); }
            catch (Exception ex) { TempData["Err"] = "Could not save: " + ex.Message; }
            return Back(e, d.Value);
        }

        public IActionResult OnPostRemove(string code, string date)
        {
            var e = AppData.FindEmployee(code);
            var d = AppData.ParseDate(date);
            if (e == null || d == null) { TempData["Err"] = "Employee or date not found."; return LocalRedirect("/Employees"); }
            ActivityLog.Note(HttpContext, $"Removed {Ui.Date(d.Value)} (was {MarkText(e, d.Value)})");
            try { AbsenceStore.Delete(e.EmpCode, d.Value); TempData["Msg"] = $"{Ui.Date(d.Value)} removed."; }
            catch (Exception ex) { TempData["Err"] = "Could not remove: " + ex.Message; }
            return Back(e, d.Value);
        }

        public IActionResult OnPostAdd(string code, string date, string kind)
        {
            var e = AppData.FindEmployee(code);
            var d = AppData.ParseDate(date);
            if (e == null) { TempData["Err"] = "Employee not found."; return LocalRedirect("/Employees"); }
            if (d == null) { TempData["Err"] = "Please choose a date."; return LocalRedirect("/LeaveMarks/" + Uri.EscapeDataString(e.EmpCode)); }
            ActivityLog.Note(HttpContext, $"{Ui.Date(d.Value)} added as {(kind != "uninformed" ? "Informed" : "Without informing")} (was {MarkText(e, d.Value)})");
            try { AbsenceStore.Set(e.EmpCode, d.Value, kind != "uninformed", ""); TempData["Msg"] = $"{Ui.Date(d.Value)} added."; }
            catch (Exception ex) { TempData["Err"] = "Could not save: " + ex.Message; }
            return Back(e, d.Value);      // jump to the month of the added date
        }

        /// <summary>The saved mark of that day, for the activity log.</summary>
        private static string MarkText(Employee e, DateTime d)
        {
            try
            {
                var m = AbsenceStore.ForEmployee(e.EmpCode).Where(x => x.AbsenceDate.Date == d.Date).OrderBy(x => x.Id).LastOrDefault();
                return m == null ? "not marked (counts as informed)" : m.Informed ? "Informed" : "Without informing";
            }
            catch { return "?"; }
        }

        private IActionResult Back(Employee e, DateTime d) =>
            LocalRedirect($"/LeaveMarks/{Uri.EscapeDataString(e.EmpCode)}?month={d.ToString("yyyy-MM", CultureInfo.InvariantCulture)}#d{d:yyyyMMdd}");
    }
}
