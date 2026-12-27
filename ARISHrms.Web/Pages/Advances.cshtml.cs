using System.Text.RegularExpressions;
using ARISHrms.Models;
using ARISHrms.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ARISHrms.Web.Pages
{
    /// <summary>Monthly Advance Ledger - same data and rules as the PC screen.</summary>
    public class AdvancesModel : PageModel
    {
        public AdvanceData Data { get; private set; }
        public string ReturnUrl => "/Advances/" + Uri.EscapeDataString(Data.Emp.EmpCode);

        public IActionResult OnGet(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return LocalRedirect("/Employees?go=advances");
            var e = AppData.FindEmployee(code);
            if (e == null) { TempData["Err"] = "Employee not found."; return LocalRedirect("/Employees?go=advances"); }
            Data = AdvanceData.For(e);
            return Page();
        }

        public IActionResult OnGetExcel(string code)
        {
            var e = AppData.FindEmployee(code);
            if (e == null) return NotFound();
            return File(AdvanceData.For(e).ToExcel(),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"AdvanceLedger_{e.EmpCode}.xlsx");
        }

        /// <summary>Tick = advance handed over. Default date: today in the current month, otherwise the 1st of that month.</summary>
        public IActionResult OnPostTick(string code, string key)
        {
            var e = AppData.FindEmployee(code);
            if (e == null) return Missing();
            try
            {
                var row = AdvanceData.For(e).Rows.FirstOrDefault(r => AdvanceData.RowKey(r) == key);
                if (row != null && !row.IsTaken)      // a double tap does not add it twice
                {
                    DateTime date = DateTime.Today;
                    if (row.MonthKey.Length == 6 && AdvanceTakenStore.MonthKeyOf(DateTime.Today) != row.MonthKey)
                        date = new DateTime(int.Parse(row.MonthKey.Substring(0, 4)), int.Parse(row.MonthKey.Substring(4, 2)), 1);
                    AdvanceTakenStore.Add(e.EmpCode, date, row.MonthKey, null, "");
                    TempData["Msg"] = $"{row.MonthYear} ticked as taken on {Ui.Date(date)} - change the date if needed.";
                }
                else ActivityLog.Unchanged(HttpContext, row == null ? "That month is not in the ledger any more" : $"{row.MonthYear} was already ticked");
            }
            catch (Exception ex) { TempData["Err"] = "Could not save: " + ex.Message; }
            return Back(e, key);
        }

        public IActionResult OnPostUntick(string code, int id, string key)
        {
            var e = AppData.FindEmployee(code);
            if (e == null) return Missing();
            try
            {
                var t = Tick(e, id);
                if (t != null)
                {
                    AdvanceTakenStore.Delete(id);
                    TempData["Msg"] = "Tick removed.";
                    ActivityLog.Note(HttpContext, $"Removed the 'taken' tick for {t.MonthDisplay} (taken on {t.DateDisplay}, {t.AmountDisplay})");
                }
                else ActivityLog.Unchanged(HttpContext, "The tick was already removed");
            }
            catch (Exception ex) { TempData["Err"] = "Could not save: " + ex.Message; }
            return Back(e, key);
        }

        public IActionResult OnPostDate(string code, int id, string date, string key)
        {
            var e = AppData.FindEmployee(code);
            if (e == null) return Missing();
            var d = AppData.ParseDate(date);
            if (d == null) { TempData["Err"] = "Please pick a date."; return Back(e, key); }
            try
            {
                var t = Tick(e, id);
                if (t != null)
                {
                    AdvanceTakenStore.UpdateDate(id, d.Value);
                    TempData["Msg"] = $"Date saved: {Ui.Date(d.Value)}";
                    ActivityLog.Note(HttpContext, $"{t.MonthDisplay}: taken on {t.DateDisplay} → {Ui.Date(d.Value)}");
                }
                else ActivityLog.Unchanged(HttpContext, "The tick was already removed");
            }
            catch (Exception ex) { TempData["Err"] = "Could not save the date: " + ex.Message; }
            return Back(e, key);
        }

        /// <summary>An advance on any date (also extra advances outside the normal advance day).</summary>
        public IActionResult OnPostAdd(string code, string date, string amount, string note)
        {
            var e = AppData.FindEmployee(code);
            if (e == null) return Missing();

            var d = AppData.ParseDate(date);
            if (d == null) { TempData["Err"] = "Please choose the date the advance was taken."; return Back(e, null); }

            double? amt = null;
            if (!string.IsNullOrWhiteSpace(amount))
            {
                if (!AppData.TryParseAmount(amount, out var a) || a <= 0)
                {
                    TempData["Err"] = "Amount must be a number above 0, or leave it empty.";
                    return Back(e, null);
                }
                amt = a;
            }

            string n = (note ?? "").Trim();
            if (n.Length > 300) n = n.Substring(0, 300);
            ActivityLog.Note(HttpContext, $"Taken on {Ui.Date(d.Value)}, amount {(amt.HasValue ? Ui.Money(amt.Value) : "(monsum amount)")}" +
                                          (n.Length > 0 ? ", note: " + n : ""));
            try
            {
                int id = AdvanceTakenStore.Add(e.EmpCode, d.Value, AdvanceTakenStore.MonthKeyOf(d.Value), amt, n);
                TempData["Msg"] = $"Advance on {Ui.Date(d.Value)} added.";
                // jump to the new row (or its month's row)
                var row = AdvanceData.For(e).Rows.FirstOrDefault(r => r.TakenId == id);
                return Back(e, row == null ? null : AdvanceData.RowKey(row));
            }
            catch (Exception ex)
            {
                TempData["Err"] = "Could not save: " + ex.Message;
                return Back(e, null);
            }
        }

        public IActionResult OnPostLimit(string code, string limit)
        {
            var e = AppData.FindEmployee(code);
            if (e == null) return Missing();
            if (!AppData.TryParseAmount(limit, out var l) || l < 0) TempData["Err"] = "The limit must be a number (0 or more).";
            else
            {
                try
                {
                    string old = ActivityLog.Safe(() => Ui.Money(AdvanceLimitStore.Get(e.EmpCode)));
                    AdvanceLimitStore.Set(e.EmpCode, l);
                    TempData["Msg"] = $"Monthly limit set to {Ui.Money(l)}.";
                    ActivityLog.Note(HttpContext, $"Monthly limit: {old} → {Ui.Money(l)}");
                }
                catch (Exception ex) { TempData["Err"] = "Could not save the limit: " + ex.Message; }
            }
            return Back(e, null);
        }

        /// <summary>The tick, only when it belongs to this employee.</summary>
        private static AdvanceTakenEntry Tick(Employee e, int id) => AdvanceTakenStore.ForEmployee(e.EmpCode).FirstOrDefault(t => t.Id == id);

        private IActionResult Missing()
        {
            TempData["Err"] = "Employee not found.";
            return LocalRedirect("/Employees?go=advances");
        }

        /// <summary>Back to the ledger, scrolled to the row that was changed (the list does not jump to the top).</summary>
        private IActionResult Back(Employee e, string key)
        {
            string url = "/Advances/" + Uri.EscapeDataString(e.EmpCode);
            if (!string.IsNullOrEmpty(key) && Regex.IsMatch(key, "^[A-Za-z0-9-]{1,60}$")) url += "#" + key;
            return LocalRedirect(url);
        }
    }
}
