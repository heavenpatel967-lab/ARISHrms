using System.Globalization;
using System.Text.RegularExpressions;
using ARISHrms.Models;
using ARISHrms.Services;
using ClosedXML.Excel;

namespace ARISHrms.Web
{
    /// <summary>
    /// Loads what each phone screen shows, using the desktop app's own services, so every number is
    /// calculated exactly like on the PC.
    /// </summary>
    public static class AppData
    {
        // the DBF readers keep simple caches that are not made for several requests at once
        private static readonly object DbfLock = new object();

        public static Employee FindEmployee(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return null;
            string key = EmployeeLookup.Key(code);
            return EmployeeLookup.LoadAll().FirstOrDefault(e => EmployeeLookup.Key(e.EmpCode) == key);
        }

        public static bool IsLeft(Employee e) => string.Equals(e?.Status?.Trim(), "N", StringComparison.OrdinalIgnoreCase);

        public static string StatusText(Employee e)
        {
            if (!IsLeft(e)) return "Active";
            return string.IsNullOrWhiteSpace(e.LeavingDisplay) ? "Inactive / Left" : $"Inactive / Left (on {e.LeavingDisplay})";
        }

        public static string OrDash(string s) => string.IsNullOrWhiteSpace(s) ? "-" : s;

        public static MonsumData LoadMonsum(out string error)
        {
            error = null;
            try
            {
                lock (DbfLock)
                {
                    string path = DbfSource.Find("monsum");
                    if (path == null) { error = DbfSource.NotFoundMessage("monsum.DBF"); return null; }
                    return MonsumData.Load(path);
                }
            }
            catch (Exception ex)
            {
                error = "Could not read monsum.DBF: " + ex.Message;
                return null;
            }
        }

        public static MonthlyLeaveSummary LeaveSummary(string code)
        {
            try { lock (DbfLock) return AttendanceAbsences.Summary(code, DateTime.Today); }
            catch (Exception ex) { return new MonthlyLeaveSummary { Source = "could not read leaves: " + ex.Message }; }
        }

        public static List<DateTime> AbsentDays(string code, out string source)
        {
            lock (DbfLock) return AttendanceAbsences.For(code, out source);
        }

        // ---------------- form values ----------------

