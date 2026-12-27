using ARISHrms.Models;
using ARISHrms.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.StaticFiles;

namespace ARISHrms.Web.Pages
{
    /// <summary>Document Manager - upload (also straight from the phone camera), download, delete.</summary>
    [RequestFormLimits(MultipartBodyLengthLimit = 30L * 1024 * 1024)]
    [RequestSizeLimit(30L * 1024 * 1024)]
    public class DocumentsModel : PageModel
    {
        public static readonly string[] Categories = { "Aadhar Card", "PAN Card", "Bank Passbook / Cheque", "Passport Photo", "Joining Letter", "Other" };

        public Employee Emp { get; private set; }
        public List<EmployeeDocument> Docs { get; private set; } = new List<EmployeeDocument>();
        public List<EmployeeDocument> Expiring { get; private set; } = new List<EmployeeDocument>();

        public IActionResult OnGet(string code)
        {
            try { Expiring = DocumentService.GetExpiringDocuments(30); } catch { }
            if (string.IsNullOrWhiteSpace(code)) return Page();
            Emp = AppData.FindEmployee(code);
            if (Emp == null) { TempData["Err"] = "Employee not found."; return LocalRedirect("/Employees?go=documents"); }
            try { Docs = DocumentService.GetEmployeeDocuments(Emp.EmpCode); }
            catch (Exception ex) { TempData["Err"] = "Error loading documents: " + ex.Message; }
            return Page();
        }

        private IActionResult Back(string code) => LocalRedirect("/Documents/" + Uri.EscapeDataString(code ?? ""));

        public IActionResult OnPostUpload(string code, string category, string name, string expiry, IFormFile file)
        {
            var e = AppData.FindEmployee(code);
            if (e == null) { TempData["Err"] = "Please select an employee first."; return LocalRedirect("/Employees?go=documents"); }
            if (file == null || file.Length == 0) { TempData["Err"] = "Please choose a file first."; return Back(e.EmpCode); }

            string token = null;
            try
            {
                token = UploadStash.Save(file, out string path);
                string cat = Categories.Contains(category) ? category : "Other";
                string docName = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(path) : name.Trim();
                if (docName.Length > 120) docName = docName.Substring(0, 120);
                var exp = AppData.ParseDate(expiry);
                ActivityLog.Note(HttpContext, $"{cat}: {docName} (file {file.FileName}, {Size(file.Length)})" + (exp.HasValue ? $", expires {Ui.Date(exp.Value)}" : ""));
                int id = DocumentService.UploadDocument(e.EmpCode, cat, docName, path, exp);
                ActivityLog.Record(HttpContext, "document", id);
                TempData["Msg"] = $"Document uploaded successfully (ID: {id}).";
            }
            catch (Exception ex) { TempData["Err"] = "Error saving document: " + ex.Message; }
            finally { UploadStash.Delete(token); }
            return Back(e.EmpCode);
        }

        public IActionResult OnGetDownload(string code, int id)
        {
            var e = AppData.FindEmployee(code);
            var doc = e == null ? null : DocumentService.GetEmployeeDocuments(e.EmpCode).FirstOrDefault(d => d.Id == id);
            if (doc == null || string.IsNullOrEmpty(doc.FilePath) || !System.IO.File.Exists(doc.FilePath))
            {
                TempData["Err"] = "Document file not found.";
                return Back(code);
            }

            ActivityLog.Note(HttpContext, $"{doc.DocCategory}: {doc.DocName}");
            ActivityLog.Record(HttpContext, "document", doc.Id);
            string ext = Path.GetExtension(doc.FilePath);
            string name = UploadStash.SafeName((doc.DocName ?? "document") + ext);
            if (!new FileExtensionContentTypeProvider().TryGetContentType(name, out string type)) type = "application/octet-stream";
            // always as a download, so an uploaded web page can never run inside this site
            return PhysicalFile(doc.FilePath, type, name);
        }

        public IActionResult OnPostDelete(string code, int id)
        {
            var e = AppData.FindEmployee(code);
            if (e == null) return LocalRedirect("/Documents");
            try
            {
                var doc = DocumentService.GetEmployeeDocuments(e.EmpCode).FirstOrDefault(d => d.Id == id);
                if (doc != null)
                {
                    ActivityLog.Note(HttpContext, $"{doc.DocCategory}: {doc.DocName} (uploaded {Ui.Date(doc.UploadDate)}, {Size(doc.FileSize)})");
                    ActivityLog.Record(HttpContext, "document", id);
                }
                if (doc != null && DocumentService.DeleteDocument(id))
                    TempData["Msg"] = "Document deleted successfully.";
                else TempData["Err"] = "Document not found.";
            }
            catch (Exception ex) { TempData["Err"] = "Error deleting document: " + ex.Message; }
            return Back(e.EmpCode);
        }

        public static string Size(long bytes) =>
            bytes >= 1024 * 1024 ? $"{bytes / 1024.0 / 1024.0:0.0} MB" : $"{Math.Max(1, bytes / 1024)} KB";
    }
}
