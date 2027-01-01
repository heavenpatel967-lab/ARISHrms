using System.Globalization;
using System.Security.Claims;
using ARISHrms.Data;
using Dapper;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;

namespace ARISHrms.Web
{
    public class ActivityEntry
    {
        public int Id { get; set; }
        public string At { get; set; } = "";              // yyyy-MM-dd HH:mm:ss, time on the office PC
        public int? UserId { get; set; }
        public string UserName { get; set; } = "";
        public string Screen { get; set; } = "";
        public string Action { get; set; } = "";
        public string EmpCode { get; set; }
        public string EmpName { get; set; }
        public string Details { get; set; }
        public string Outcome { get; set; } = ActivityLog.Done;
        public string Message { get; set; }
        public string RecordType { get; set; }
        public int? RecordId { get; set; }
        public string Ip { get; set; }

        public string AtDisplay =>
            DateTime.TryParseExact(At, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? d.ToString("dd-MMM-yyyy HH:mm:ss", CultureInfo.InvariantCulture) : At;
    }

    /// <summary>
    /// Who did what and when on the web version, for admins (menu → Activity log). One new table, WebActivity,
    /// inside ArisHRMS.db; the desktop app does not use it. AccessFilter writes one row for every change, every
    /// refused attempt and every download; the pages add the details (old value → new value) with Note().
    /// </summary>
    public static class ActivityLog
    {
        public const string Done = "Done";
        public const string Failed = "Failed";
        public const string Refused = "Refused";
        public const string Downloaded = "Downloaded";
        public const string NoChange = "No change";
        public const string SignInScreen = "Sign-in";
        public const string AddedRemark = "Added remark";
        public const string AddedLate = "Added late entry";

        private const string ItemKey = "aris.activity";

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
                CREATE TABLE IF NOT EXISTS WebActivity (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    At TEXT NOT NULL,
                    UserId INTEGER,
                    UserName TEXT NOT NULL,
                    Screen TEXT NOT NULL,
                    Action TEXT NOT NULL,
                    EmpCode TEXT,
                    EmpName TEXT,
                    Details TEXT,
                    Outcome TEXT NOT NULL,
                    Message TEXT,
                    RecordType TEXT,
                    RecordId INTEGER,
                    Ip TEXT
                );
                CREATE INDEX IF NOT EXISTS IX_WebActivity_At ON WebActivity (At);
                CREATE INDEX IF NOT EXISTS IX_WebActivity_Record ON WebActivity (RecordType, RecordId);");
        }

        // ---------------- what the page adds while it handles a request ----------------

        /// <summary>Collected during one request; AccessFilter writes it into the log row.</summary>
        public class Context
        {
            public List<string> Notes { get; } = new List<string>();
            public string EmpCode { get; set; }
            public string RecordType { get; set; }
            public int? RecordId { get; set; }
            public string Outcome { get; set; }
            public string Message { get; set; }
        }

        public static Context Current(HttpContext http)
        {
            if (http.Items[ItemKey] is Context c) return c;
            c = new Context();
            http.Items[ItemKey] = c;
            return c;
        }

        /// <summary>One line of what changed, e.g. "Phone: 98251 11165 → 99099 12345".</summary>
        public static void Note(HttpContext http, string line)
        {
            if (!string.IsNullOrWhiteSpace(line)) Current(http).Notes.Add(line.Trim());
        }

        /// <summary>The employee the change is about (otherwise the "code" of the request is used).</summary>
        public static void About(HttpContext http, string empCode) => Current(http).EmpCode = empCode;

        /// <summary>The row that was added, e.g. ("remark", 17), so the remark can show who added it.</summary>
        public static void Record(HttpContext http, string type, int id)
        {
            var c = Current(http);
            c.RecordType = type;
            c.RecordId = id;
        }

        /// <summary>For pages that show an error on the page itself instead of a message box.</summary>
        public static void Fail(HttpContext http, string message)
        {
            var c = Current(http);
            c.Outcome = Failed;
            c.Message = message;
        }

        /// <summary>The button did nothing (e.g. the tick was already removed from another phone).</summary>
        public static void Unchanged(HttpContext http, string message)
        {
            var c = Current(http);
            c.Outcome = NoChange;
            c.Message = message;
        }

        /// <summary>A value read only for the log: if reading it fails, the user's change still goes ahead.</summary>
        public static string Safe(Func<string> read)
        {
            try { return read(); }
            catch { return "?"; }
        }

