using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ARISHrms.Data;
using Dapper;
using Microsoft.Data.Sqlite;

namespace ARISHrms.Web
{
    public class WebUser
    {
        public int Id { get; set; }
        public string UserName { get; set; } = "";
        public string PasswordHash { get; set; } = "";
        public string Salt { get; set; } = "";
        public int IsAdmin { get; set; }
        public string Stamp { get; set; } = "";
        public string CreatedAt { get; set; } = "";

        public bool Admin => IsAdmin == 1;
    }

    /// <summary>
    /// Web logins, kept in one new table (WebUsers) inside ArisHRMS.db. The desktop app does not use it.
    /// Passwords are stored as PBKDF2-SHA256 hashes with a random salt, never as plain text.
    /// </summary>
    public static class WebUserStore
    {
        public const string StampClaim = "aris:stamp";
        public const string AdminClaim = "aris:admin";
        private const int Iterations = 200_000;

        private static SqliteConnection Open()
        {
            var c = new SqliteConnection(DatabaseInitializer.ConnectionString);
            c.Open();
            return c;
        }

        public static void EnsureTable()
        {
            using var c = Open();
            c.Execute(@"
                CREATE TABLE IF NOT EXISTS WebUsers (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    UserName TEXT NOT NULL UNIQUE COLLATE NOCASE,
                    PasswordHash TEXT NOT NULL,
                    Salt TEXT NOT NULL,
                    IsAdmin INTEGER NOT NULL DEFAULT 0,
                    Stamp TEXT NOT NULL,
                    CreatedAt TEXT
                );");
        }

        public static int Count()
        {
            using var c = Open();
            return c.ExecuteScalar<int>("SELECT COUNT(*) FROM WebUsers");
        }

        public static List<WebUser> All()
        {
            using var c = Open();
            return c.Query<WebUser>("SELECT * FROM WebUsers ORDER BY UserName").ToList();
        }

        public static WebUser ById(int id)
        {
            using var c = Open();
            return c.QueryFirstOrDefault<WebUser>("SELECT * FROM WebUsers WHERE Id = @id", new { id });
        }

        private static WebUser ByName(string userName)
        {
            using var c = Open();
            return c.QueryFirstOrDefault<WebUser>("SELECT * FROM WebUsers WHERE UserName = @u", new { u = (userName ?? "").Trim() });
        }

        /// <summary>The user when the password is right, otherwise null.</summary>
        public static WebUser Verify(string userName, string password)
        {
            var u = ByName(userName);
            if (u == null || string.IsNullOrEmpty(password))
            {
                Hash(password ?? "", RandomNumberGenerator.GetBytes(16));   // same time whether or not the user exists
                return null;
            }
            byte[] expected = Convert.FromBase64String(u.PasswordHash);
            byte[] actual = Hash(password, Convert.FromBase64String(u.Salt));
            return CryptographicOperations.FixedTimeEquals(expected, actual) ? u : null;
        }

        public static bool IsValid(int id, string stamp)
        {
            if (string.IsNullOrEmpty(stamp)) return false;
            var u = ById(id);
            return u != null && string.Equals(u.Stamp, stamp, StringComparison.Ordinal);
        }

        /// <summary>Returns an error text, or null when the user was created.</summary>
        public static string Create(string userName, string password, bool admin)
        {
            userName = (userName ?? "").Trim();
            string err = CheckName(userName) ?? CheckPassword(password);
            if (err != null) return err;
            if (ByName(userName) != null) return "That user name already exists.";

            byte[] salt = RandomNumberGenerator.GetBytes(16);
            using var c = Open();
            c.Execute(@"INSERT INTO WebUsers (UserName, PasswordHash, Salt, IsAdmin, Stamp, CreatedAt)
                        VALUES (@u, @h, @s, @a, @st, @now)",
                new
                {
                    u = userName,
                    h = Convert.ToBase64String(Hash(password, salt)),
                    s = Convert.ToBase64String(salt),
                    a = admin ? 1 : 0,
                    st = NewStamp(),
                    now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                });
            return null;
        }

        /// <summary>New password; every existing sign-in of this user ends. Returns an error text or null.</summary>
        public static string SetPassword(int id, string password)
        {
            string err = CheckPassword(password);
            if (err != null) return err;
            byte[] salt = RandomNumberGenerator.GetBytes(16);
            using var c = Open();
            c.Execute("UPDATE WebUsers SET PasswordHash = @h, Salt = @s, Stamp = @st WHERE Id = @id",
                new { h = Convert.ToBase64String(Hash(password, salt)), s = Convert.ToBase64String(salt), st = NewStamp(), id });
            return null;
        }

        public static string Delete(int id, int currentUserId)
        {
            if (id == currentUserId) return "You cannot delete yourself.";
            var u = ById(id);
            if (u == null) return null;
            if (u.Admin && All().Count(x => x.Admin) <= 1) return "You cannot delete the last admin.";
            using var c = Open();
            c.Execute("DELETE FROM WebUsers WHERE Id = @id", new { id });
            return null;
        }

        private static string CheckName(string userName) =>
            Regex.IsMatch(userName, @"^[A-Za-z0-9._-]{3,30}$") ? null : "User name: 3 to 30 letters, numbers, dot, dash or underscore.";

        private static string CheckPassword(string password) =>
            !string.IsNullOrEmpty(password) && password.Length >= 8 ? null : "Password must be at least 8 characters.";

        private static byte[] Hash(string password, byte[] salt) =>
            Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);

