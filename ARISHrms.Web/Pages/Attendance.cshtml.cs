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

        public List<DailyAttendance> Rows { get; private set; } = new List<DailyAttendance>();
        public int Total { get; private set; }
        public int Pages { get; private set; } = 1;
        public string ImportFolder { get; private set; }
        public List<FileInfo> FolderFiles { get; private set; } = new List<FileInfo>();
        public string ExportFolder { get; private set; }
        public string AuditToken { get; private set; }

        public void OnGet(string audit)
        {
            var all = AttendanceTools.Load(All, Q);
            Total = all.Count;
            Pages = Math.Max(1, (Total + PageSize - 1) / PageSize);
            P = Math.Min(Math.Max(1, P), Pages);
            Rows = all.Skip((P - 1) * PageSize).Take(PageSize).ToList();

            ImportFolder = AttendanceTools.GetSetting("LastImportPath");
            try { FolderFiles = AttendanceTools.PunchFilesIn(ImportFolder); } catch { }
            ExportFolder = AttendanceTools.GetSetting("LastExportPath");
            if (UploadStash.Find(audit) != null) AuditToken = audit;
        }

        public string ListUrl(int page, bool? all = null, string extra = null)
        {
            var parts = new List<string>();
            if (all ?? All) parts.Add("all=true");
            if (!string.IsNullOrWhiteSpace(Q)) parts.Add("q=" + Uri.EscapeDataString(Q));
            if (page > 1) parts.Add("p=" + page);
            if (!string.IsNullOrEmpty(extra)) parts.Add(extra);
            return "/Attendance" + (parts.Count > 0 ? "?" + string.Join("&", parts) : "");
        }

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

                AttendanceTools.ImportPunchFiles(paths);
                TempData["Msg"] = $"Punches imported and processed successfully! ({paths.Count} file(s))";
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

            try
            {
                AttendanceTools.ImportPunchFiles(paths);
                TempData["Msg"] = $"Punches imported and processed successfully! ({paths.Count} file(s))";
            }
            catch (Exception ex) { TempData["Err"] = "Error: " + ex.Message; }
            return Back();
        }

        public IActionResult OnPostImportFolderPath(string folder)
        {
            if (!Ui.IsAdmin(User)) { TempData["Err"] = "Only an admin can change the folder."; return Back(); }
            folder = (folder ?? "").Trim().Trim('"');
            if (folder.Length == 0 || !Directory.Exists(folder)) { TempData["Err"] = "That folder does not exist on the office PC."; return Back(); }
            AttendanceTools.SetSetting("LastImportPath", folder);
            TempData["Msg"] = "Import folder saved.";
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
                AttendanceTools.ClearPunches();
                TempData["Msg"] = "All old attendance data cleared!";
            }
            catch (Exception ex) { TempData["Err"] = "Error: " + ex.Message; }
            return LocalRedirect("/Attendance");
        }

        // ---------------- export final .ddd (the records this list shows, all pages) ----------------

        public IActionResult OnGetExportZip()
        {
            var files = AttendanceTools.BuildDddFiles(AttendanceTools.Load(All, Q));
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
                var files = AttendanceTools.BuildDddFiles(AttendanceTools.Load(All, Q));
                if (files.Count == 0) { TempData["Err"] = "There are no records currently displayed to export."; return Back(); }
                AttendanceTools.SaveToFolder(files, folder);
                AttendanceTools.SetSetting("LastExportPath", folder);
                TempData["Msg"] = $"Successfully generated {files.Count} daily .ddd file(s) in {folder}";
            }
            catch (Exception ex) { TempData["Err"] = "Error exporting files: " + ex.Message; }
            return Back();
        }

        private static string SaveText(byte[] bytes, string fileName) => UploadStash.SaveBytes(bytes, fileName);
    }
}
