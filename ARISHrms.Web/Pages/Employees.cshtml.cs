using ARISHrms.Models;
using ARISHrms.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ARISHrms.Web.Pages
{
    /// <summary>Employee Master: search, filters, tap to call, department-wise Excel export.</summary>
    public class EmployeesModel : PageModel
    {
        private const int PageSize = 50;

        [BindProperty(SupportsGet = true)] public string Q { get; set; }
        [BindProperty(SupportsGet = true)] public string Dept { get; set; }
        [BindProperty(SupportsGet = true)] public string Desig { get; set; }
        [BindProperty(SupportsGet = true)] public string Cat { get; set; }
        [BindProperty(SupportsGet = true)] public string Status { get; set; }      // "", "active", "inactive"
        [BindProperty(SupportsGet = true)] public string Go { get; set; }          // "", "advances", "loans"
        [BindProperty(SupportsGet = true)] public int P { get; set; } = 1;

        public List<Employee> Shown { get; private set; } = new List<Employee>();
        public int Total { get; private set; }
        public int Pages { get; private set; } = 1;
        public List<string> Depts { get; private set; } = new List<string>();
        public List<string> Desigs { get; private set; } = new List<string>();
        public List<string> Cats { get; private set; } = new List<string>();

        /// <summary>
        /// Employee Master itself. Users who only open this list to pick someone for another screen
        /// (e.g. Loan Ledger) see names and codes, but no phone numbers and no search by phone.
        /// </summary>
        public bool SeesDirectory => Access.Can(User, "employees");

        public string Heading => Go switch
        {
            "advances" => "Pick an employee - Advance Ledger",
            "loans" => "Pick an employee - Loan Ledger",
            "monthly" => "Pick an employee - Monthly summary",
            "leaves" => "Pick an employee - Village Visit / Leaves",
            "documents" => "Pick an employee - Documents",
            "history" => "Pick an employee - Attendance history",
            "late" => "Pick an employee - Late coming",
            _ => "Employee Master"
        };

        public void OnGet()
        {
            var all = EmployeeLookup.LoadAll();
            Depts = Distinct(all.Select(e => e.DepartmentName));
            Desigs = Distinct(all.Select(e => e.Designation));
            Cats = Distinct(all.Select(e => e.CategoryName));

            var filtered = Filter(all);
            Total = filtered.Count;
            Pages = Math.Max(1, (Total + PageSize - 1) / PageSize);
            P = Math.Min(Math.Max(1, P), Pages);
            Shown = filtered.Skip((P - 1) * PageSize).Take(PageSize).ToList();
        }

        /// <summary>Same Excel as the desktop "Export to Excel": the employees matching the filters, one sheet per department.</summary>
        public IActionResult OnGetExport()
        {
            var filtered = Filter(EmployeeLookup.LoadAll());
            if (filtered.Count == 0)
            {
                TempData["Err"] = "There are no employees to export.";
                return Redirect(ListUrl(1, exportLink: false));
            }

            string tmp = Path.Combine(Path.GetTempPath(), "aris-export-" + Guid.NewGuid().ToString("N") + ".xlsx");
            try
            {
                EmployeeExport.Save(filtered, tmp);
                byte[] bytes = System.IO.File.ReadAllBytes(tmp);
                return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                    $"EmployeeMaster_DepartmentWise_{DateTime.Today:dd-MM-yyyy}.xlsx");
            }
            finally
            {
                try { System.IO.File.Delete(tmp); } catch { }
            }
        }

        private List<Employee> Filter(IEnumerable<Employee> all)
        {
            var f = all;
            string q = (Q ?? "").Trim().ToLowerInvariant();
            if (q.Length > 0)
                f = f.Where(e =>
                    (e.FullName != null && e.FullName.ToLowerInvariant().Contains(q)) ||
                    (e.EmpCode != null && e.EmpCode.ToLowerInvariant().Contains(q)) ||
                    (e.CardNo != null && e.CardNo.ToLowerInvariant().Contains(q)) ||
                    (SeesDirectory && e.Phone != null && e.Phone.ToLowerInvariant().Contains(q)));

            if (!string.IsNullOrEmpty(Dept)) f = f.Where(e => e.DepartmentName == Dept);
            if (!string.IsNullOrEmpty(Desig)) f = f.Where(e => e.Designation == Desig);
            if (!string.IsNullOrEmpty(Cat)) f = f.Where(e => e.CategoryName == Cat);
            if (Status == "active") f = f.Where(e => !AppData.IsLeft(e));
            else if (Status == "inactive") f = f.Where(AppData.IsLeft);

            return f.ToList();
        }

        private static List<string> Distinct(IEnumerable<string> values) =>
            values.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().OrderBy(v => v).ToList();

        public string ResetUrl => string.IsNullOrEmpty(Go) ? "/Employees" : "/Employees?go=" + Uri.EscapeDataString(Go);

        public string LinkFor(Employee e)
        {
            string code = Uri.EscapeDataString(e.EmpCode ?? "");
            return Go switch
            {
                "advances" => "/Advances/" + code,
                "loans" => "/Loans/" + code,
                "monthly" => "/Monthly/" + code,
                "leaves" => "/Leaves/" + code,
                "documents" => "/Documents/" + code,
                "history" => "/Reports?tab=history&code=" + code,
                "late" => "/Late/" + code,
                _ => "/Employee/" + code
            };
        }

        /// <summary>This list with the same filters - another page number, or the Excel download.</summary>
        public string ListUrl(int page, bool exportLink)
        {
            var parts = new List<string>();
            void Add(string k, string v) { if (!string.IsNullOrEmpty(v)) parts.Add(k + "=" + Uri.EscapeDataString(v)); }
            if (exportLink) parts.Add("handler=Export");
            Add("q", Q); Add("dept", Dept); Add("desig", Desig); Add("cat", Cat); Add("status", Status); Add("go", Go);
            if (!exportLink && page > 1) parts.Add("p=" + page);
            return "/Employees" + (parts.Count > 0 ? "?" + string.Join("&", parts) : "");
        }
    }
}
