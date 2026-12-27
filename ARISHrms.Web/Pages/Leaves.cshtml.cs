using ARISHrms.Data;
using ARISHrms.Models;
using ARISHrms.Services;
using Dapper;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Data.Sqlite;

namespace ARISHrms.Web.Pages
{
    /// <summary>Village Visit / Leaves - same as the desktop screen, plus the CSV import.</summary>
    public class LeavesModel : PageModel
    {
        public Employee Emp { get; private set; }
        public List<VillageVisit> Visits { get; private set; } = new List<VillageVisit>();

        // CSV preview (step 1 of the import)
        public LeaveCsvResult Preview { get; private set; }
        public string PreviewToken { get; private set; }

        private static void EnsureLeaveTypes()
        {
            using var c = new SqliteConnection(DatabaseInitializer.ConnectionString);
            c.Open();
            // LeaveCode is UNIQUE, so INSERT OR IGNORE keeps this idempotent (same as the desktop screen)
            c.Execute(@"INSERT OR IGNORE INTO LeaveTypes (LeaveCode, LeaveName, MaxDaysPerYear)
                        VALUES ('CL', 'Casual Leave', 12), ('SL', 'Sick Leave', 10), ('VV', 'Village Visit', 15), ('ML', 'Medical Leave', 8);");
        }

        private static int VillageVisitTypeId()
        {
            using var c = new SqliteConnection(DatabaseInitializer.ConnectionString);
            c.Open();
            return c.QuerySingleOrDefault<int?>("SELECT Id FROM LeaveTypes WHERE LeaveCode = 'VV'") ?? 1;
        }

        public IActionResult OnGet(string code, string preview)
        {
            try { EnsureLeaveTypes(); } catch (Exception ex) { TempData["Err"] = "Error initializing leave types: " + ex.Message; }

            string file = UploadStash.Find(preview);
            if (file != null)
            {
                try { Preview = LeaveCsvImport.Parse(LeaveCsvImport.ReadLines(file), DateTime.Today); PreviewToken = preview; }
                catch (Exception ex) { TempData["Err"] = "Could not read the CSV file: " + ex.Message; }
            }

            if (string.IsNullOrWhiteSpace(code)) return Page();
            Emp = AppData.FindEmployee(code);
            if (Emp == null) { TempData["Err"] = "Employee not found."; return LocalRedirect("/Employees?go=leaves"); }

            try
            {
                int year = DateTime.Now.Year;
                using (var c = new SqliteConnection(DatabaseInitializer.ConnectionString))
                {
                    c.Open();
                    foreach (var t in c.Query<LeaveType>("SELECT * FROM LeaveTypes").ToList())
                        LeaveService.InitializeLeaveBalance(Emp.EmpCode, year, t.Id, t.MaxDaysPerYear);
                }
                Visits = VillageVisitStore.ForEmployee(Emp.EmpCode).OrderByDescending(v => v.DepartureDate).ThenByDescending(v => v.Id).ToList();
            }
            catch (Exception ex) { TempData["Err"] = "Error loading leave data: " + ex.Message; }
            return Page();
        }

        private IActionResult Back(string code) =>
            LocalRedirect(string.IsNullOrWhiteSpace(code) ? "/Leaves" : "/Leaves/" + Uri.EscapeDataString(code));

        public IActionResult OnPostAdd(string code, string departure, string expected, string actual, string notes)
        {
            var e = AppData.FindEmployee(code);
            if (e == null) { TempData["Err"] = "Please select an employee first."; return Back(null); }
            var dep = AppData.ParseDate(departure);
            var exp = AppData.ParseDate(expected);
            var act = AppData.ParseDate(actual);
            if (dep == null || exp == null) { TempData["Err"] = "Please choose both Departure Date and Expected Return."; return Back(e.EmpCode); }
            if (exp < dep) { TempData["Err"] = "Expected Return cannot be before Departure Date."; return Back(e.EmpCode); }

            try
            {
                string n = string.IsNullOrWhiteSpace(notes) ? "Village visit" : notes.Trim();
                if (n.Length > 500) n = n.Substring(0, 500);
                ActivityLog.Note(HttpContext, $"Departure {Ui.Date(dep.Value)}, expected return {Ui.Date(exp.Value)}" +
                                              (act.HasValue ? $", actual return {Ui.Date(act.Value)}" : "") + $", notes: {n}");
                int id = LeaveService.RecordVillageVisit(e.EmpCode, VillageVisitTypeId(), dep.Value, exp.Value, n, "System");
                if (act.HasValue) LeaveService.UpdateActualReturn(id, act.Value);
                ActivityLog.Record(HttpContext, "visit", id);
                TempData["Msg"] = "Leave record saved successfully.";
            }
            catch (Exception ex) { TempData["Err"] = "Error recording leave: " + ex.Message; }
            return Back(e.EmpCode);
        }

        /// <summary>Enter the real return date later (late days are worked out the same way as when saving).</summary>
        public IActionResult OnPostReturn(string code, int id, string actual)
        {
            var e = AppData.FindEmployee(code);
            var act = AppData.ParseDate(actual);
            if (e == null || act == null) { TempData["Err"] = "Please choose the return date."; return Back(code); }
            try
            {
                var v = VillageVisitStore.ForEmployee(e.EmpCode).FirstOrDefault(x => x.Id == id);
                if (v != null)
                {
                    LeaveService.UpdateActualReturn(id, act.Value);
                    TempData["Msg"] = "Return date saved.";
                    ActivityLog.Record(HttpContext, "visit", id);
                    ActivityLog.Note(HttpContext, $"Visit {Ui.Date(v.DepartureDate)} → {Ui.Date(v.ExpectedReturn)}: actual return " +
                                                  $"{(v.ActualReturn.HasValue ? Ui.Date(v.ActualReturn.Value) : "not entered")} → {Ui.Date(act.Value)}");
                }
                else ActivityLog.Unchanged(HttpContext, "That visit was already deleted");
            }
            catch (Exception ex) { TempData["Err"] = "Could not save: " + ex.Message; }
            return Back(e.EmpCode);
        }

        public IActionResult OnPostDelete(string code, int id)
        {
            var e = AppData.FindEmployee(code);
            if (e == null) return Back(null);
            try
            {
                var v = VillageVisitStore.ForEmployee(e.EmpCode).FirstOrDefault(x => x.Id == id);
                if (v != null)
                {
                    using var c = new SqliteConnection(DatabaseInitializer.ConnectionString);
                    c.Open();
                    c.Execute("DELETE FROM VillageVisits WHERE Id = @Id", new { Id = id });
                    TempData["Msg"] = "Village visit deleted.";
                    ActivityLog.Record(HttpContext, "visit", id);
                    ActivityLog.Note(HttpContext, $"Deleted visit {Ui.Date(v.DepartureDate)} → {Ui.Date(v.ExpectedReturn)}, actual return " +
                                                  $"{(v.ActualReturn.HasValue ? Ui.Date(v.ActualReturn.Value) : "not entered")}, late days {v.LateDays}, notes: {v.ReasonNotes}");
                }
                else ActivityLog.Unchanged(HttpContext, "That visit was already deleted");
            }
            catch (Exception ex) { TempData["Err"] = "Error deleting village visit: " + ex.Message; }
            return Back(e.EmpCode);
        }

        // ---------------- CSV import: upload -> preview -> confirm ----------------

        public IActionResult OnPostUpload(string code, IFormFile file)
        {
            try
            {
                if (file == null || !Path.GetExtension(file.FileName ?? "").Equals(".csv", StringComparison.OrdinalIgnoreCase))
                { TempData["Err"] = "Please choose a .csv file."; return Back(code); }
                string token = UploadStash.Save(file, out _);
                string url = (string.IsNullOrWhiteSpace(code) ? "/Leaves" : "/Leaves/" + Uri.EscapeDataString(code)) + "?preview=" + token + "#import";
                return LocalRedirect(url);
            }
            catch (Exception ex) { TempData["Err"] = ex.Message; return Back(code); }
        }

        public IActionResult OnPostImport(string code, string token)
        {
            string file = UploadStash.Find(token);
            if (file == null) { TempData["Err"] = "The uploaded file is no longer available - upload it again."; return Back(code); }
            try
            {
                var result = LeaveCsvImport.Parse(LeaveCsvImport.ReadLines(file), DateTime.Today);
                if (result.Rows.Count == 0) { TempData["Err"] = "No records could be imported."; return Back(code); }
                LeaveCsvImport.Save(result);

                var sb = new System.Text.StringBuilder($"Imported: {result.Imported} village visit(s).");
                if (result.Duplicates > 0) sb.Append($" Already saved (not added again): {result.Duplicates}.");
                if (result.Skipped > 0) sb.Append($" Skipped: {result.Skipped} row(s) with blank or unreadable dates.");
                if (result.UnknownEmployees.Count > 0)
                    sb.Append($" {result.UnknownEmployees.Count} card number(s) are not in Employee Master yet (saved, shown once synced): " +
                              string.Join(", ", result.UnknownEmployees.Take(12)) + (result.UnknownEmployees.Count > 12 ? ", ..." : ""));
                TempData["Msg"] = sb.ToString();
            }
            catch (Exception ex) { TempData["Err"] = "Could not save the records - nothing was imported. " + ex.Message; }
            finally { UploadStash.Delete(token); }
            return Back(code);
        }
    }
}
