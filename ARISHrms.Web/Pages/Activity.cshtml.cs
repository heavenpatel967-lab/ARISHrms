using System.Globalization;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ARISHrms.Web.Pages
{
    /// <summary>Activity log: who changed what and when, refused attempts, downloads and sign-ins. Admins only (Program.cs).</summary>
    public class ActivityModel : PageModel
    {
        private const int PageSize = 50;

        [BindProperty(SupportsGet = true)] public string From { get; set; }
        [BindProperty(SupportsGet = true)] public string To { get; set; }
        [BindProperty(SupportsGet = true)] public string Who { get; set; }
        [BindProperty(SupportsGet = true)] public string Screen { get; set; }
        [BindProperty(SupportsGet = true)] public string Show { get; set; }
        [BindProperty(SupportsGet = true)] public string Q { get; set; }
        [BindProperty(SupportsGet = true)] public int P { get; set; } = 1;

        public List<ActivityEntry> Rows { get; private set; } = new List<ActivityEntry>();
        public int Total { get; private set; }
        public int Pages { get; private set; } = 1;
        public List<string> UserNames { get; private set; } = new List<string>();
        public List<string> ScreenNames { get; private set; } = new List<string>();

        public static readonly (string value, string label)[] ShowChoices =
        {
            ("", "Everything"), ("changes", "Changes only"), ("refused", "Refused attempts"), ("downloads", "Downloads"), ("signins", "Sign-ins")
        };

        private ActivityLog.Filter Filter() => new ActivityLog.Filter
        {
            From = AppData.ParseDate(From).HasValue ? From : null,
            To = AppData.ParseDate(To).HasValue ? To : null,
            User = Who,
            Screen = Screen,
            Show = Show,
            Q = Q
        };

        public void OnGet()
        {
            UserNames = ActivityLog.UserNames();
            ScreenNames = ActivityLog.Screens();
            int total;
            P = Math.Max(1, P);
            Rows = ActivityLog.Search(Filter(), (P - 1) * PageSize, PageSize, out total);
            Total = total;
            Pages = Math.Max(1, (Total + PageSize - 1) / PageSize);
            if (P > Pages) { P = Pages; Rows = ActivityLog.Search(Filter(), (P - 1) * PageSize, PageSize, out total); }
        }

        public IActionResult OnGetExcel()
        {
            var rows = ActivityLog.Search(Filter(), 0, 20000, out int total);
            if (rows.Count == 0) { TempData["Err"] = "Nothing to export."; return LocalRedirect(ListUrl(1)); }

            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("Activity log");
            string[] heads = { "Time", "User", "Screen", "Action", "Emp Code", "Employee", "Result", "Message", "Details", "IP" };
            for (int i = 0; i < heads.Length; i++) { ws.Cell(1, i + 1).Value = heads[i]; ws.Cell(1, i + 1).Style.Font.SetBold(); }
            // an Excel cell holds at most 32,767 characters
            static string Cell(string s) => s == null ? "" : s.Length > 32000 ? s.Substring(0, 32000) + " … (cut, see the Activity log)" : s;
            int r = 2;
            foreach (var e in rows)
            {
                ws.Cell(r, 1).Value = e.AtDisplay;
                ws.Cell(r, 2).Value = Cell(e.UserName);
                ws.Cell(r, 3).Value = Cell(e.Screen);
                ws.Cell(r, 4).Value = Cell(e.Action);
                ws.Cell(r, 5).Value = Cell(e.EmpCode);
                ws.Cell(r, 6).Value = Cell(e.EmpName);
                ws.Cell(r, 7).Value = Cell(e.Outcome);
                ws.Cell(r, 8).Value = Cell(e.Message);
                ws.Cell(r, 9).Value = Cell(e.Details);
                ws.Cell(r, 10).Value = Cell(e.Ip);
                r++;
            }
            if (total > rows.Count)
            {
                ws.Cell(r + 1, 1).Value = $"Only the newest {rows.Count:N0} of {total:N0} entries are in this file. Choose From / To dates to export the older ones.";
                ws.Cell(r + 1, 1).Style.Font.SetBold();
            }
            ws.Columns().AdjustToContents();
            return File(AdvanceData.Save(wb), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"ActivityLog_{DateTime.Now.ToString("dd-MM-yyyy_HHmm", CultureInfo.InvariantCulture)}.xlsx");
        }

        public string ListUrl(int page, string handler = null)
        {
            var parts = new List<string>();
            void Add(string k, string v) { if (!string.IsNullOrWhiteSpace(v)) parts.Add(k + "=" + Uri.EscapeDataString(v)); }
            if (handler != null) parts.Add("handler=" + handler);
            Add("from", From); Add("to", To); Add("who", Who); Add("screen", Screen); Add("show", Show); Add("q", Q);
            if (handler == null && page > 1) parts.Add("p=" + page);
            return "/Activity" + (parts.Count > 0 ? "?" + string.Join("&", parts) : "");
        }

        public static string OutcomeColor(string outcome) => outcome switch
        {
            ActivityLog.Done => "#16A34A",
            ActivityLog.Failed => "#DC2626",
            ActivityLog.Refused => "#D97706",
            ActivityLog.Downloaded => "#2563EB",
            _ => "#64748B"
        };

        /// <summary>Long details (e.g. Auto-Fill: the old punches of every changed record) start folded.</summary>
        public static bool Long(string details) => details != null && (details.Length > 600 || details.Count(c => c == '\n') > 8);
    }
}
