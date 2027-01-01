using System.Globalization;
using ARISHrms.Models;
using ARISHrms.Services;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ARISHrms.Web.Pages
{
    /// <summary>
    /// Late coming, entered by hand: each time an employee came late, the date, the time they came and a remark.
    /// /Late?date=yyyy-MM-dd lists everyone late on one day; /Late/{code} lists one employee's entries.
    /// The 360 profile and the 360 report / PDF show them too: green "Never late", red as soon as there is one.
    /// </summary>
    public class LateModel : PageModel
    {
        private const int MaxText = 300;

        [BindProperty(SupportsGet = true)] public string Date { get; set; }

        /// <summary>The employee view; null = the day view.</summary>
        public Employee Emp { get; private set; }
        public DateTime Day { get; private set; }
        public List<LateEntry> Entries { get; private set; } = new List<LateEntry>();
        public Dictionary<string, Employee> People { get; private set; } = new Dictionary<string, Employee>();
        /// <summary>Active employees, for the name list of the add form.</summary>
        public List<Employee> Active { get; private set; } = new List<Employee>();
        /// <summary>Who added each entry (admins only).</summary>
        public Dictionary<int, ActivityEntry> AddedBy { get; private set; } = new Dictionary<int, ActivityEntry>();

        public string DayUrl(DateTime d) => "/Late?date=" + AppData.Iso(d);
        public string EmpUrl(string code) => "/Late/" + Uri.EscapeDataString(code ?? "");

        public Employee PersonOf(LateEntry x) => People.TryGetValue(EmployeeLookup.Key(x.EmpCode), out var e) ? e : null;

        public IActionResult OnGet(string code)
        {
            Day = AppData.ParseDate(Date) ?? DateTime.Today;
            if (Day > DateTime.Today) Day = DateTime.Today;
            People = EmployeeLookup.LoadByKey();

            if (!string.IsNullOrWhiteSpace(code))
            {
                Emp = AppData.FindEmployee(code);
                if (Emp == null) { TempData["Err"] = "Employee not found."; return LocalRedirect("/Employees?go=late"); }
                Entries = LateEntryStore.ForEmployee(Emp.EmpCode);
            }
            else
            {
                Entries = LateEntryStore.ForDate(Day);
                Active = People.Values.Where(e => !AppData.IsLeft(e)).OrderBy(e => EmployeeLookup.Key(e.EmpCode), StringComparer.Ordinal).ToList();
            }
            if (Ui.IsAdmin(User)) AddedBy = ActivityLog.LateAuthors(Entries.Select(x => x.Id));
            return Page();
        }

        /// <summary>From the day view (emp = code, card no or "2058 - NAME") or from one employee's page (code).</summary>
        public IActionResult OnPostAdd(string code, string emp, string date, string time, string text)
        {
            bool fromEmployee = !string.IsNullOrWhiteSpace(code);
            var e = fromEmployee ? AppData.FindEmployee(code) : Resolve(emp);
            var d = AppData.ParseDate(date);
            IActionResult Back(DateTime? day) => LocalRedirect(fromEmployee && e != null ? EmpUrl(e.EmpCode) : DayUrl(day ?? DateTime.Today));

            if (e == null) { TempData["Err"] = "Employee not found. Type the code or card no, or pick a name from the list."; return Back(d); }
            if (d == null) { TempData["Err"] = "Please choose the date."; return Back(null); }
            if (d.Value > DateTime.Today) { TempData["Err"] = "That date is in the future."; return Back(null); }
            string t = NormalizeTime(time);
            if (t == null) { TempData["Err"] = "Please enter the time the employee came, e.g. 09:05."; return Back(d); }
            string x = (text ?? "").Trim();
            if (x.Length > MaxText) x = x.Substring(0, MaxText);

            ActivityLog.About(HttpContext, e.EmpCode);
            try
            {
                int id = LateEntryStore.Add(e.EmpCode, d.Value, t, x);
                ActivityLog.Record(HttpContext, "late", id);
                ActivityLog.Note(HttpContext, $"Late on {Ui.Date(d.Value)} at {t}" + (x.Length > 0 ? ": " + x : ""));
                TempData["Msg"] = $"Saved: {AppData.OrDash(e.FullName)} late on {Ui.Date(d.Value)} at {t}.";
            }
            catch (Exception ex) { TempData["Err"] = "Could not save: " + ex.Message; }
            return Back(d);
        }

        public IActionResult OnPostDelete(int id, string code)
        {
            bool fromEmployee = !string.IsNullOrWhiteSpace(code);
            var x = LateEntryStore.ById(id);
            if (x == null)
            {
                ActivityLog.Unchanged(HttpContext, "That late entry was already deleted");
                TempData["Msg"] = "That late entry was already deleted.";
                return LocalRedirect(fromEmployee ? EmpUrl(code) : "/Late");
            }
            ActivityLog.About(HttpContext, x.EmpCode);
            ActivityLog.Record(HttpContext, "late", id);
            ActivityLog.Note(HttpContext, $"Late on {x.DateDisplay} at {x.LateTime}" + (string.IsNullOrWhiteSpace(x.Text) ? "" : ": " + x.Text));
            if (ActivityLog.LateAuthors(new[] { id }).TryGetValue(id, out var a))
                ActivityLog.Note(HttpContext, $"It was added by {a.UserName} on {a.AtDisplay}");
            try
            {
                LateEntryStore.Delete(id);
                TempData["Msg"] = "Late entry deleted.";
            }
            catch (Exception ex) { TempData["Err"] = "Could not delete: " + ex.Message; }
            return LocalRedirect(fromEmployee ? EmpUrl(x.EmpCode) : DayUrl(x.LateDate));
        }

        /// <summary>One employee's entries (code), or one day's (date).</summary>
        public IActionResult OnGetExcel(string code)
        {
            People = EmployeeLookup.LoadByKey();
            Employee e = null;
            List<LateEntry> rows;
            string name;
            if (!string.IsNullOrWhiteSpace(code))
            {
                e = AppData.FindEmployee(code);
                if (e == null) return NotFound();
                rows = LateEntryStore.ForEmployee(e.EmpCode);
                name = $"LateComing_{EmployeeLookup.Key(e.EmpCode)}.xlsx";
            }
            else
            {
                Day = AppData.ParseDate(Date) ?? DateTime.Today;
                rows = LateEntryStore.ForDate(Day);
                name = $"LateComing_{Day.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)}.xlsx";
            }
            if (rows.Count == 0) { TempData["Err"] = "Nothing to export."; return LocalRedirect(e != null ? EmpUrl(e.EmpCode) : DayUrl(Day)); }

            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("Late coming");
            string[] heads = { "Date", "Came at", "Emp Code", "Card No", "Name", "Department", "Remark" };
            for (int i = 0; i < heads.Length; i++) { ws.Cell(1, i + 1).Value = heads[i]; ws.Cell(1, i + 1).Style.Font.SetBold(); }
            int r = 2;
            foreach (var x in rows)
            {
                var p = PersonOf(x);
                ws.Cell(r, 1).Value = x.LateDate.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);
                ws.Cell(r, 2).Value = x.LateTime;
                ws.Cell(r, 3).Value = p?.EmpCode ?? x.EmpCode;
                ws.Cell(r, 4).Value = p?.CardNo ?? "";
                ws.Cell(r, 5).Value = p?.FullName ?? "";
                ws.Cell(r, 6).Value = p?.DepartmentName ?? "";
                ws.Cell(r, 7).Value = x.Text;
                r++;
            }
            ws.Columns().AdjustToContents();
            return File(AdvanceData.Save(wb), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name);
        }

        /// <summary>"2058", "2058 - NAME", a card number, or a full name that only one employee has.</summary>
        public static Employee Resolve(string text)
        {
            string t = (text ?? "").Trim();
            if (t.Length == 0) return null;
            int dash = t.IndexOf(" - ", StringComparison.Ordinal);
            string first = dash > 0 ? t.Substring(0, dash).Trim() : t;
            var all = EmployeeLookup.LoadAll();
            string key = EmployeeLookup.Key(first);
            var byCode = all.FirstOrDefault(e => EmployeeLookup.Key(e.EmpCode) == key);
            if (byCode != null) return byCode;
            var byCard = all.Where(e => !string.IsNullOrWhiteSpace(e.CardNo) && EmployeeLookup.Key(e.CardNo) == key).ToList();
            if (byCard.Count == 1) return byCard[0];
            var byName = all.Where(e => string.Equals((e.FullName ?? "").Trim(), t, StringComparison.OrdinalIgnoreCase)).ToList();
            return byName.Count == 1 ? byName[0] : null;
        }

        /// <summary>"9:05", "09:05" or "09:05:00" -> "09:05"; null when it is not a time.</summary>
        public static string NormalizeTime(string s)
        {
            string[] formats = { "H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss", "H.mm", "HH.mm" };
            return DateTime.TryParseExact((s ?? "").Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
                ? t.ToString("HH:mm", CultureInfo.InvariantCulture)
                : null;
        }
    }
}
