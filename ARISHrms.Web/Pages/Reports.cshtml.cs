using System.Globalization;
using ARISHrms.Models;
using ARISHrms.Services;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ARISHrms.Web.Pages
{
    /// <summary>Late / Absent / History reports from EasyPay's MONDATA.DBF - same as the desktop Reports screen.</summary>
    public class ReportsModel : PageModel
    {
        [BindProperty(SupportsGet = true)] public string Tab { get; set; } = "daily";
        [BindProperty(SupportsGet = true)] public string Date { get; set; }
        [BindProperty(SupportsGet = true)] public string Q { get; set; }
        [BindProperty(SupportsGet = true)] public string Code { get; set; }
        [BindProperty(SupportsGet = true)] public string From { get; set; }
        [BindProperty(SupportsGet = true)] public string To { get; set; }

        public string MonDataPath { get; private set; }
        public bool Ran { get; private set; }
        public string Info { get; private set; } = "";
        public List<DailyReportRow> Late { get; private set; } = new List<DailyReportRow>();
        public List<DailyReportRow> Absent { get; private set; } = new List<DailyReportRow>();
        public Employee HistoryEmp { get; private set; }
        public List<HistoryRow> History { get; private set; } = new List<HistoryRow>();
        public TrackRecordView LeaveView { get; private set; }

        public DateTime DayValue => AppData.ParseDate(Date) ?? DateTime.Today;
        public DateTime FromValue => AppData.ParseDate(From) ?? new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        public DateTime ToValue => AppData.ParseDate(To) ?? DateTime.Today;

        public void OnGet()
        {
            MonDataPath = DbfSource.GetMonDataPath();
            if (Tab == "history") RunHistory(); else { Tab = "daily"; RunDaily(); }
        }

        private bool HaveMonData()
        {
            MonDataPath ??= DbfSource.GetMonDataPath();
            if (string.IsNullOrWhiteSpace(MonDataPath) || !System.IO.File.Exists(MonDataPath))
            {
                Info = "MONDATA.DBF not found yet. Pick your DBFS folder (Data & Imports → Sync DBFS Folder), or an admin can set the path below.";
                return false;
            }
            return true;
        }

        // ---------------- daily ----------------

        private void RunDaily()
        {
            if (string.IsNullOrEmpty(Date) || !HaveMonData()) return;
            var day = DayValue;
            try
            {
                var byKey = EmployeeLookup.LoadByKey();
                var (late, absent) = AttendanceReportService.BuildDaily(MonDataPath, day);
                Ran = true;

                DailyReportRow ToRow(DayRecord r, string status, string punch)
                {
                    byKey.TryGetValue(EmployeeLookup.Key(r.EmpCode), out var emp);
                    return new DailyReportRow
                    {
                        EmployeeCode = r.EmpCode,
                        CardNumber = string.IsNullOrWhiteSpace(emp?.CardNo) ? r.EmpCode : emp.CardNo,
                        EmployeeName = emp?.FullName is string n && n.Length > 0 ? n : "Unknown / Not Synced",
                        Department = emp?.DepartmentName ?? "",
                        PunchTimeStr = punch,
                        PunchValue = r.InTime,
                        Status = status
                    };
                }

                string s = (Q ?? "").Trim().ToLowerInvariant();
                bool Match(DailyReportRow x) => s.Length == 0 ||
                    x.CardNumber.ToLowerInvariant().Contains(s) || x.EmployeeCode.ToLowerInvariant().Contains(s) || x.EmployeeName.ToLowerInvariant().Contains(s);

                Late = late.Select(r => ToRow(r, "Late", r.InTime.ToString("0.00", CultureInfo.InvariantCulture))).Where(Match).OrderByDescending(x => x.PunchValue).ToList();
                Absent = absent.Select(r => ToRow(r, "Absent", "-")).Where(Match).OrderBy(x => x.CardNumber, StringComparer.Ordinal).ToList();

                if (late.Count == 0 && absent.Count == 0 && AttendanceReportService.Read(MonDataPath, (emp, d) => d.Date == day.Date).Count == 0)
                    Info = $"No attendance data found for {day.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture)}.";
                else
                    Info = $"Late: {Late.Count}    Absent: {Absent.Count}";
            }
            catch (Exception ex) { Info = "Could not read MONDATA: " + ex.Message; }
        }

        public IActionResult OnGetExportDaily(string kind)
        {
            MonDataPath = DbfSource.GetMonDataPath();
            Date ??= AppData.Iso(DateTime.Today);
            RunDaily();
            bool late = kind == "late";
            var list = late ? Late : Absent;
            if (list.Count == 0) { TempData["Err"] = "Nothing to export."; return LocalRedirect(DailyUrl()); }

            using var wb = new XLWorkbook();
            string name = late ? "LatePunching" : "Absentees";
            var ws = wb.Worksheets.Add(name);
            string[] heads = late
                ? new[] { "Card No", "Emp Code", "Name", "Department", "Punch Time" }
                : new[] { "Card No", "Emp Code", "Name", "Department", "Status" };
            for (int i = 0; i < heads.Length; i++) { ws.Cell(1, i + 1).Value = heads[i]; ws.Cell(1, i + 1).Style.Font.SetBold(); }
            int r = 2;
            foreach (var x in list)
            {
                ws.Cell(r, 1).Value = x.CardNumber;
                ws.Cell(r, 2).Value = x.EmployeeCode;
                ws.Cell(r, 3).Value = x.EmployeeName;
                ws.Cell(r, 4).Value = x.Department;
                ws.Cell(r, 5).Value = late ? x.PunchTimeStr : x.Status;
                r++;
            }
            ws.Columns().AdjustToContents();
            return File(AdvanceData.Save(wb), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"{name}_{DayValue.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture)}.xlsx");
        }

        public string DailyUrl(string handler = null, string kind = null)
        {
            var parts = new List<string> { "tab=daily", "date=" + AppData.Iso(DayValue) };
            if (!string.IsNullOrWhiteSpace(Q)) parts.Add("q=" + Uri.EscapeDataString(Q));
            if (handler != null) parts.Add("handler=" + handler);
            if (kind != null) parts.Add("kind=" + kind);
            return "/Reports?" + string.Join("&", parts);
        }

        // ---------------- history ----------------

        private void RunHistory()
        {
            if (string.IsNullOrWhiteSpace(Code)) return;
            HistoryEmp = AppData.FindEmployee(Code);
            if (HistoryEmp == null) { Info = "Employee not found."; return; }
            if (!HaveMonData()) return;

            try
            {
                History = AttendanceReportService.BuildHistory(MonDataPath, HistoryEmp.EmpCode, FromValue, ToValue);
                List<AbsenceMark> marks;
                try { marks = AbsenceStore.ForEmployee(HistoryEmp.EmpCode); }
                catch (Exception ex) { marks = new List<AbsenceMark>(); Info = "Could not read leave types: " + ex.Message; }
                AbsenceLogic.Apply(History, marks);
                Ran = true;

                LeaveView = new TrackRecordView { EmpCode = HistoryEmp.EmpCode, Data = new TrackRecordData { Leaves = AppData.LeaveSummary(HistoryEmp.EmpCode) } };

                if (History.Count == 0) Info = "No attendance data found for this employee in this date range.";
                else
                {
                    int absent = History.Count(r => r.IsAbsent);
                    int without = History.Count(r => r.IsAbsent && r.Uninformed);
                    Info = $"Present {History.Count(r => r.Status == "Present")}   Late {History.Count(r => r.Status == "Late")}   " +
                           $"Absent {absent}  (informed {absent - without}, without informing {without})   Week Off {History.Count(r => r.Status == "Week Off")}";
                }
            }
            catch (Exception ex) { Info = "Could not read MONDATA: " + ex.Message; }
        }

        public string HistoryUrl(string handler = null)
        {
            var parts = new List<string> { "tab=history", "from=" + AppData.Iso(FromValue), "to=" + AppData.Iso(ToValue) };
            if (!string.IsNullOrWhiteSpace(Code)) parts.Add("code=" + Uri.EscapeDataString(Code));
            if (handler != null) parts.Add("handler=" + handler);
            return "/Reports?" + string.Join("&", parts);
        }

        public IActionResult OnGetExportHistory()
        {
            MonDataPath = DbfSource.GetMonDataPath();
            RunHistory();
            if (History.Count == 0) { TempData["Err"] = "Nothing to export."; return LocalRedirect(HistoryUrl()); }

            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("History Report");
            string[] heads = { "Date", "In Time", "Out Time", "Status", "Leave Type", "Note" };
            for (int i = 0; i < heads.Length; i++) { ws.Cell(1, i + 1).Value = heads[i]; ws.Cell(1, i + 1).Style.Font.SetBold(); }
            int r = 2;
            foreach (var x in History)
            {
                ws.Cell(r, 1).Value = x.DateStr;
                ws.Cell(r, 2).Value = x.InTime;
                ws.Cell(r, 3).Value = x.OutTime;
                ws.Cell(r, 4).Value = x.Status;
                ws.Cell(r, 5).Value = x.LeaveType;
                ws.Cell(r, 6).Value = x.LeaveNote;
                if (x.Uninformed) ws.Cell(r, 5).Style.Font.FontColor = XLColor.Red;
                r++;
            }
            ws.Columns().AdjustToContents();
            return File(AdvanceData.Save(wb), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"History_{HistoryEmp.EmpCode}_{FromValue.ToString("ddMMM", CultureInfo.InvariantCulture)}_to_{ToValue.ToString("ddMMM", CultureInfo.InvariantCulture)}.xlsx");
        }

        // ---------------- MONDATA location (admin) ----------------

        public IActionResult OnPostMonData(string path)
        {
            if (!Ui.IsAdmin(User)) { TempData["Err"] = "Only an admin can change the MONDATA path."; return LocalRedirect("/Reports"); }
            path = (path ?? "").Trim().Trim('"');
            if (!path.EndsWith(".dbf", StringComparison.OrdinalIgnoreCase) || !System.IO.File.Exists(path))
                TempData["Err"] = "That file does not exist on the office PC (it must be the MONDATA .dbf file).";
            else
            {
                ActivityLog.Note(HttpContext, $"MONDATA path: {ActivityLog.Safe(() => DbfSource.GetMonDataPath() ?? "(not found)")} → {path}");
                DbfSource.SaveMonDataPath(path);
                TempData["Msg"] = "MONDATA path saved.";
            }
            return LocalRedirect("/Reports");
        }
    }
}
