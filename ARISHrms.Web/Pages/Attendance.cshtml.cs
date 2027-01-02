using ARISHrms.Models;
using ARISHrms.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ARISHrms.Web.Pages
{
    /// <summary>Attendance &amp; Punches - the same buttons as the desktop screen.</summary>
    [RequestFormLimits(MultipartBodyLengthLimit = 200L * 1024 * 1024)]
    [RequestSizeLimit(200L * 1024 * 1024)]
    public class AttendanceModel : PageModel
    {
        private const int PageSize = 100;

        [BindProperty(SupportsGet = true)] public bool All { get; set; }
        [BindProperty(SupportsGet = true)] public string Q { get; set; }
        [BindProperty(SupportsGet = true)] public int P { get; set; } = 1;

        // ---- new: sort + filter ----
        [BindProperty(SupportsGet = true)] public string Date { get; set; }   // yyyy-MM-dd
        [BindProperty(SupportsGet = true)] public string Cat { get; set; }
        [BindProperty(SupportsGet = true)] public string Shift { get; set; }
        [BindProperty(SupportsGet = true)] public string Exc { get; set; }    // "1"=exceptions only, "0"=no exceptions, ""=all
        [BindProperty(SupportsGet = true)] public string Sort { get; set; }   // "code","name","date","cat","shift","exc", punches: "in","lout","lin","out","p5".."p8"
        [BindProperty(SupportsGet = true)] public string Dir { get; set; }    // "asc" or "desc"

        public List<DailyAttendance> Rows { get; private set; } = new List<DailyAttendance>();
        public int Total { get; private set; }
        public int Pages { get; private set; } = 1;
        public string ImportFolder { get; private set; }
        public List<FileInfo> FolderFiles { get; private set; } = new List<FileInfo>();
        public string ExportFolder { get; private set; }
        /// <summary>The .ddd export writes overtime after midnight on the work date as 24+ hours (AttendanceTools.NightOnWorkDate).</summary>
        public bool NightOnWorkDate { get; private set; }
        public string AuditToken { get; private set; }

        // available filter values (for the dropdowns)
        public List<string> AvailCats { get; private set; } = new List<string>();
        public List<string> AvailShifts { get; private set; } = new List<string>();
        public List<string> AvailDates { get; private set; } = new List<string>();

        public void OnGet(string audit)
        {
            var all = AttendanceTools.Load(All, Q);

            // build dropdown options from the full set before filtering
            AvailDates = all.Select(r => r.WorkDate.ToString("yyyy-MM-dd")).Distinct().OrderByDescending(x => x).ToList();
            AvailCats = all.Select(r => r.Category ?? "").Where(c => c.Length > 0).Distinct().OrderBy(x => x).ToList();
            AvailShifts = all.Select(r => r.Shift ?? "").Where(s => s.Length > 0).Distinct().OrderBy(x => x).ToList();

            all = ApplyFilters(all);

            // sort
            bool desc = string.Equals(Dir, "desc", StringComparison.OrdinalIgnoreCase);
            all = (Sort ?? "code") switch
            {
                "name"  => desc ? all.OrderByDescending(r => r.FullName).ThenByDescending(r => r.WorkDate).ToList()
                                : all.OrderBy(r => r.FullName).ThenBy(r => r.WorkDate).ToList(),
                "date"  => desc ? all.OrderByDescending(r => r.WorkDate).ThenBy(r => CodeOrder(r.EmpCode)).ToList()
                                : all.OrderBy(r => r.WorkDate).ThenBy(r => CodeOrder(r.EmpCode)).ToList(),
                "cat"   => desc ? all.OrderByDescending(r => r.Category).ThenBy(r => CodeOrder(r.EmpCode)).ToList()
                                : all.OrderBy(r => r.Category).ThenBy(r => CodeOrder(r.EmpCode)).ToList(),
                "shift" => desc ? all.OrderByDescending(r => r.Shift).ThenBy(r => CodeOrder(r.EmpCode)).ToList()
                                : all.OrderBy(r => r.Shift).ThenBy(r => CodeOrder(r.EmpCode)).ToList(),
                "exc"   => desc ? all.OrderByDescending(r => r.IsException ? 1 : 0).ThenBy(r => CodeOrder(r.EmpCode)).ToList()
                                : all.OrderBy(r => r.IsException ? 1 : 0).ThenBy(r => CodeOrder(r.EmpCode)).ToList(),
                "in" or "lout" or "lin" or "out" or "p5" or "p6" or "p7" or "p8"
                        => desc ? all.OrderByDescending(r => PunchTime(r, Sort)).ThenBy(r => CodeOrder(r.EmpCode)).ToList()
                                : all.OrderBy(r => PunchTime(r, Sort)).ThenBy(r => CodeOrder(r.EmpCode)).ToList(),
                _       => desc ? all.OrderByDescending(r => CodeOrder(r.EmpCode)).ThenByDescending(r => r.WorkDate).ToList()
                                : all.OrderBy(r => CodeOrder(r.EmpCode)).ThenBy(r => r.WorkDate).ToList()
            };

            Total = all.Count;
            Pages = Math.Max(1, (Total + PageSize - 1) / PageSize);
            P = Math.Min(Math.Max(1, P), Pages);
            Rows = all.Skip((P - 1) * PageSize).Take(PageSize).ToList();

            ImportFolder = AttendanceTools.GetSetting("LastImportPath");
            try { FolderFiles = AttendanceTools.PunchFilesIn(ImportFolder); } catch { }
            ExportFolder = AttendanceTools.GetSetting("LastExportPath");
            NightOnWorkDate = AttendanceTools.NightOnWorkDate;
            if (UploadStash.Find(audit) != null) AuditToken = audit;
        }

        /// <summary>
        /// The punch in a time column as minutes after the start of its work date: the same HH:mm the table shows, so all
        /// dates sort together, and overtime after midnight ("04:01+1" = 28:01) sorts after the evening.
        /// A blank punch counts as the smallest: first going up, last going down.
        /// </summary>
        private static int? PunchTime(DailyAttendance r, string col)
        {
            DateTime? t = col switch
            {
                "in" => r.PunchIn,
                "lout" => r.LunchOut,
                "lin" => r.LunchIn,
                "out" => r.PunchOut,
                "p5" => r.Punch5,
                "p6" => r.Punch6,
                "p7" => r.Punch7,
                "p8" => r.Punch8,
                _ => null
            };
            return t.HasValue ? (int)Math.Floor((t.Value - r.WorkDate.Date).TotalMinutes) : (int?)null;
        }

        /// <summary>The date / CAT / Shift / exceptions filters of the page (the list and both exports use them).</summary>
        private List<DailyAttendance> ApplyFilters(List<DailyAttendance> rows)
        {
            if (!string.IsNullOrWhiteSpace(Date))
                rows = rows.Where(r => r.WorkDate.ToString("yyyy-MM-dd") == Date).ToList();
            if (!string.IsNullOrWhiteSpace(Cat))
                rows = rows.Where(r => string.Equals(r.Category, Cat, StringComparison.OrdinalIgnoreCase)).ToList();
            if (!string.IsNullOrWhiteSpace(Shift))
                rows = rows.Where(r => string.Equals(r.Shift, Shift, StringComparison.OrdinalIgnoreCase)).ToList();
            if (Exc == "1") rows = rows.Where(r => r.IsException).ToList();
            else if (Exc == "0") rows = rows.Where(r => !r.IsException).ToList();
            return rows;
        }

        private static long CodeOrder(string code)
        {
            string d = new string((code ?? "").Where(char.IsDigit).ToArray());
            return d.Length > 0 && d.Length < 18 && long.TryParse(d, out var n) ? n : long.MaxValue;
        }

        public string ListUrl(int page, bool? all = null, string extra = null)
        {
            var parts = new List<string>();
            if (all ?? All) parts.Add("all=true");
            if (!string.IsNullOrWhiteSpace(Q)) parts.Add("q=" + Uri.EscapeDataString(Q));
            if (!string.IsNullOrWhiteSpace(Date)) parts.Add("date=" + Uri.EscapeDataString(Date));
            if (!string.IsNullOrWhiteSpace(Cat)) parts.Add("cat=" + Uri.EscapeDataString(Cat));
            if (!string.IsNullOrWhiteSpace(Shift)) parts.Add("shift=" + Uri.EscapeDataString(Shift));
            if (!string.IsNullOrWhiteSpace(Exc)) parts.Add("exc=" + Uri.EscapeDataString(Exc));
            if (!string.IsNullOrWhiteSpace(Sort)) parts.Add("sort=" + Uri.EscapeDataString(Sort));
            if (!string.IsNullOrWhiteSpace(Dir)) parts.Add("dir=" + Uri.EscapeDataString(Dir));
            if (page > 1) parts.Add("p=" + page);
            if (!string.IsNullOrEmpty(extra)) parts.Add(extra);
            return "/Attendance" + (parts.Count > 0 ? "?" + string.Join("&", parts) : "");
        }

        /// <summary>Returns the URL for clicking a column header (toggles asc/desc for that column).</summary>
        public string SortUrl(string col)
        {
            string newDir = string.Equals(Sort, col, StringComparison.OrdinalIgnoreCase) && !string.Equals(Dir, "desc", StringComparison.OrdinalIgnoreCase) ? "desc" : "asc";
            var parts = new List<string>();
            if (All) parts.Add("all=true");
            if (!string.IsNullOrWhiteSpace(Q)) parts.Add("q=" + Uri.EscapeDataString(Q));
            if (!string.IsNullOrWhiteSpace(Date)) parts.Add("date=" + Uri.EscapeDataString(Date));
            if (!string.IsNullOrWhiteSpace(Cat)) parts.Add("cat=" + Uri.EscapeDataString(Cat));
            if (!string.IsNullOrWhiteSpace(Shift)) parts.Add("shift=" + Uri.EscapeDataString(Shift));
            if (!string.IsNullOrWhiteSpace(Exc)) parts.Add("exc=" + Uri.EscapeDataString(Exc));
            parts.Add("sort=" + col);
            parts.Add("dir=" + newDir);
            return "/Attendance?" + string.Join("&", parts);
        }

        /// <summary>Sort indicator for a column header: ▲ / ▼ when active, nothing when not.</summary>
        public string SortIcon(string col) =>
            string.Equals(Sort, col, StringComparison.OrdinalIgnoreCase)
                ? (string.Equals(Dir, "desc", StringComparison.OrdinalIgnoreCase) ? " ▼" : " ▲")
                : "";

        public bool HasActiveFilters => !string.IsNullOrWhiteSpace(Date) || !string.IsNullOrWhiteSpace(Cat) ||
                                        !string.IsNullOrWhiteSpace(Shift) || !string.IsNullOrWhiteSpace(Exc);

        private IActionResult Back(string extra = null) => LocalRedirect(ListUrl(P, null, extra));

        // ---------------- 1. import .ddd / .ren ----------------

        public IActionResult OnPostImportUpload(List<IFormFile> files)
        {
            var tokens = new List<string>();
            try
            {
                var paths = new List<string>();
                foreach (var f in files ?? new List<IFormFile>())
                {
                    string ext = Path.GetExtension(f.FileName ?? "").ToLowerInvariant();
                    if (ext != ".ddd" && ext != ".ren") { TempData["Err"] = $"{f.FileName} is not a .ddd or .ren file."; return Back(); }
                    tokens.Add(UploadStash.Save(f, out string p));
                    paths.Add(p);
                }
                if (paths.Count == 0) { TempData["Err"] = "Please choose one or more .ddd / .ren files."; return Back(); }

                ActivityLog.Note(HttpContext, "Files: " + string.Join(", ", files.Select(f => f.FileName)));
                var done = AttendanceTools.ImportPunchFiles(paths);
                TempData["Msg"] = $"Punches imported and processed successfully! ({paths.Count} file(s))" + NightNote(done);
            }
            catch (Exception ex) { TempData["Err"] = "Error: " + ex.Message; }
            finally { foreach (var t in tokens) UploadStash.Delete(t); }
            return Back();
        }

        /// <summary>Import files that are already in the last import folder on the office PC.</summary>
        public IActionResult OnPostImportFolder(List<string> names)
        {
            string folder = AttendanceTools.GetSetting("LastImportPath");
            var available = AttendanceTools.PunchFilesIn(folder, int.MaxValue).ToDictionary(f => f.Name, f => f.FullName, StringComparer.OrdinalIgnoreCase);
            var paths = (names ?? new List<string>()).Where(available.ContainsKey).Select(n => available[n]).Distinct().ToList();
            if (paths.Count == 0) { TempData["Err"] = "Please tick one or more files."; return Back(); }

            ActivityLog.Note(HttpContext, $"Folder: {folder}\nFiles: " + string.Join(", ", paths.Select(Path.GetFileName)));
            try
            {
                var done = AttendanceTools.ImportPunchFiles(paths);
                TempData["Msg"] = $"Punches imported and processed successfully! ({paths.Count} file(s))" + NightNote(done);
            }
            catch (Exception ex) { TempData["Err"] = "Error: " + ex.Message; }
            return Back();
        }

        public IActionResult OnPostImportFolderPath(string folder)
        {
            if (!Ui.IsAdmin(User)) { TempData["Err"] = "Only an admin can change the folder."; return Back(); }
            folder = (folder ?? "").Trim().Trim('"');
            if (folder.Length == 0 || !Directory.Exists(folder)) { TempData["Err"] = "That folder does not exist on the office PC."; return Back(); }
            ActivityLog.Note(HttpContext, $"Import folder: {AttendanceTools.GetSetting("LastImportPath") ?? "(not set)"} → {folder}");
            AttendanceTools.SetSetting("LastImportPath", folder);
            TempData["Msg"] = "Import folder saved.";
            return Back();
        }

        private static string NightNote(AttendanceProcessorService.ProcessResult r) =>
            r.NightPunchesMoved > 0 ? $" {r.NightPunchesMoved} punch(es) after midnight went with the day before (overtime)." : "";

        /// <summary>
        /// Builds all attendance records again from the punches that are already imported - the same as an import does,
        /// without adding any file (importing the same file again would add its punches twice).
        /// </summary>
        public IActionResult OnPostReprocess()
        {
            try
            {
                var before = AttendanceTools.CountRecords();
                var r = AttendanceProcessorService.ProcessRawPunches();
                ActivityLog.Note(HttpContext, $"Records: {before.records} → {r.Records}, exceptions: {before.exceptions} → {r.Exceptions}");
                ActivityLog.Note(HttpContext, $"Punches after midnight put on the day before (overtime): {r.NightPunchesMoved}");
                TempData["Msg"] = $"All imported punches were processed again: {r.Records} record(s), {r.Exceptions} exception(s)." + NightNote(r) +
                                  " Run Auto-Fill OUTs again if you use it.";
            }
            catch (Exception ex) { TempData["Err"] = "Error: " + ex.Message; }
            return Back();
        }

        // ---------------- 2. import employee master (.dbf) ----------------

        public IActionResult OnPostImportDbf(IFormFile file)
        {
            string token = null;
            try
            {
                if (file == null || !Path.GetExtension(file.FileName ?? "").Equals(".dbf", StringComparison.OrdinalIgnoreCase))
                { TempData["Err"] = "Please choose the employee master .dbf file."; return Back(); }
                ActivityLog.Note(HttpContext, "File: " + file.FileName);
                token = UploadStash.Save(file, out string path);
                int count = PunchParserService.ParseEmployeesFromDbf(path);
                if (count == 0) TempData["Err"] = "No employee records were found in this file.";
                else TempData["Msg"] = $"Employee Master updated: {count} record(s).";
            }
            catch (Exception ex) { TempData["Err"] = "Error: " + ex.Message; }
            finally { UploadStash.Delete(token); }
            return Back();
        }

        // ---------------- auto-fill / clear ----------------

        public IActionResult OnPostAutoCorrect()
        {
            try
            {
                var r = AttendanceTools.AutoCorrect();
                if (r.Fixed == 0) { TempData["Msg"] = "No missing punches or exceptions needed correction."; return Back(); }

                // activity log: the old punches of every record it changed (the same lines as the audit CSV)
                ActivityLog.Note(HttpContext, $"{r.Fixed} record(s) changed. Old punches before Auto-Fill:");
                ActivityLog.Note(HttpContext, string.Join("\n", r.AuditLines));

                string extra = null;
                if (r.AuditLines.Count > 1)
                {
                    // keep the "old punches" audit file so it can be downloaded
                    string token = SaveText(r.AuditCsv, $"AutoCorrect_AuditLog_{DateTime.Now:ddMMyyyy_HHmm}.csv");
                    extra = "audit=" + token;
                }
                TempData["Msg"] = $"Successfully auto-corrected {r.Fixed} records!";
                return Back(extra);
            }
            catch (Exception ex) { TempData["Err"] = "Error: " + ex.Message; return Back(); }
        }

        public IActionResult OnGetAudit(string token)
        {
            string path = UploadStash.Find(token);
            if (path == null) { TempData["Err"] = "The audit file is no longer available."; return Back(); }
            return PhysicalFile(path, "text/csv", Path.GetFileName(path));
        }

        public IActionResult OnPostClear()
        {
            if (!Ui.IsAdmin(User)) { TempData["Err"] = "Only an admin can clear the punches."; return Back(); }
            try
            {
                ActivityLog.Note(HttpContext, ActivityLog.Safe(() =>
                {
                    var (daily, raw) = AttendanceTools.CountPunches();
                    return $"Deleted {daily} daily record(s) and {raw} raw punch(es)";
                }));
                AttendanceTools.ClearPunches();
                TempData["Msg"] = "All old attendance data cleared!";
            }
            catch (Exception ex) { TempData["Err"] = "Error: " + ex.Message; }
            return LocalRedirect("/Attendance");
        }

        // ---------------- export final .ddd (the records this list shows, all pages) ----------------

        public IActionResult OnGetExportZip()
        {
            // the same records the page is showing (all pages)
            var rows = ApplyFilters(AttendanceTools.Load(All, Q));
            var files = AttendanceTools.BuildDddFiles(rows, AttendanceTools.NightOnWorkDate);
            if (files.Count == 0) { TempData["Err"] = "There are no records currently displayed to export."; return Back(); }
            return File(AttendanceTools.Zip(files), "application/zip", $"Final_ddd_{DateTime.Now:ddMMyyyy_HHmm}.zip");
        }

        public IActionResult OnPostExportFolder(string folder)
        {
            if (!Ui.IsAdmin(User)) { TempData["Err"] = "Only an admin can save files on the office PC. Use Download .zip instead."; return Back(); }
            folder = (folder ?? "").Trim().Trim('"');
            if (folder.Length == 0 || !Directory.Exists(folder)) { TempData["Err"] = "That folder does not exist on the office PC."; return Back(); }
            try
            {
                // the same records the page is showing, like Download .zip (before, the filters were left out here)
                var files = AttendanceTools.BuildDddFiles(ApplyFilters(AttendanceTools.Load(All, Q)), AttendanceTools.NightOnWorkDate);
                if (files.Count == 0) { TempData["Err"] = "There are no records currently displayed to export."; return Back(); }
                ActivityLog.Note(HttpContext, $"Folder: {folder}\nFiles: {string.Join(", ", files.Keys.OrderBy(k => k))}");
                AttendanceTools.SaveToFolder(files, folder);
                AttendanceTools.SetSetting("LastExportPath", folder);
                TempData["Msg"] = $"Successfully generated {files.Count} daily .ddd file(s) in {folder}";
            }
            catch (Exception ex) { TempData["Err"] = "Error exporting files: " + ex.Message; }
            return Back();
        }

        /// <summary>Admins only (AccessFilter): how the .ddd export writes overtime after midnight.</summary>
        public IActionResult OnPostNightFormat(bool on)
        {
            bool before = AttendanceTools.NightOnWorkDate;
            AttendanceTools.NightOnWorkDate = on;
            string Name(bool x) => x ? "on the work date as 24+ hours (01/12 28:01)" : "with its own date (02/12 04:01)";
            if (before == on) ActivityLog.Unchanged(HttpContext, "Already " + Name(on));
            else ActivityLog.Note(HttpContext, $"Overtime after midnight in the .ddd export: {Name(before)} → {Name(on)}");
            TempData["Msg"] = "The .ddd export now writes overtime after midnight " + Name(on) + ".";
            return Back();
        }

        private static string SaveText(byte[] bytes, string fileName) => UploadStash.SaveBytes(bytes, fileName);
    }
}