        /// <summary>"Phone: old → new" for every field that changed.</summary>
        public static List<string> Changes(params (string field, string before, string after)[] fields)
        {
            static string Show(string s) => string.IsNullOrWhiteSpace(s) ? "(empty)" : s.Trim();
            return fields.Where(f => (f.before ?? "").Trim() != (f.after ?? "").Trim())
                         .Select(f => $"{f.field}: {Show(f.before)} → {Show(f.after)}")
                         .ToList();
        }

        // ---------------- writing ----------------

        /// <summary>Saves one row. Never stops the user's work: a problem with the log is only written to the console.</summary>
        public static void Write(ActivityEntry e)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(e.At)) e.At = Now();
                if (e.EmpCode != null && e.EmpName == null)
                {
                    try { e.EmpName = AppData.FindEmployee(e.EmpCode)?.FullName; } catch { }
                }
                using var c = Open();
                c.Execute(@"INSERT INTO WebActivity (At, UserId, UserName, Screen, Action, EmpCode, EmpName, Details, Outcome, Message, RecordType, RecordId, Ip)
                            VALUES (@At, @UserId, @UserName, @Screen, @Action, @EmpCode, @EmpName, @Details, @Outcome, @Message, @RecordType, @RecordId, @Ip)", e);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Could not write the activity log: " + ex.Message);
            }
        }

        /// <summary>A row for the signed-in user of this request.</summary>
        public static ActivityEntry For(HttpContext http, string screen, string action)
        {
            var user = http.User;
            int.TryParse(user?.FindFirst(ClaimTypes.NameIdentifier)?.Value, out int id);
            return new ActivityEntry
            {
                UserId = id > 0 ? id : (int?)null,
                UserName = user?.Identity?.Name ?? "",
                Screen = screen ?? "",
                Action = action ?? "",
                Ip = http.Connection.RemoteIpAddress?.ToString()
            };
        }

        /// <summary>
        /// Sign-in, wrong password, lock-out, first admin created (written by those pages themselves).
        /// The user is the one the typed name belongs to; text that is not a user name is never stored
        /// (it could be a password typed into the wrong box).
        /// </summary>
        public static void SignIn(HttpContext http, WebUser user, string action, string outcome, string message = null)
        {
            if (outcome == Refused && !UnderSignInCap()) return;
            Write(new ActivityEntry
            {
                UserId = user?.Id,
                UserName = user?.UserName ?? "(unknown user name)",
                Screen = SignInScreen,
                Action = action,
                Outcome = outcome,
                Message = message,
                Ip = http.Connection.RemoteIpAddress?.ToString()
            });
        }

        // the site is on the internet: failed sign-ins are logged at most 100 an hour, so nobody can fill the database
        private const int SignInCapPerHour = 100;
        private static readonly object CapGate = new object();
        private static DateTime _capHour;
        private static int _capCount;

        private static bool UnderSignInCap()
        {
            lock (CapGate)
            {
                var hour = DateTime.Now.Date.AddHours(DateTime.Now.Hour);
                if (hour != _capHour) { _capHour = hour; _capCount = 0; }
                _capCount++;
                if (_capCount == SignInCapPerHour + 1)
                    Write(new ActivityEntry
                    {
                        UserName = "(unknown user name)", Screen = SignInScreen, Action = "Too many failed sign-ins",
                        Outcome = Refused, Message = $"More than {SignInCapPerHour} failed sign-ins this hour; the rest of this hour's are not logged"
                    });
                return _capCount <= SignInCapPerHour;
            }
        }

        public static string Now() => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

        /// <summary>What was sent, when the page did not describe the change itself. Passwords are never written.</summary>
        public static string Summarize(HttpRequest req)
        {
            var parts = new List<string>();
            static bool Hidden(string key)
            {
                string k = (key ?? "").ToLowerInvariant();
                return k.StartsWith("__") || k.Contains("password") || k == "current" || k == "confirm" || k == "returnurl"
                       || k == "token" || k == "key" || k == "handler";
            }
            static string Cut(string v) => v.Length > 200 ? v.Substring(0, 200) + "…" : v;

            if (req.HasFormContentType)
            {
                foreach (var kv in req.Form)
                    if (!Hidden(kv.Key)) parts.Add($"{kv.Key}: {Cut(string.Join(", ", kv.Value.ToArray()))}");
                foreach (var f in req.Form.Files)
                    parts.Add($"file: {f.FileName} ({Math.Max(1, f.Length / 1024)} KB)");
            }
            foreach (var kv in req.Query)
                if (!Hidden(kv.Key)) parts.Add($"{kv.Key}: {Cut(kv.Value.ToString())}");
            return parts.Count == 0 ? null : string.Join("\n", parts);
        }

        // ---------------- reading (Activity log screen) ----------------

        public class Filter
        {
            public string From { get; set; }      // yyyy-MM-dd
            public string To { get; set; }
            public string User { get; set; }
            public string Screen { get; set; }
            public string Show { get; set; }      // "", "changes", "refused", "downloads", "signins"
            public string Q { get; set; }
        }

        private static (string where, object args) Where(Filter f)
        {
            var w = new List<string>();
            if (!string.IsNullOrWhiteSpace(f.From)) w.Add("At >= @from");
            if (!string.IsNullOrWhiteSpace(f.To)) w.Add("At <= @to");
            if (!string.IsNullOrWhiteSpace(f.User)) w.Add("UserName = @user");
            if (!string.IsNullOrWhiteSpace(f.Screen)) w.Add("Screen = @screen");
            switch (f.Show)
            {
                case "changes": w.Add("Outcome IN ('Done', 'Failed') AND Screen <> 'Sign-in'"); break;
                case "refused": w.Add("Outcome = 'Refused'"); break;
                case "downloads": w.Add("Outcome = 'Downloaded'"); break;
                case "signins": w.Add("Screen = 'Sign-in'"); break;
            }
            if (!string.IsNullOrWhiteSpace(f.Q))
                w.Add("(EmpCode LIKE @q OR EmpName LIKE @q OR Action LIKE @q OR Details LIKE @q OR Message LIKE @q OR UserName LIKE @q)");
            return (w.Count == 0 ? "" : "WHERE " + string.Join(" AND ", w),
                new
                {
                    from = (f.From ?? "").Trim() + " 00:00:00",
                    to = (f.To ?? "").Trim() + " 23:59:59",
                    user = (f.User ?? "").Trim(),
                    screen = (f.Screen ?? "").Trim(),
                    q = "%" + (f.Q ?? "").Trim() + "%"
                });
        }

        /// <summary>Newest first.</summary>
        public static List<ActivityEntry> Search(Filter f, int skip, int take, out int total)
        {
            var (where, args) = Where(f);
            using var c = Open();
            total = c.ExecuteScalar<int>($"SELECT COUNT(*) FROM WebActivity {where}", args);
            return c.Query<ActivityEntry>($"SELECT * FROM WebActivity {where} ORDER BY Id DESC LIMIT {take} OFFSET {skip}", args).ToList();
        }

        /// <summary>Web users that appear in the log (also ones deleted since).</summary>
        public static List<string> UserNames()
        {
            using var c = Open();
            return c.Query<string>("SELECT DISTINCT UserName FROM WebActivity WHERE UserId IS NOT NULL ORDER BY UserName COLLATE NOCASE").ToList();
        }

        public static List<string> Screens()
        {
            using var c = Open();
            return c.Query<string>("SELECT DISTINCT Screen FROM WebActivity ORDER BY Screen").ToList();
        }

        /// <summary>Who added each remark on the web (remarks added on the PC, or before this log existed, are missing).</summary>
        public static Dictionary<int, ActivityEntry> RemarkAuthors(IEnumerable<int> remarkIds) => AddedBy("remark", AddedRemark, remarkIds);

        /// <summary>Who added each late entry.</summary>
        public static Dictionary<int, ActivityEntry> LateAuthors(IEnumerable<int> lateIds) => AddedBy("late", AddedLate, lateIds);

        private static Dictionary<int, ActivityEntry> AddedBy(string recordType, string action, IEnumerable<int> recordIds)
        {
            var ids = (recordIds ?? Enumerable.Empty<int>()).Distinct().ToList();
            var result = new Dictionary<int, ActivityEntry>();
            if (ids.Count == 0) return result;
            try
            {
                using var c = Open();
                foreach (var e in c.Query<ActivityEntry>(
                    "SELECT * FROM WebActivity WHERE RecordType = @t AND Action = @a AND Outcome = 'Done' AND RecordId IN @ids ORDER BY Id",
                    new { t = recordType, a = action, ids }))
                {
                    if (e.RecordId.HasValue && !result.ContainsKey(e.RecordId.Value)) result[e.RecordId.Value] = e;
                }
            }
            catch (Exception ex) { Console.Error.WriteLine("Could not read the activity log: " + ex.Message); }
            return result;
        }
    }
}
