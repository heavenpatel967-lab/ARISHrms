using ARISHrms.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ARISHrms.Web.Pages
{
    /// <summary>
    /// Data &amp; Imports (admins only, see Program.cs): Sync DBFS Folder, Single .DBF, Import Phones, Import Limits CSV.
    /// Every import that can overwrite something shows a preview first.
    /// </summary>
    [RequestFormLimits(MultipartBodyLengthLimit = 30L * 1024 * 1024)]
    [RequestSizeLimit(30L * 1024 * 1024)]
    public class DataModel : PageModel
    {
        public string Folder { get; private set; }

        // sync preview
        public DbfScanResult Scan { get; private set; }
        public int ScanEmployees { get; private set; }
        public List<string> Stale { get; private set; } = new List<string>();
        public string ScanError { get; private set; }

        // phone preview
        public PhoneImportPlan PhonePlan { get; private set; }
        public string PhoneToken { get; private set; }

        public void OnGet(string scan, string phones)
        {
            Folder = DbfFolderScanner.GetLastFolder();

            if (!string.IsNullOrWhiteSpace(scan))
            {
                Folder = scan;
                try
                {
                    Scan = DbfFolderScanner.Scan(scan);
                    var employees = DbfFolderScanner.BuildEmployees(Scan);
                    ScanEmployees = employees.Count;
                    if (employees.Count > 0) Stale = DbfFolderScanner.FindStaleEmployeeCodes(employees);
                }
                catch (Exception ex) { ScanError = "Error scanning folder: " + ex.Message; Scan = null; }
            }

            string phoneFile = UploadStash.Find(phones);
            if (phoneFile != null)
            {
                try { PhonePlan = PhoneImport.Plan(phoneFile); PhoneToken = phones; }
                catch (Exception ex) { TempData["Err"] = "Could not read the Excel file: " + ex.Message; }
            }
        }

        // ---------------- Sync DBFS Folder ----------------

        public IActionResult OnPostScan(string folder)
        {
            folder = (folder ?? "").Trim().Trim('"');
            if (folder.Length == 0 || !Directory.Exists(folder))
            {
                TempData["Err"] = "That folder does not exist on the office PC.";
                return LocalRedirect("/Data");
            }
            // remember the folder first, so Loans / Advances / Reports find monsum + mstsal even if the sync stops early
            try { DbfFolderScanner.SaveLastFolder(folder); } catch { }
            return LocalRedirect("/Data?scan=" + Uri.EscapeDataString(folder) + "#sync");
        }

        /// <param name="mode">"remove" = remove employees not in the files, "keep" = only add / update</param>
        public IActionResult OnPostSync(string folder, string mode)
        {
            folder = (folder ?? "").Trim();
            if (folder.Length == 0 || !Directory.Exists(folder)) { TempData["Err"] = "That folder does not exist on the office PC."; return LocalRedirect("/Data"); }

            try
            {
                DbfFolderScanner.SaveLastFolder(folder);
                var scan = DbfFolderScanner.Scan(folder);
                var employees = DbfFolderScanner.BuildEmployees(scan);
                int removed = 0, kept = 0;
                bool saved = false;
                if (employees.Count > 0)
                {
                    DbfFolderScanner.SaveEmployees(scan, employees, mode == "remove", out removed, out kept);
                    saved = true;
                }
                string report = DbfFolderScanner.SaveReport(scan);

                if (!saved)
                    TempData["Err"] = "No file in this folder looks like an employee file, so nothing was imported. Report: " + report;
                else
                {
                    var sb = new System.Text.StringBuilder();
                    sb.Append($"Folder Sync Complete. Files used: {string.Join(" > ", scan.SourceFiles.Select(f => f.FileName))}. ");
                    sb.Append($"Employees imported / updated: {employees.Count} (active {scan.ActiveCount}, left {scan.LeftCount}).");
                    if (removed > 0) sb.Append($" Removed from the app: {removed}.");
                    if (kept > 0) sb.Append($" Kept because they have village visits, documents, advance ticks, remarks or late entries: {kept}.");
                    sb.Append(" Report: " + report);
                    TempData["Msg"] = sb.ToString();
                }
            }
            catch (Exception ex) { TempData["Err"] = "Error scanning folder: " + ex.Message; }
            return LocalRedirect("/Data");
        }

        // ---------------- Single .DBF ----------------

        public IActionResult OnPostSingleDbf(IFormFile file)
        {
            string token = null;
            try
            {
                if (file == null || !Path.GetExtension(file.FileName ?? "").Equals(".dbf", StringComparison.OrdinalIgnoreCase))
                { TempData["Err"] = "Please choose the employee .dbf file."; return LocalRedirect("/Data"); }
                token = UploadStash.Save(file, out string path);
                int count = PunchParserService.ParseEmployeesFromDbf(path);
                if (count == 0) TempData["Err"] = "No employee records were found in this file. Make sure you selected the employee master .dbf.";
                else TempData["Msg"] = $"{count} employee record(s) synced from DBF.";
            }
            catch (Exception ex) { TempData["Err"] = "Error syncing DBF: " + ex.Message; }
            finally { UploadStash.Delete(token); }
            return LocalRedirect("/Data");
        }

        // ---------------- Import Phones: upload -> preview -> confirm ----------------

        public IActionResult OnPostPhonesUpload(IFormFile file)
        {
            try
            {
                string ext = Path.GetExtension(file?.FileName ?? "").ToLowerInvariant();
                if (ext != ".xlsx" && ext != ".xlsm") { TempData["Err"] = "Please choose an .xlsx file (save an old .xls as .xlsx first)."; return LocalRedirect("/Data"); }
                string token = UploadStash.Save(file, out _);
                return LocalRedirect("/Data?phones=" + token + "#phones");
            }
            catch (Exception ex) { TempData["Err"] = ex.Message; return LocalRedirect("/Data"); }
        }

        /// <param name="mode">"replace" = also replace different numbers, "new" = only fill empty ones</param>
        public IActionResult OnPostPhonesApply(string token, string mode)
        {
            string file = UploadStash.Find(token);
            if (file == null) { TempData["Err"] = "The uploaded file is no longer available - upload it again."; return LocalRedirect("/Data"); }
            try
            {
                var plan = PhoneImport.Plan(file);
                int saved = PhoneImport.Apply(plan, mode == "replace");
                TempData["Msg"] = $"{saved} phone number(s) saved.";
            }
            catch (Exception ex) { TempData["Err"] = "Could not save the phone numbers: " + ex.Message; }
            finally { UploadStash.Delete(token); }
            return LocalRedirect("/Data");
        }

        // ---------------- Import Limits CSV ----------------

        public IActionResult OnPostLimits(IFormFile file)
        {
            string token = null;
            try
            {
                if (file == null || !Path.GetExtension(file.FileName ?? "").Equals(".csv", StringComparison.OrdinalIgnoreCase))
                { TempData["Err"] = "Please choose a .csv file."; return LocalRedirect("/Data"); }
                token = UploadStash.Save(file, out string path);
                var result = AdvanceLimitStore.ImportCsv(path);
                if (result.Updated == 0)
                    TempData["Err"] = "No records could be imported. Please make sure the file is a CSV with 'Card No' and 'ADV' headers.";
                else
                    TempData["Msg"] = $"Updated {result.Updated} employee advance limit(s)." +
                                      (result.Skipped > 0 ? $" Skipped {result.Skipped} row(s) (the ADV limit was empty or text)." : "");
            }
            catch (Exception ex) { TempData["Err"] = "Could not import the CSV: " + ex.Message; }
            finally { UploadStash.Delete(token); }
            return LocalRedirect("/Data");
        }
    }
}
