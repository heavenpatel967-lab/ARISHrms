using System.Globalization;
using System.IO.Compression;
using System.Text;
using ARISHrms.Data;
using ARISHrms.Models;
using ARISHrms.Services;
using Dapper;
using Microsoft.Data.Sqlite;

namespace ARISHrms.Web
{
    /// <summary>
    /// The Attendance &amp; Punches buttons of the desktop app (VIEWS/AttendanceView.xaml.cs), moved out of the
    /// window so the phone version runs exactly the same rules. Keep the two in step when a rule changes.
    /// </summary>
    public static class AttendanceTools
    {
        private static SqliteConnection Open()
        {
            var c = new SqliteConnection(DatabaseInitializer.ConnectionString);
            c.Open();
            return c;
        }

        // ---------------- settings in AppSettings ----------------

        public static string GetSetting(string key)
        {
            try
            {
                using var c = Open();
                return c.QueryFirstOrDefault<string>("SELECT SettingValue FROM AppSettings WHERE SettingKey = @k", new { k = key });
            }
            catch { return null; }
        }

        public static void SetSetting(string key, string value)
        {
            using var c = Open();
            c.Execute("INSERT OR REPLACE INTO AppSettings (SettingKey, SettingValue) VALUES (@k, @v)", new { k = key, v = value });
        }

        // ---------------- list ----------------