        private static string NewStamp() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    }

    /// <summary>
    /// First start with no web users: a one-time code is written to SETUP-CODE.txt next to the program
    /// (and shown in its window). Only someone at the PC can read it, so only they can create the first admin.
    /// </summary>
    public static class SetupCode
    {
        public static string Current { get; private set; }
        public static string FilePath => Path.Combine(AppContext.BaseDirectory, "SETUP-CODE.txt");

        public static void CreateIfNoUsers()
        {
            if (WebUserStore.Count() > 0) { Clear(); return; }

            // keep the code that is already in the file: starting the program a second time (or as the service
            // while the window is still open) must not leave the file showing a code the running copy doesn't know
            Current = ReadFromFile() ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(4));
            File.WriteAllText(FilePath, "ARIS HRMS web - one-time setup code: " + Current + Environment.NewLine +
                                        "Open the web page, enter this code and create the first (admin) user." + Environment.NewLine);
            Console.WriteLine("No web users yet. One-time setup code: " + Current + "   (also saved in " + FilePath + ")");
        }

        public static bool Matches(string code)
        {
            if (Current == null || string.IsNullOrWhiteSpace(code)) return false;
            byte[] a = System.Text.Encoding.UTF8.GetBytes(Current);
            byte[] b = System.Text.Encoding.UTF8.GetBytes(Normalize(code));
            return CryptographicOperations.FixedTimeEquals(a, b);
        }

        /// <summary>Ignores spaces / dashes / letter case, and reads the letter O as the digit 0 (the code only has 0-9 and A-F).</summary>
        private static string Normalize(string code) =>
            new string((code ?? "").ToUpperInvariant().Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray()).Replace('O', '0');

        private static string ReadFromFile()
        {
            try
            {
                if (!File.Exists(FilePath)) return null;
                var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(FilePath), @"setup code:\s*([0-9A-F]{8})\b");
                return m.Success ? m.Groups[1].Value : null;
            }
            catch { return null; }
        }

        public static void Clear()
        {
            Current = null;
            try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch { }
        }
    }

    /// <summary>5 wrong passwords for a user name (or from one address) = 15 minutes locked.</summary>
    public static class LoginThrottle
    {
        private static readonly ConcurrentDictionary<string, (int fails, DateTime until)> State =
            new ConcurrentDictionary<string, (int, DateTime)>(StringComparer.OrdinalIgnoreCase);

        public static bool IsLocked(params string[] keys) =>
            keys.Any(k => k != null && State.TryGetValue(k, out var s) && s.until > DateTime.UtcNow);

        public static void Fail(params string[] keys)
        {
            foreach (var k in keys.Where(k => k != null))
                State.AddOrUpdate(k, (1, DateTime.MinValue), (_, s) =>
                {
                    int f = s.until > DateTime.MinValue && s.until <= DateTime.UtcNow ? 1 : s.fails + 1;
                    return (f, f >= 5 ? DateTime.UtcNow.AddMinutes(15) : DateTime.MinValue);
                });
        }

        public static void Success(params string[] keys)
        {
            foreach (var k in keys.Where(k => k != null)) State.TryRemove(k, out _);
        }
    }
}
