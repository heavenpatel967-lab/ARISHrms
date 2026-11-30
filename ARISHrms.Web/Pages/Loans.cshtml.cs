using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ARISHrms.Web.Pages
{
    /// <summary>Loan Ledger - read from monsum.DBF, same as the PC screen.</summary>
    public class LoansModel : PageModel
    {
        public LoanData Data { get; private set; }
        public string ReturnUrl => "/Loans/" + Uri.EscapeDataString(Data.Emp.EmpCode);

        public IActionResult OnGet(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return LocalRedirect("/Employees?go=loans");
            var e = AppData.FindEmployee(code);
            if (e == null) { TempData["Err"] = "Employee not found."; return LocalRedirect("/Employees?go=loans"); }
            Data = LoanData.For(e);
            return Page();
        }

        public IActionResult OnGetExcel(string code)
        {
            var e = AppData.FindEmployee(code);
            if (e == null) return NotFound();
            var d = LoanData.For(e);
            if (d.Summary == null) { TempData["Err"] = d.Info; return LocalRedirect("/Loans/" + Uri.EscapeDataString(e.EmpCode)); }
            return File(d.ToExcel(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"LoanLedger_{e.EmpCode}.xlsx");
        }
    }
}
