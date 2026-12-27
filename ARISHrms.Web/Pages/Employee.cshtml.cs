using ARISHrms.Data;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Data.Sqlite;

namespace ARISHrms.Web.Pages
{
    /// <summary>360 degree profile - same as double-clicking an employee on the PC.</summary>
    public class EmployeeModel : PageModel
    {
        public ProfileData Data { get; private set; }
        public string ReturnUrl => "/Employee/" + Uri.EscapeDataString(Data.Emp.EmpCode);

        public IActionResult OnGet(string code)
        {
            var e = AppData.FindEmployee(code);
            if (e == null) { TempData["Err"] = "Employee not found."; return LocalRedirect("/Employees"); }
            Data = ProfileData.For(e);
            return Page();
        }

        /// <summary>Same fields as Edit on the PC: name, phone, Aadhar, village (only kept inside ARIS HRMS).</summary>
        public IActionResult OnPostEdit(string code, string fullName, string phone, string aadhar, string village)
        {
            var e = AppData.FindEmployee(code);
            if (e == null) { TempData["Err"] = "Employee not found."; return LocalRedirect("/Employees"); }

            static string Clean(string s, int max) { s = (s ?? "").Trim(); return s.Length > max ? s.Substring(0, max) : s; }
            string newName = Clean(fullName, 120), newPhone = Clean(phone, 100), newAadhar = Clean(aadhar, 30), newVillage = Clean(village, 120);

            // activity log: old → new for every field that changes (the Aadhar number only with its last 4 digits)
            var changes = ActivityLog.Changes(("Name", e.FullName, newName), ("Phone", e.Phone, newPhone));
            if ((e.AadharNo ?? "").Trim() != newAadhar) changes.Add($"Aadhar: {MaskAadhar(e.AadharNo)} → {MaskAadhar(newAadhar)}");
            changes.AddRange(ActivityLog.Changes(("Village", e.NativeVillage, newVillage)));
            if (changes.Count == 0) ActivityLog.Unchanged(HttpContext, "Nothing changed");
            else ActivityLog.Note(HttpContext, string.Join("\n", changes));

            try
            {
                using var c = new SqliteConnection(DatabaseInitializer.ConnectionString);
                c.Open();
                c.Execute(@"UPDATE Employees
                            SET FullName = @name, Phone = @phone, AadharNo = @aadhar, NativeVillage = @village
                            WHERE EmpCode = @code",
                    new
                    {
                        name = newName,
                        phone = newPhone,
                        aadhar = newAadhar,
                        village = newVillage,
                        code = e.EmpCode
                    });
                TempData["Msg"] = "Details saved.";
            }
            catch (Exception ex)
            {
                TempData["Err"] = "Could not save: " + ex.Message;
            }
            return LocalRedirect("/Employee/" + Uri.EscapeDataString(e.EmpCode));
        }

        private static string MaskAadhar(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length == 0) return "(empty)";
            return s.Length <= 4 ? s : new string('X', s.Length - 4) + s.Substring(s.Length - 4);
        }
    }
}
