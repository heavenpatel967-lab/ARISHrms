using System.Globalization;
using ARISHrms.Models;
using ARISHrms.Services;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ARISHrms.Web.Pages
{
    /// <summary>Monthly attendance summary - one employee, one month (read only, like the desktop window).</summary>
    public class MonthlyModel : PageModel
    {
        public static readonly string[] WeekOffChoices = { "None", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" };
        public static readonly string[] RoundingChoices = { "Exact minutes", "Round down to 15 min", "Round down to 30 min", "Full hour (±10 min)" };

        public Employee Emp { get; private set; }
        public DateTime Month { get; private set; }
        public DateTime? DataFrom { get; private set; }
        public DateTime? DataTo { get; private set; }
        public string WeekOffSource { get; private set; } = "";
        public string WeekOffName { get; private set; } = "None";
        public OtRounding Rounding { get; private set; }
        public MonthlyAttendanceSummary Summary { get; private set; }
        public string Error { get; private set; }

        public string MonthParam(DateTime m) => m.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        public string MonthUrl(DateTime m) => $"/Monthly/{Uri.EscapeDataString(Emp.EmpCode)}?month={MonthParam(m)}";

        /// <summary>Employees from Employee Master plus codes that only appear in imported punches.</summary>
        public static Employee Find(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return null;
            string key = EmployeeLookup.Key(code);
            return MonthlyAttendanceData.Employees().FirstOrDefault(e => EmployeeLookup.Key(e.EmpCode) == key);
        }

        public IActionResult OnGet(string code, string month)
        {
            if (string.IsNullOrWhiteSpace(code)) return LocalRedirect("/Employees?go=monthly");
            Emp = Find(code);
            if (Emp == null) { TempData["Err"] = "Employee not found."; return LocalRedirect("/Employees?go=monthly"); }

            Build(Emp, month);
            return Page();
        }

        /// <summary>Fills Month, week off, rounding and Summary for the employee (also used by the printable report).</summary>
        public void Build(Employee emp, string month)
        {
            Emp = emp;
            try { (DataFrom, DataTo) = MonthlyAttendanceData.DataRange(); } catch (Exception ex) { Error = "Could not read attendance data: " + ex.Message; }

            if (DateTime.TryParseExact(month ?? "", "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var m))
                Month = new DateTime(m.Year, m.Month, 1);
            else
            {
                DateTime? latest = null;
                try { latest = MonthlyAttendanceData.LatestMonth(Emp.EmpCode); } catch { }
                var x = latest ?? DataTo ?? DateTime.Today;
                Month = new DateTime(x.Year, x.Month, 1);
            }

            var wo = MonthlyAttendanceData.GetWeekOff(Emp.EmpCode, out string source);
            WeekOffSource = source;
            WeekOffName = wo.HasValue ? wo.Value.ToString() : "None";
            Rounding = MonthlyAttendanceData.GetRounding();

            try
            {
                var rows = MonthlyAttendanceData.Load(Emp.EmpCode, Month);
                var shift = ShiftTimes.For(MonthlyAttendanceData.ShiftOf(Emp.EmpCode));
                List<AbsenceMark> marks;
                try { marks = AbsenceStore.ForEmployee(Emp.EmpCode); } catch { marks = new List<AbsenceMark>(); }
                Summary = MonthlyAttendance.Build(Month, rows, shift, wo, DataFrom, DataTo, DateTime.Today, marks, Rounding);
            }
            catch (Exception ex)
            {
                Summary = null;
                Error = "Could not build the summary: " + ex.Message;
            }
        }

        public IActionResult OnPostWeekOff(string code, string month, string weekOff)
        {
            var e = Find(code);
            if (e == null) return LocalRedirect("/Employees?go=monthly");
            DayOfWeek? day = string.IsNullOrEmpty(weekOff) || weekOff == "None" ? null : MonthlyAttendanceData.ParseDay(weekOff);
            string old = ActivityLog.Safe(() => MonthlyAttendanceData.GetWeekOff(e.EmpCode, out _)?.ToString() ?? "None");
            ActivityLog.Note(HttpContext, $"Week off: {old} → {(day.HasValue ? day.Value.ToString() : "None")}");
            MonthlyAttendanceData.SaveWeekOff(e.EmpCode, day);
            TempData["Msg"] = "Week off saved.";
            return LocalRedirect($"/Monthly/{Uri.EscapeDataString(e.EmpCode)}?month={Uri.EscapeDataString(month ?? "")}");
        }

        public IActionResult OnPostRounding(string code, string month, int rounding)
        {
            if (rounding >= 0 && rounding <= 3)
            {
                string old = ActivityLog.Safe(() => RoundingChoices[(int)MonthlyAttendanceData.GetRounding()]);
                ActivityLog.Note(HttpContext, $"OT rounding (for everyone): {old} → {RoundingChoices[rounding]}");
                MonthlyAttendanceData.SaveRounding((OtRounding)rounding);
            }
            TempData["Msg"] = "Overtime rounding saved (for everyone).";
            return LocalRedirect($"/Monthly/{Uri.EscapeDataString(code ?? "")}?month={Uri.EscapeDataString(month ?? "")}");
        }

        public IActionResult OnGetExcel(string code, string month)
        {
            Emp = Find(code);
            if (Emp == null) return NotFound();
            Build(Emp, month);
            if (Summary == null) { TempData["Err"] = Error; return LocalRedirect(MonthUrl(Month)); }

            var s = Summary;
            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("Monthly Attendance");
            ws.Cell(1, 1).Value = $"Monthly Attendance - {Emp.DisplayName} - {s.Month.ToString("MMMM yyyy", CultureInfo.InvariantCulture)}";
            ws.Cell(1, 1).Style.Font.SetBold();
            ws.Cell(2, 1).Value = s.RuleText;

            int r = 4;
            void Line(string label, string value) { ws.Cell(r, 1).Value = label; ws.Cell(r, 2).Value = value; ws.Cell(r, 1).Style.Font.SetBold(); r++; }
            Line("Present days", $"{s.Present}" + (s.WorkedOnWeekOff > 0 ? $" (incl. {s.WorkedOnWeekOff} on week off)" : ""));
            Line("Week offs", $"{s.WeekOffs}");
            Line("Absent days", $"{s.Absent} (informed {s.AbsentInformed}, without informing {s.AbsentUninformed})");
            Line("Overtime", $"{MonthlyAttendance.Hm(s.OtMinutes)} h on {s.OtDays} day(s)");
            Line("Worked hours", $"{MonthlyAttendance.Hm(s.WorkedMinutes)} h");
            Line("Late", $"{s.LateDays} day(s), {s.LateMinutes} min");
            Line("Early out", $"{s.EarlyOutDays} day(s)");
            Line("Missing punch", $"{s.MissingPunchDays} day(s)");
            Line("Days counted", $"{s.CountedDays}" + (s.NotImportedDays > 0 ? $" ({s.NotImportedDays} day(s) with no imported punches)" : ""));

            r++;
            string[] headers = { "Date", "Status", "In", "L-Out", "L-In", "Out", "Extra", "Worked", "Late (min)", "Early out (min)", "OT", "Note" };
            for (int c = 0; c < headers.Length; c++) ws.Cell(r, c + 1).Value = headers[c];
            ws.Range(r, 1, r, headers.Length).Style.Font.SetBold();
            r++;
            foreach (var d in s.Days)
            {
                ws.Cell(r, 1).Value = d.DateDisplay;
                ws.Cell(r, 2).Value = d.Status;
                ws.Cell(r, 3).Value = d.In;
                ws.Cell(r, 4).Value = d.LOut;
                ws.Cell(r, 5).Value = d.LIn;
                ws.Cell(r, 6).Value = d.Out;
                ws.Cell(r, 7).Value = d.Extra;
                ws.Cell(r, 8).Value = d.WorkedDisplay;
                if (d.LateMinutes > 0) ws.Cell(r, 9).Value = d.LateMinutes;
                if (d.EarlyOutMinutes > 0) ws.Cell(r, 10).Value = d.EarlyOutMinutes;
                ws.Cell(r, 11).Value = d.OtDisplay;
                ws.Cell(r, 12).Value = d.Note;
                if (d.Status == "Absent") ws.Range(r, 1, r, headers.Length).Style.Fill.BackgroundColor = XLColor.FromHtml("#FEF2F2");
                else if (d.Status == "Week off") ws.Range(r, 1, r, headers.Length).Style.Fill.BackgroundColor = XLColor.FromHtml("#F5F3FF");
                r++;
            }
            ws.Columns().AdjustToContents();
            return File(AdvanceData.Save(wb), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"Attendance_{EmployeeLookup.Key(Emp.EmpCode)}_{s.Month.ToString("yyyy-MM", CultureInfo.InvariantCulture)}.xlsx");
        }
    }
}