        public static DateTime? ParseDate(string s) =>
            DateTime.TryParseExact((s ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? d.Date : (DateTime?)null;

        public static string Iso(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        public static string Iso(DateTime? d) => d.HasValue ? Iso(d.Value) : "";

        public static bool TryParseAmount(string s, out double value)
        {
            string raw = (s ?? "").Trim().Replace(",", "").Replace("₹", "").Trim();
            return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>"9825111165/7848328863" -> two call links (and WhatsApp for 10-digit Indian numbers).</summary>
        public static List<PhoneLink> PhoneLinks(string phone)
        {
            var list = new List<PhoneLink>();
            foreach (Match m in Regex.Matches(phone ?? "", @"\+?\d[\d \-]{6,}\d"))
            {
                string digits = new string(m.Value.Where(char.IsDigit).ToArray());
                if (digits.Length < 8) continue;
                string wa = digits.Length == 10 ? "91" + digits
                          : digits.Length == 12 && digits.StartsWith("91") ? digits
                          : null;
                list.Add(new PhoneLink { Display = m.Value.Trim(), Tel = (m.Value.TrimStart().StartsWith("+") ? "+" : "") + digits, WhatsApp = wa });
            }
            return list;
        }
    }

    public class PhoneLink
    {
        public string Display { get; set; } = "";
        public string Tel { get; set; } = "";
        public string WhatsApp { get; set; }
    }

    // =====================================================================================
    //  Track record (remarks, village leave, informed / without-informing leaves, verdict)
    // =====================================================================================

    public class TrackRecordData
    {
        public List<EmployeeRemark> Remarks { get; set; } = new List<EmployeeRemark>();
        public List<VillageVisit> Visits { get; set; } = new List<VillageVisit>();
        public LeaveReliabilityResult Leave { get; set; } = new LeaveReliabilityResult();
        public MonthlyLeaveSummary Leaves { get; set; } = new MonthlyLeaveSummary();
        public TrackRecordVerdict Verdict { get; set; } = new TrackRecordVerdict();
        public string Error { get; set; }

        public static TrackRecordData For(string code)
        {
            var d = new TrackRecordData();
            try
            {
                d.Remarks = RemarkStore.ForEmployee(code);
                d.Visits = VillageVisitStore.ForEmployee(code);
                d.Leave = VillageVisitStore.Reliability(d.Visits, DateTime.Today);
                d.Leaves = AppData.LeaveSummary(code);
                d.Verdict = ARISHrms.Services.TrackRecord.Verdict(d.Remarks, d.Leave, d.Leaves.AsSummary());
            }
            catch (Exception ex)
            {
                d.Error = "Could not load the track record: " + ex.Message;
            }
            return d;
        }
    }

    /// <summary>What the track-record block on a page needs.</summary>
    public class TrackRecordView
    {
        public string EmpCode { get; set; } = "";
        public TrackRecordData Data { get; set; } = new TrackRecordData();
        public string ReturnUrl { get; set; } = "/";
        public bool ShowLeaveMonths { get; set; } = true;
    }

    // =====================================================================================
    //  Advance ledger (same as AdvancesView on the PC)
    // =====================================================================================

    public class AdvanceData
    {
        public Employee Emp { get; set; }
        public double Limit { get; set; }
        public List<AdvanceTakenEntry> Ticks { get; set; } = new List<AdvanceTakenEntry>();
        public AdvanceSummary Summary { get; set; }                      // null when monsum.DBF is not available
        public List<AdvanceLedgerRow> Rows { get; set; } = new List<AdvanceLedgerRow>();
        public List<SummaryDot> TrendDots { get; set; } = new List<SummaryDot>();
        public List<SummaryDot> TakenDots { get; set; } = new List<SummaryDot>();
        public string TakenText { get; set; } = "0 / 6 Months";
        public string TakenSummary { get; set; } = "";
        public string Info { get; set; } = "";

        public static AdvanceData For(Employee e)
        {
            var d = new AdvanceData { Emp = e, Limit = AdvanceLimitStore.Get(e.EmpCode) };

            try { d.Ticks = AdvanceTakenStore.ForEmployee(e.EmpCode); }
            catch (Exception ex) { d.Info = "Could not read advance ticks: " + ex.Message; }

            var monsum = AppData.LoadMonsum(out string err);
            var items = new List<AdvanceItem>();
            if (monsum != null)
            {
                d.Summary = monsum.BuildAdvanceSummary(e.EmpCode, e.CardNo, d.Limit);
                items = d.Summary.Items;
                d.TrendDots = d.Summary.Items.Skip(Math.Max(0, d.Summary.Items.Count - 6))
                    .Select(i => new SummaryDot { Month = $"{i.MonthYear}: ₹ {i.AdvanceAmount:N0}", Color = i.StatusColor })
                    .ToList();
                d.Info = d.Summary.Items.Count == 0
                    ? "No advances in monsum.DBF for this employee."
                    : "Data from monsum.DBF  |  red = above this employee's monthly limit  |  blue = added here";
            }
            else d.Info = err;

            d.Rows = AdvanceLedgerBuilder.Build(items, d.Ticks);
            d.TakenDots = ARISHrms.Services.TrackRecord.AdvanceTakenDots(d.Ticks, DateTime.Today);
            d.TakenText = ARISHrms.Services.TrackRecord.AdvanceTakenText(d.Ticks, DateTime.Today);
            d.TakenSummary = d.Ticks.Count == 0
                ? "No advance ticked yet."
                : $"{d.Ticks.Count} advance(s) ticked - last on {d.Ticks.Max(t => t.TakenDate):dd-MMM-yyyy}";
            return d;
        }

        /// <summary>Stable id of a row across reloads, used to jump back to it after an edit.</summary>
        public static string RowKey(AdvanceLedgerRow r) =>
            r.FromMonsum
                ? "m-" + Regex.Replace(r.MonthYear ?? "", "[^A-Za-z0-9]", "") + "-" + ((long)Math.Round(r.AdvanceAmount ?? 0)).ToString(CultureInfo.InvariantCulture)
                : "t-" + r.TakenId;

        public static string StatusLabel(AdvanceLedgerRow r) =>
            !r.FromMonsum ? "Added here" : r.StatusColor == "#E74C3C" ? "High" : "Safe";

        public byte[] ToExcel()
        {
            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("Advance Report");
            ws.Cell("A1").Value = $"Advance Ledger - {Emp.DisplayName}";
            ws.Cell("A1").Style.Font.SetBold();
            ws.Cell("A3").Value = "Total Advances Taken"; ws.Cell("B3").Value = Summary?.Total ?? 0;
            ws.Cell("A4").Value = "Monthly Limit"; ws.Cell("B4").Value = Limit;

            string[] headers = { "Status", "Month/Year", "Advance Amount", "Taken", "Taken On", "Note" };
            for (int c = 0; c < headers.Length; c++) ws.Cell(6, c + 1).Value = headers[c];
            ws.Range("A6:F6").Style.Font.SetBold();

            int row = 7;
            foreach (var item in Rows)
            {
                bool high = item.StatusColor == "#E74C3C";
                ws.Cell(row, 1).Value = item.FromMonsum ? (high ? "High" : "Safe") : "Added here";
                ws.Cell(row, 2).Value = item.MonthYear;
                if (item.AdvanceAmount.HasValue) ws.Cell(row, 3).Value = item.AdvanceAmount.Value; else ws.Cell(row, 3).Value = "-";
                ws.Cell(row, 4).Value = item.IsTaken ? "Yes" : "";
                ws.Cell(row, 5).Value = item.TakenDate.HasValue ? item.TakenDate.Value.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture) : "";
                ws.Cell(row, 6).Value = item.Note;
                if (high)
                {
                    ws.Cell(row, 1).Style.Font.FontColor = XLColor.Red;
                    ws.Cell(row, 3).Style.Font.FontColor = XLColor.Red;
                }
                row++;
            }
            ws.Columns().AdjustToContents();
            return Save(wb);
        }

        public Report ToReport()
        {
            var tr = TrackRecordData.For(Emp.EmpCode);
            return ReportBuilders.AdvanceLedger(Emp.DisplayName, Summary, Limit, Rows, Ticks, tr.Remarks, tr.Visits, tr.Leave,
                DateTime.Today, tr.Leaves);
        }

        internal static byte[] Save(XLWorkbook wb)
        {
            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return ms.ToArray();
        }
    }

    // =====================================================================================
    //  Loan ledger (same as LoansView on the PC)
    // =====================================================================================

    public class LoanData
    {
        public Employee Emp { get; set; }
        public LoanSummary Summary { get; set; }      // null when monsum.DBF is not available
        public string Info { get; set; } = "";

        public static LoanData For(Employee e)
        {
            var d = new LoanData { Emp = e };
            var monsum = AppData.LoadMonsum(out string err);
            if (monsum == null) { d.Info = err; return d; }

            d.Summary = monsum.BuildLoanSummary(e.EmpCode, e.CardNo);
            d.Info = d.Summary.Ledger.Count == 0
                ? "No loan activity in monsum.DBF for this employee."
                : $"Data from monsum.DBF  |  Total EMI deducted: ₹ {d.Summary.TotalEmiDeducted:N2}";
            return d;
        }

        public byte[] ToExcel()
        {
            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("Loan Ledger");
            ws.Cell("A1").Value = $"Loan Ledger - {Emp.DisplayName}";
            ws.Cell("A1").Style.Font.SetBold();
            var s = Summary ?? new LoanSummary();
            ws.Cell("A3").Value = "Total Loan Given"; ws.Cell("B3").Value = s.TotalApproved;
            ws.Cell("A4").Value = "Recovered So Far"; ws.Cell("B4").Value = s.TotalRecovered;
            ws.Cell("A5").Value = "Outstanding"; ws.Cell("B5").Value = s.Outstanding;
            ws.Cell("A6").Value = "Total EMI Deducted"; ws.Cell("B6").Value = s.TotalEmiDeducted;

            ws.Cell("A8").Value = "Month / Year";
            ws.Cell("B8").Value = "Pending Loan Amount";
            ws.Cell("C8").Value = "EMI Deducted";
            ws.Range("A8:C8").Style.Font.SetBold();

            int row = 9;
            foreach (var item in s.Ledger)
            {
                ws.Cell(row, 1).Value = item.MonthYear;
                if (item.PendingLoanAmount.HasValue) ws.Cell(row, 2).Value = item.PendingLoanAmount.Value; else ws.Cell(row, 2).Value = "-";
                if (item.EmiDeducted.HasValue) ws.Cell(row, 3).Value = item.EmiDeducted.Value; else ws.Cell(row, 3).Value = "-";
                row++;
            }
            ws.Columns().AdjustToContents();
            return AdvanceData.Save(wb);
        }

        public Report ToReport()
        {
            var tr = TrackRecordData.For(Emp.EmpCode);
            return ReportBuilders.LoanLedger(Emp.DisplayName, Summary, Info, tr.Remarks, tr.Visits, tr.Leave, tr.Leaves);
        }
    }

    // =====================================================================================
    //  360 profile (same as EmployeeProfileWindow on the PC)
    // =====================================================================================

    public class ProfileData
    {
        public Employee Emp { get; set; }
        public SummaryFinancials Financials { get; set; }      // null when monsum.DBF is not available
        public string FinancialNote { get; set; } = "";
        public List<AdvanceTakenEntry> Ticks { get; set; } = new List<AdvanceTakenEntry>();
        public List<SummaryDot> TakenDots { get; set; } = new List<SummaryDot>();
        public string TakenText { get; set; } = "";
        public string LastAdvance { get; set; } = "";
        public TrackRecordData Track { get; set; } = new TrackRecordData();
        public List<LateEntry> Late { get; set; } = new List<LateEntry>();
        public string LateError { get; set; }

        public string DepartmentLine
        {
            get
            {
                string combined = $"{Emp.DepartmentName ?? ""} - {Emp.Designation ?? ""}".Trim(' ', '-');
                return AppData.OrDash(combined);
            }
        }

        public static ProfileData For(Employee e)
        {
            var d = new ProfileData { Emp = e };

            var monsum = AppData.LoadMonsum(out string err);
            if (monsum == null) d.FinancialNote = "Loan and advance figures: " + err;
            else
            {
                try { d.Financials = monsum.BuildSummary(e.EmpCode, AdvanceLimitStore.Get(e.EmpCode)); }
                catch (Exception ex) { d.FinancialNote = "Could not read monsum.DBF: " + ex.Message; }
            }

            try
            {
                d.Ticks = AdvanceTakenStore.ForEmployee(e.EmpCode);
                d.TakenDots = ARISHrms.Services.TrackRecord.AdvanceTakenDots(d.Ticks, DateTime.Today);
                d.TakenText = ARISHrms.Services.TrackRecord.AdvanceTakenText(d.Ticks, DateTime.Today);
                d.LastAdvance = d.Ticks.Count == 0
                    ? "Advance taken: none ticked yet (tick them in the Advance Ledger)"
                    : $"Last advance taken on {d.Ticks.Max(t => t.TakenDate):dd-MMM-yyyy}   ({d.Ticks.Count} recorded in total)";
            }
            catch (Exception ex)
            {
                d.TakenText = "Data Error";
                d.LastAdvance = "Could not read advance ticks: " + ex.Message;
            }

            d.Track = TrackRecordData.For(e.EmpCode);
            try { d.Late = LateEntryStore.ForEmployee(e.EmpCode); }
            catch (Exception ex) { d.LateError = "Could not read the late entries: " + ex.Message; }
            return d;
        }

        public Report ToReport()
        {
            var header = new EmployeeHeader
            {
                Name = AppData.OrDash(Emp.FullName),
                Codes = $"{Emp.EmpCode} / {AppData.OrDash(Emp.CardNo)}",
                Department = DepartmentLine,
                Phone = AppData.OrDash(Emp.Phone),
                Aadhar = AppData.OrDash(Emp.AadharNo),
                Village = AppData.OrDash(Emp.NativeVillage),
                Status = AppData.StatusText(Emp)
            };
            return ReportBuilders.EmployeeSummary(header, Financials, FinancialNote, Ticks, Track.Remarks, Track.Visits,
                Track.Leave, DateTime.Today, Track.Leaves, Late);
        }
    }
}
