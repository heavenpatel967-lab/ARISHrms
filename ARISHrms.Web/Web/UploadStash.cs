using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;

namespace ARISHrms.Web
{
    /// <summary>
    /// Keeps an uploaded file on the PC for a short time, so a "preview first, then confirm" import
    /// (phones, village visits) can use the same file twice. Files older than 2 hours are removed.
    /// </summary>
    public static class UploadStash
    {
        public const long MaxBytes = 25L * 1024 * 1024;
        private static readonly Regex TokenRx = new Regex("^[0-9A-F]{32}$");

        private static string Root
        {
            get
            {
                string r = Path.Combine(Path.GetTempPath(), "ARISHrmsWeb-uploads");
                Directory.CreateDirectory(r);
                return r;
            }
        }

        /// <summary>Saves the upload under a random token (the original file name is kept inside a token folder).</summary>
        public static string Save(IFormFile file, out string path)
        {
            Cleanup();
            if (file == null || file.Length == 0) throw new InvalidOperationException("Please choose a file.");
            if (file.Length > MaxBytes) throw new InvalidOperationException("The file is larger than 25 MB.");

            string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            string dir = Path.Combine(Root, token);
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, SafeName(file.FileName));
            using (var fs = new FileStream(path, FileMode.CreateNew))
                file.CopyTo(fs);
            return token;
        }

        /// <summary>Keeps a file made by the program (e.g. an audit CSV) for download.</summary>
        public static string SaveBytes(byte[] bytes, string fileName)
        {
            Cleanup();
            string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            string dir = Path.Combine(Root, token);
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, SafeName(fileName)), bytes);
            return token;
        }

        /// <summary>The file saved under the token, or null.</summary>
        public static string Find(string token)
        {
            if (token == null || !TokenRx.IsMatch(token)) return null;
            string dir = Path.Combine(Root, token);
            return Directory.Exists(dir) ? Directory.GetFiles(dir).FirstOrDefault() : null;
        }

        public static void Delete(string token)
        {
            if (token == null || !TokenRx.IsMatch(token)) return;
            try { Directory.Delete(Path.Combine(Root, token), true); } catch { }
        }

        /// <summary>Just the file name, without folders or characters Windows does not allow.</summary>
        public static string SafeName(string name)
        {
            name = Path.GetFileName((name ?? "").Replace('\\', '/').Split('/').Last());
            foreach (char c in Path.GetInvalidFileNameChars().Concat(new[] { ':', '*', '?', '"', '<', '>', '|' }))
                name = name.Replace(c, '_');
            name = name.Trim().TrimStart('.');
            if (name.Length == 0) name = "upload";
            if (name.Length > 120) name = name.Substring(name.Length - 120);
            return name;
        }

        private static void Cleanup()
        {
            try
            {
                foreach (var d in new DirectoryInfo(Root).GetDirectories())
                    if (d.CreationTimeUtc < DateTime.UtcNow.AddHours(-2))
                        try { d.Delete(true); } catch { }
            }
            catch { }
        }
    }
}
