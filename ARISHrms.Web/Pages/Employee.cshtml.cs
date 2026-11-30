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

            try
            {
                using var c = new SqliteConnection(DatabaseInitializer.ConnectionString);
                c.Open();
                c.Execute(@"UPDATE Employees
                            SET FullName = @name, Phone = @phone, AadharNo = @aadhar, NativeVillage = @village
                            WHERE EmpCode = @code",
                    new
                    {
                        name = Clean(fullName, 120),
                        phone = Clean(phone, 100),
                        aadhar = Clean(aadhar, 30),
                        village = Clean(village, 120),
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
    }
}
