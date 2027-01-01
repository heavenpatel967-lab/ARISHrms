using System.Collections.Concurrent;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ARISHrms.Data;
using Dapper;
using Microsoft.AspNetCore.Authentication.Cookies;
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
        /// <summary>Screens and changes this user may use, e.g. "advances,advances.edit" (see Access). Not used for admins.</summary>
        public string Access { get; set; } = "";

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
                    CreatedAt TEXT,
                    Access TEXT
                );");

            // Before access lists, every user could change everything except the admin screens.
            // Those users keep exactly that until an admin changes it on the Web users screen.
            bool hasAccess = c.Query<string>("SELECT name FROM pragma_table_info('WebUsers')")
                              .Any(n => string.Equals(n, "Access", StringComparison.OrdinalIgnoreCase));
            if (!hasAccess)
            {
                using var tx = c.BeginTransaction();
                c.Execute("ALTER TABLE WebUsers ADD COLUMN Access TEXT", transaction: tx);
                c.Execute("UPDATE WebUsers SET Access = @all WHERE IsAdmin = 0", new { all = string.Join(",", ARISHrms.Web.Access.AllKeys) }, tx);
                tx.Commit();
            }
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

        /// <summary>The user with this name (any letter case), or null - for the sign-in log only.</summary>
        public static WebUser FindByName(string userName) => string.IsNullOrWhiteSpace(userName) ? null : ByName(userName);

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

        /// <summary>The user of a sign-in cookie, or null when that user was deleted or the password changed since.</summary>
        public static WebUser ForCookie(int id, string stamp)
        {
            if (string.IsNullOrEmpty(stamp)) return null;
            var u = ById(id);
            return u != null && string.Equals(u.Stamp, stamp, StringComparison.Ordinal) ? u : null;
        }

        /// <summary>What the sign-in cookie holds. Program.cs renews it when an admin changes the user's access.</summary>
        public static ClaimsPrincipal Principal(WebUser user)
        {
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Name, user.UserName),
                new Claim(StampClaim, user.Stamp),
                new Claim(AdminClaim, user.Admin ? "1" : "0"),
                new Claim(ARISHrms.Web.Access.Claim, user.Access ?? "")
            };
            return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
        }

        /// <summary>Returns an error text, or null when the user was created.</summary>
        public static string Create(string userName, string password, bool admin, IEnumerable<string> access = null)
        {
            userName = (userName ?? "").Trim();
            string err = CheckName(userName) ?? CheckPassword(password);
            if (err != null) return err;
            if (ByName(userName) != null) return "That user name already exists.";

            byte[] salt = RandomNumberGenerator.GetBytes(16);
            using var c = Open();
            c.Execute(@"INSERT INTO WebUsers (UserName, PasswordHash, Salt, IsAdmin, Stamp, CreatedAt, Access)
                        VALUES (@u, @h, @s, @a, @st, @now, @acc)",
                new
                {
                    u = userName,
                    h = Convert.ToBase64String(Hash(password, salt)),
                    s = Convert.ToBase64String(salt),
                    a = admin ? 1 : 0,
                    st = NewStamp(),
                    now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    acc = ARISHrms.Web.Access.Normalize(access)
                });
            return null;
        }

        /// <summary>Admin on / off and the screens and changes a user may use. Returns an error text or null.</summary>
        public static string SetAccess(int id, bool admin, IEnumerable<string> access, int currentUserId)
        {
            var u = ById(id);
            if (u == null) return "User not found.";
            if (id == currentUserId) return "You cannot change your own access.";
            using var c = Open();
            // one statement, so two admins taking admin away from each other at the same moment can't leave none
            int n = c.Execute(@"UPDATE WebUsers SET IsAdmin = @a, Access = @acc
                                WHERE Id = @id AND (@a = 1 OR IsAdmin = 0 OR (SELECT COUNT(*) FROM WebUsers WHERE IsAdmin = 1 AND Id <> @id) > 0)",
                new { a = admin ? 1 : 0, acc = ARISHrms.Web.Access.Normalize(access), id });
            return n == 1 ? null : "You cannot take admin away from the last admin.";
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