        /// <summary>Same query as the desktop grid: exceptions only (or everything), newest date first.</summary>
        public static List<DailyAttendance> Load(bool showAll, string search)
        {
            var conditions = new List<string>();
            if (!showAll) conditions.Add("d.IsException = 1");
            if (!string.IsNullOrWhiteSpace(search))
                conditions.Add("(d.EmpCode LIKE @Search OR e.CardNo LIKE @Search OR e.FullName LIKE @Search)");
            string where = conditions.Count > 0 ? "WHERE " + string.Join(" AND ", conditions) : "";

            using var c = Open();
            return c.Query<DailyAttendance>($@"
                SELECT d.*, e.FullName, e.CardNo, e.Department, e.Category, e.Shift
                FROM DailyAttendance d
                LEFT JOIN Employees e ON d.EmpCode = e.EmpCode
                {where}
                ORDER BY d.WorkDate DESC, d.EmpCode ASC", new { Search = $"%{(search ?? "").Trim()}%" }).ToList();
        }

        public static List<DailyAttendance> ByIds(IEnumerable<int> ids)
        {
            var list = ids.Distinct().ToList();
            if (list.Count == 0) return new List<DailyAttendance>();
            using var c = Open();
            return c.Query<DailyAttendance>(@"
                SELECT d.*, e.FullName, e.CardNo, e.Department, e.Category, e.Shift
                FROM DailyAttendance d
                LEFT JOIN Employees e ON d.EmpCode = e.EmpCode
                WHERE d.Id IN @ids", new { ids = list }).ToList();
        }

        // ---------------- 1. import punches (.ddd / .ren) ----------------

        /// <summary>Each file is added to the raw punches, then all punches are processed again (desktop: "1. Import").</summary>
        public static AttendanceProcessorService.ProcessResult ImportPunchFiles(IEnumerable<string> paths)
        {
            foreach (var p in paths) PunchParserService.ParseAndSaveFile(p);
            return AttendanceProcessorService.ProcessRawPunches();
        }

        /// <summary>Attendance records now, and how many of them are exceptions.</summary>
        public static (int records, int exceptions) CountRecords()
        {
            using var c = Open();
            return (c.ExecuteScalar<int>("SELECT COUNT(*) FROM DailyAttendance"),
                    c.ExecuteScalar<int>("SELECT COUNT(*) FROM DailyAttendance WHERE IsException = 1"));
        }

        /// <summary>.ddd / .ren files in a folder on this PC, newest first.</summary>
        public static List<FileInfo> PunchFilesIn(string folder, int max = 60)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return new List<FileInfo>();
            var di = new DirectoryInfo(folder);
            return di.EnumerateFiles("*.*", SearchOption.TopDirectoryOnly)
                .Where(f => f.Extension.Equals(".ddd", StringComparison.OrdinalIgnoreCase) || f.Extension.Equals(".ren", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Take(max)
                .ToList();
        }

        // ---------------- clear ----------------

        public static void ClearPunches()
        {
            using var c = Open();
            c.Execute("DELETE FROM RawPunches; DELETE FROM DailyAttendance;");
        }

        /// <summary>How many rows Clear Punches would delete (for the activity log).</summary>
        public static (int daily, int raw) CountPunches()
        {
            using var c = Open();
            return (c.ExecuteScalar<int>("SELECT COUNT(*) FROM DailyAttendance"), c.ExecuteScalar<int>("SELECT COUNT(*) FROM RawPunches"));
        }

        // ---------------- batch edit ----------------

        /// <summary>"HH:mm" on the work date; before 06:00 counts as the next day (night shift). Null when blank or unreadable.</summary>
        public static DateTime? ParseTime(DateTime baseDate, string timeStr)
        {
            if (string.IsNullOrWhiteSpace(timeStr)) return null;
            try
            {
                var parts = timeStr.Trim().Split(':');
                int hour = int.Parse(parts[0], CultureInfo.InvariantCulture);
                int minute = int.Parse(parts[1], CultureInfo.InvariantCulture);
                DateTime d = hour < 6 ? baseDate.Date.AddDays(1) : baseDate.Date;
                return new DateTime(d.Year, d.Month, d.Day, hour, minute, 0);
            }
            catch { return null; }
        }

        /// <summary>
        /// Same as "Edit Selected": a blank box keeps the old punch when keepBlank is on, otherwise clears it.
        /// The rows stop being exceptions. Returns how many rows were saved.
        /// </summary>
        public static int BatchEdit(List<DailyAttendance> rows, string[] times, bool keepBlank)
        {
            string T(int i) => times != null && i < times.Length ? (times[i] ?? "").Trim() : "";
            DateTime? Pick(DailyAttendance r, int i, DateTime? old) =>
                string.IsNullOrWhiteSpace(T(i)) && keepBlank ? old : ParseTime(r.WorkDate, T(i));

            using var c = Open();
            using var tx = c.BeginTransaction();
            int n = 0;
            foreach (var r in rows)
            {
                c.Execute(@"UPDATE DailyAttendance
                            SET PunchIn = @In, LunchOut = @LOut, LunchIn = @LIn, PunchOut = @Out,
                                Punch5 = @P5, Punch6 = @P6, Punch7 = @P7, Punch8 = @P8, IsException = 0
                            WHERE Id = @Id",
                    new
                    {
                        In = Pick(r, 0, r.PunchIn),
                        LOut = Pick(r, 1, r.LunchOut),
                        LIn = Pick(r, 2, r.LunchIn),
                        Out = Pick(r, 3, r.PunchOut),
                        P5 = Pick(r, 4, r.Punch5),
                        P6 = Pick(r, 5, r.Punch6),
                        P7 = Pick(r, 6, r.Punch7),
                        P8 = Pick(r, 7, r.Punch8),
                        r.Id
                    }, tx);
                n++;
            }
            tx.Commit();
            return n;
        }

        // ---------------- auto-fill OUTs (smart auto-correct) ----------------

        public class AutoCorrectResult
        {
            public int Fixed;
            public List<string> AuditLines = new List<string>();     // header + one line per changed record (old punches)
            public byte[] AuditCsv => Encoding.UTF8.GetBytes(string.Join("\r\n", AuditLines) + "\r\n");
        }

        /// <summary>Exactly the desktop "Auto-Fill OUTs" rules.</summary>
        public static AutoCorrectResult AutoCorrect()
        {
            var result = new AutoCorrectResult();
            using var connection = Open();
            var autoFillEmps = connection.Query<string>("SELECT EmpCode FROM SpecialRules WHERE RuleType = 'AutoFillAll'").ToList();

            var allRecords = connection.Query<DailyAttendance>(@"
                SELECT d.*, e.Shift, e.Category, e.Department, e.FullName
                FROM DailyAttendance d
                LEFT JOIN Employees e ON d.EmpCode = e.EmpCode").ToList();

            result.AuditLines.Add("Emp Code,Employee Name,Category,Shift,Date,Old In,Old L-Out,Old L-In,Old Out,Old P5,Old P6,Old P7,Old P8");
            string FormatTime(DateTime? t) => t?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "";

            using var tx = connection.BeginTransaction();
            foreach (var record in allRecords)
            {
                var rawP = new List<DateTime>();
                if (record.PunchIn.HasValue) rawP.Add(record.PunchIn.Value);
                if (record.LunchOut.HasValue) rawP.Add(record.LunchOut.Value);
                if (record.LunchIn.HasValue) rawP.Add(record.LunchIn.Value);
                if (record.PunchOut.HasValue) rawP.Add(record.PunchOut.Value);
                if (record.Punch5.HasValue) rawP.Add(record.Punch5.Value);
                if (record.Punch6.HasValue) rawP.Add(record.Punch6.Value);
                if (record.Punch7.HasValue) rawP.Add(record.Punch7.Value);
                if (record.Punch8.HasValue) rawP.Add(record.Punch8.Value);
                rawP.Sort();

                string originalStateCsv = $"{record.EmpCode},{record.FullName?.Replace(",", " ")},{record.Category},{record.Shift},{record.WorkDate.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)}," +
                                          $"{FormatTime(record.PunchIn)},{FormatTime(record.LunchOut)},{FormatTime(record.LunchIn)},{FormatTime(record.PunchOut)}," +
                                          $"{FormatTime(record.Punch5)},{FormatTime(record.Punch6)},{FormatTime(record.Punch7)},{FormatTime(record.Punch8)}";

                var p = new List<DateTime>();
                foreach (var time in rawP) { if (!p.Any() || (time - p.Last()).TotalMinutes > 5) { p.Add(time); } }

                int endHour = 17;
                if (record.Shift == "B") { endHour = 19; }
                else if (record.Shift == "D" || record.Shift == "E") { endHour = 18; }

                DateTime stdIn = record.WorkDate.AddHours(8).AddMinutes(30);
                if (record.Shift == "E") { stdIn = record.WorkDate.AddHours(9); }

                DateTime stdLOut = record.WorkDate.AddHours(12).AddMinutes(30);
                DateTime stdLIn = record.WorkDate.AddHours(13);
                DateTime baseStdOut = record.WorkDate.AddHours(endHour);
                DateTime targetStdOut = baseStdOut;

                var peers = allRecords.Where(r => r.WorkDate == record.WorkDate && r.Category == record.Category && r.Shift == record.Shift && !r.IsException).ToList();
                if (peers.Any())
                {
                    var maxOutHour = peers.Max(r =>
                    {
                        if (r.Punch8.HasValue) return r.Punch8.Value.Date == r.WorkDate.Date ? r.Punch8.Value.TimeOfDay.TotalHours : 0;
                        if (r.PunchOut.HasValue) return r.PunchOut.Value.Date == r.WorkDate.Date ? r.PunchOut.Value.TimeOfDay.TotalHours : 0;
                        if (r.LunchOut.HasValue && !r.PunchOut.HasValue) return r.LunchOut.Value.Date == r.WorkDate.Date ? r.LunchOut.Value.TimeOfDay.TotalHours : 0;
                        return 0;
                    });

                    if (maxOutHour >= 18.5 && maxOutHour < 20) { targetStdOut = record.WorkDate.AddHours(19); }
                    else if (maxOutHour >= 17.5 && maxOutHour < 18.5) { targetStdOut = record.WorkDate.AddHours(18); }
                    else if (maxOutHour >= 16.5 && maxOutHour < 17.5) { targetStdOut = record.WorkDate.AddHours(17); }
                }

                // time since the start of the work date: a punch after midnight (overtime until 04:00) is 28:00,
                // so it counts as night work and as an "out", never as an early (casting) start
                TimeSpan T(DateTime x) => x - record.WorkDate.Date;

                bool isModified = false;
                bool hasEarlyCastingPunch = p.Any(x => T(x) >= new TimeSpan(4, 0, 0) && T(x) <= new TimeSpan(7, 45, 0));
                bool hasNightPunches = p.Any(x => T(x) < new TimeSpan(6, 0, 0) || T(x) > new TimeSpan(21, 30, 0));
                bool isSkippedLunch = p.Count == 2 && T(p[0]) < new TimeSpan(11, 0, 0) && T(p[1]) >= new TimeSpan(14, 30, 0);

                if (hasEarlyCastingPunch)
                {
                    p.Clear();
                    p.Add(record.WorkDate.AddHours(8).AddMinutes(30));
                    p.Add(record.WorkDate.AddHours(12).AddMinutes(30));
                    p.Add(record.WorkDate.AddHours(13));
                    p.Add(record.WorkDate.AddHours(19));
                    isModified = true;
                }
                else if (autoFillEmps.Contains(record.EmpCode))
                {
                    if (p.Count != 4 || p.Last() != record.WorkDate.AddHours(19))
                    {
                        p.Clear();
                        p.Add(stdIn); p.Add(stdLOut); p.Add(stdLIn); p.Add(record.WorkDate.AddHours(19));
                        isModified = true;
                    }
                }
                else if (p.Count > 4 && !hasNightPunches)
                {
                    p.Clear();
                    p.Add(stdIn); p.Add(stdLOut); p.Add(stdLIn); p.Add(targetStdOut);
                    isModified = true;
                }
                else if (p.Count < 4 && (record.IsException || isSkippedLunch))
                {
                    bool hasIn = p.Any(x => T(x) < new TimeSpan(11, 0, 0));
                    bool hasLOut = p.Any(x => T(x) >= new TimeSpan(11, 0, 0) && T(x) <= new TimeSpan(12, 45, 0));
                    bool hasLIn = p.Any(x => T(x) > new TimeSpan(12, 45, 0) && T(x) < new TimeSpan(15, 0, 0));
                    bool hasOut = p.Any(x => T(x) >= new TimeSpan(15, 0, 0));

                    if (!hasOut && p.Count < 4) p.Add(targetStdOut);
                    if (!hasLIn && p.Count < 4) p.Add(stdLIn);
                    if (!hasLOut && p.Count < 4) p.Add(stdLOut);
                    if (!hasIn && p.Count < 4) p.Add(stdIn);
                    p.Sort();
                    isModified = true;
                }

                if (p.Any() && !hasNightPunches)
                {
                    DateTime lastPunch = p.Last();
                    if (lastPunch >= baseStdOut.AddMinutes(-45) && lastPunch < baseStdOut)
                    {
                        p[p.Count - 1] = baseStdOut;
                        isModified = true;
                    }
                    else if (lastPunch >= targetStdOut.AddMinutes(-45) && lastPunch < targetStdOut)
                    {
                        p[p.Count - 1] = targetStdOut;
                        isModified = true;
                    }
                }

                if (isModified || record.IsException)
                {
                    if (isModified) result.AuditLines.Add(originalStateCsv);

                    record.PunchIn = p.Count > 0 ? p[0] : (DateTime?)null;
                    record.LunchOut = p.Count > 1 ? p[1] : (DateTime?)null;
                    record.LunchIn = p.Count > 2 ? p[2] : (DateTime?)null;
                    record.PunchOut = p.Count > 3 ? p[3] : (DateTime?)null;

                    if (p.Count <= 4)
                    {
                        record.Punch5 = null; record.Punch6 = null; record.Punch7 = null; record.Punch8 = null;
                    }
                    else
                    {
                        record.Punch5 = p.Count > 4 ? p[4] : (DateTime?)null;
                        record.Punch6 = p.Count > 5 ? p[5] : (DateTime?)null;
                        record.Punch7 = p.Count > 6 ? p[6] : (DateTime?)null;
                        record.Punch8 = p.Count > 7 ? p[7] : (DateTime?)null;
                    }

                    record.IsException = false;
                    connection.Execute(
                        "UPDATE DailyAttendance SET PunchIn = @PunchIn, LunchOut = @LunchOut, LunchIn = @LunchIn, PunchOut = @PunchOut, Punch5 = @Punch5, Punch6 = @Punch6, Punch7 = @Punch7, Punch8 = @Punch8, IsException = @IsException WHERE EmpCode = @EmpCode AND WorkDate = @WorkDate",
                        new
                        {
                            record.PunchIn, record.LunchOut, record.LunchIn, record.PunchOut,
                            record.Punch5, record.Punch6, record.Punch7, record.Punch8,
                            record.IsException, record.EmpCode, record.WorkDate
                        }, tx);
                    result.Fixed++;
                }
            }
            tx.Commit();
            return result;
        }

        // ---------------- export final .ddd ----------------

        /// <summary>
        /// Setting for the .ddd export: a punch after midnight (overtime until 04:01 on the record of 01/12) is written on
        /// the work date with the hours counted on from 24 ("011226012801" = 01/12, 28:01), so payroll software that files
        /// each punch under the date on its line keeps it with 01/12. Off = the punch keeps its own date ("021226010401").
        /// </summary>
        public static bool NightOnWorkDate
        {
            get => GetSetting("DddNightOnWorkDate") == "1";
            set => SetSetting("DddNightOnWorkDate", value ? "1" : "0");
        }

        /// <summary>One "ddMMyy01.ddd" file per work date for the given records, same line format as the desktop export.</summary>
        public static Dictionary<string, List<string>> BuildDddFiles(IEnumerable<DailyAttendance> records, bool nightOnWorkDate = false)
        {
            var files = new Dictionary<string, List<string>>();
            foreach (var dateGroup in records.GroupBy(r => r.WorkDate.Date))
            {
                var lines = new List<(DateTime at, string line)>();
                void Add(DateTime? t, string empCode)
                {
                    if (!t.HasValue) return;
                    // sorted to the minute, like the lines say (and like before)
                    var v = t.Value;
                    lines.Add((new DateTime(v.Year, v.Month, v.Day, v.Hour, v.Minute, 0), DddLine(v, dateGroup.Key, empCode, nightOnWorkDate)));
                }
                foreach (var r in dateGroup)
                {
                    Add(r.PunchIn, r.EmpCode); Add(r.LunchOut, r.EmpCode); Add(r.LunchIn, r.EmpCode); Add(r.PunchOut, r.EmpCode);
                    Add(r.Punch5, r.EmpCode); Add(r.Punch6, r.EmpCode); Add(r.Punch7, r.EmpCode); Add(r.Punch8, r.EmpCode);
                }
                if (lines.Count == 0) continue;
                files[$"{dateGroup.Key.ToString("ddMMyy", CultureInfo.InvariantCulture)}01.ddd"] = lines.OrderBy(x => x.at).Select(x => x.line).ToList();
            }
            return files;
        }

        /// <summary>"ddMMyy" + "01" + "HHmm" + " " + 8-digit code; see NightOnWorkDate for a punch on the next day.</summary>
        public static string DddLine(DateTime t, DateTime workDate, string empCode, bool nightOnWorkDate)
        {
            var inv = CultureInfo.InvariantCulture;
            string code = (empCode ?? "").PadLeft(8, '0');
            if (nightOnWorkDate && t.Date == workDate.Date.AddDays(1))
                return workDate.ToString("ddMMyy", inv) + "01" + (t.Hour + 24).ToString("00", inv) + t.Minute.ToString("00", inv) + " " + code;
            return t.ToString("ddMMyy", inv) + "01" + t.ToString("HHmm", inv) + " " + code;
        }

        public static byte[] Zip(Dictionary<string, List<string>> files)
        {
            using var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            {
                foreach (var kv in files)
                {
                    var entry = zip.CreateEntry(kv.Key, CompressionLevel.Optimal);
                    using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                    foreach (var l in kv.Value) w.Write(l + "\r\n");      // same as File.WriteAllLines on Windows
                }
            }
            return ms.ToArray();
        }

        public static void SaveToFolder(Dictionary<string, List<string>> files, string folder)
        {
            foreach (var kv in files) File.WriteAllLines(Path.Combine(folder, kv.Key), kv.Value);
        }

        // ---------------- special rules ----------------

        public static List<string> Rules(string ruleType)
        {
            using var c = Open();
            return c.Query<string>("SELECT EmpCode FROM SpecialRules WHERE RuleType = @t ORDER BY EmpCode", new { t = ruleType }).ToList();
        }

        public static void AddRule(string ruleType, string empCode)
        {
            using var c = Open();
            c.Execute("INSERT OR IGNORE INTO SpecialRules (RuleType, EmpCode) VALUES (@RuleType, @EmpCode)", new { RuleType = ruleType, EmpCode = empCode });
        }

        public static void RemoveRule(string ruleType, string empCode)
        {
            using var c = Open();
            c.Execute("DELETE FROM SpecialRules WHERE RuleType = @RuleType AND EmpCode = @EmpCode", new { RuleType = ruleType, EmpCode = empCode });
        }

        // ---------------- date swap ----------------

        /// <summary>Moves every record of one day to another day, keeping the clock times (desktop: "Apply Swap").</summary>
        public static int DateSwap(DateTime fromDate, DateTime toDate)
        {
            using var c = Open();
            var records = c.Query<DailyAttendance>("SELECT * FROM DailyAttendance").Where(r => r.WorkDate.Date == fromDate.Date).ToList();
            // every punch moves by the same number of days, so a punch after midnight stays on the next day
            DateTime? Swap(DateTime? t) => t.HasValue ? t.Value.Add(toDate.Date - fromDate.Date) : (DateTime?)null;

            using var tx = c.BeginTransaction();
            foreach (var r in records)
            {
                c.Execute(@"UPDATE DailyAttendance SET WorkDate = @WorkDate, PunchIn = @PunchIn, LunchOut = @LunchOut, LunchIn = @LunchIn,
                                   PunchOut = @PunchOut, Punch5 = @Punch5, Punch6 = @Punch6, Punch7 = @Punch7, Punch8 = @Punch8
                            WHERE Id = @Id",
                    new
                    {
                        WorkDate = toDate.Date,
                        PunchIn = Swap(r.PunchIn), LunchOut = Swap(r.LunchOut), LunchIn = Swap(r.LunchIn), PunchOut = Swap(r.PunchOut),
                        Punch5 = Swap(r.Punch5), Punch6 = Swap(r.Punch6), Punch7 = Swap(r.Punch7), Punch8 = Swap(r.Punch8),
                        r.Id
                    }, tx);
            }
            tx.Commit();
            return records.Count;
        }
    }
}
