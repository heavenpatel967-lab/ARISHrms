using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;
using Dapper;
using ARISHrms.Models;
using ARISHrms.Data;

namespace ARISHrms.Services
{
    public static class AttendanceProcessorService
    {
        /// <summary>What ProcessRawPunches made (the desktop app ignores it).</summary>
        public class ProcessResult
        {
            public int Records;
            public int Exceptions;
            /// <summary>Punches after midnight that were put on the day before (the end of that day's overtime).</summary>
            public int NightPunchesMoved;
        }

        /// <summary>A punch before this time may be the end of the previous day's overtime (same 06:00 as Edit selected).</summary>
        public static readonly TimeSpan NightEnd = new TimeSpan(6, 0, 0);

        /// <summary>Rebuilds every DailyAttendance row from all imported raw punches.</summary>
        public static ProcessResult ProcessRawPunches()
        {
            var result = new ProcessResult();
            using (var connection = new SqliteConnection(DatabaseInitializer.ConnectionString))
            {
                connection.Open();

                var earlyLunchEmps = connection.Query<string>("SELECT EmpCode FROM SpecialRules WHERE RuleType = 'ShiftEarlyLunch'").ToList();
                var rawPunches = connection.Query<RawPunch>("SELECT * FROM RawPunches").ToList();
                var dailyRecords = new List<DailyAttendance>();

                foreach (var emp in rawPunches.GroupBy(p => p.EmpCode))
                {
                    var days = GroupByWorkDate(emp.Select(p => p.PunchTime), out int moved);
                    result.NightPunchesMoved += moved;

                    foreach (var day in days)
                    {
                        var punchesForDay = day.Value;
                        int punchCount = punchesForDay.Count;

                        // It's an exception if there's an odd number of punches, OR if there are more than 4 punches (messy day)
                        var daily = new DailyAttendance { EmpCode = emp.Key, WorkDate = day.Key, IsException = (punchCount % 2 != 0 || punchCount > 4) };

                        if (punchCount > 0) daily.PunchIn = punchesForDay[0];
                        if (punchCount == 2) daily.PunchOut = punchesForDay[1];
                        else if (punchCount > 2)
                        {
                            daily.LunchOut = punchesForDay[1];
                            daily.LunchIn = punchesForDay[2];
                            if (punchCount >= 4) daily.PunchOut = punchesForDay[3];
                            if (punchCount >= 5) daily.Punch5 = punchesForDay[4];
                            if (punchCount >= 6) daily.Punch6 = punchesForDay[5];
                            if (punchCount >= 7) daily.Punch7 = punchesForDay[6];
                            if (punchCount >= 8) daily.Punch8 = punchesForDay[7];
                        }

                        // ⚙️ SHIFT EARLY LUNCH RULE
                        if (earlyLunchEmps.Contains(daily.EmpCode))
                        {
                            if (daily.LunchOut.HasValue && daily.LunchOut.Value.TimeOfDay >= new TimeSpan(11, 30, 0) && daily.LunchOut.Value.TimeOfDay <= new TimeSpan(12, 20, 0))
                            {
                                daily.LunchOut = new DateTime(daily.WorkDate.Year, daily.WorkDate.Month, daily.WorkDate.Day, 12, 30, 0);
                            }
                            if (daily.LunchIn.HasValue && daily.LunchIn.Value.TimeOfDay > new TimeSpan(12, 20, 0) && daily.LunchIn.Value.TimeOfDay <= new TimeSpan(12, 50, 0))
                            {
                                daily.LunchIn = new DateTime(daily.WorkDate.Year, daily.WorkDate.Month, daily.WorkDate.Day, 13, 0, 0);
                            }
                        }

                        dailyRecords.Add(daily);
                        if (daily.IsException) result.Exceptions++;
                    }
                }

                using (var tx = connection.BeginTransaction())
                {
                    connection.Execute("DELETE FROM DailyAttendance", transaction: tx);
                    string insertSql = "INSERT INTO DailyAttendance (EmpCode, WorkDate, PunchIn, LunchOut, LunchIn, PunchOut, Punch5, Punch6, Punch7, Punch8, IsException) VALUES (@EmpCode, @WorkDate, @PunchIn, @LunchOut, @LunchIn, @PunchOut, @Punch5, @Punch6, @Punch7, @Punch8, @IsException);";
                    connection.Execute(insertSql, dailyRecords, tx);
                    tx.Commit();
                }
                result.Records = dailyRecords.Count;
            }
            return result;
        }

        /// <summary>
        /// One employee's punches, grouped by the day they belong to. Normally that is the calendar day, but punches
        /// before 06:00 go with the day before when they are the end of that day's work (overtime until 04:00):
        /// the day before must have punches that go on until 12:00 or later, all of them must fit in the 8 punch
        /// columns, and either
        ///   - the morning has nothing from 06:00 on (a lone 04:00 punch is never a day of its own), or
        ///   - the day before is missing its last out (odd number of punches), and the rest of the morning's day is
        ///     complete and starts before 11:00, or the person was still at work at 20:00 or later the day before.
        /// So someone who starts at 05:00 (casting) keeps that punch on their own day.
        /// </summary>
        public static SortedDictionary<DateTime, List<DateTime>> GroupByWorkDate(IEnumerable<DateTime> punches, out int moved)
        {
            moved = 0;
            var days = new SortedDictionary<DateTime, List<DateTime>>();
            foreach (var g in punches.GroupBy(p => p.Date))
                days[g.Key] = g.OrderBy(p => p).ToList();

            foreach (var day in days.Keys.ToList())
            {
                if (!days.TryGetValue(day.AddDays(-1), out var prev) || prev.Count == 0) continue;
                var today = days[day];
                var early = today.Where(p => p.TimeOfDay < NightEnd).ToList();
                if (early.Count == 0) continue;
                var rest = today.Skip(early.Count).ToList();

                var prevLast = prev[prev.Count - 1];
                if (prevLast.TimeOfDay < new TimeSpan(12, 0, 0)) continue;
                if (prev.Count + early.Count > 8) continue;

                bool move;
                if (rest.Count == 0) move = true;
                else
                {
                    bool prevOpen = Swipes(prev) % 2 != 0;
                    bool restComplete = Swipes(rest) % 2 == 0 && rest[0].TimeOfDay < new TimeSpan(11, 0, 0);
                    bool atWorkAtNight = prevLast.TimeOfDay >= new TimeSpan(20, 0, 0);
                    move = prevOpen && (restComplete || atWorkAtNight);
                }
                if (!move) continue;

                prev.AddRange(early);
                moved += early.Count;
                if (rest.Count == 0) days.Remove(day);
                else days[day] = rest;
            }
            return days;
        }

        /// <summary>"04:01+1" for a punch on the day after the work date (overtime after midnight), else "04:01".</summary>
        public static string ShowTime(DateTime t, DateTime workDate)
        {
            int days = (t.Date - workDate.Date).Days;
            return t.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) + (days > 0 ? "+" + days : "");
        }

        /// <summary>Punches, counting punches within 5 minutes of each other once (a double swipe).</summary>
        private static int Swipes(List<DateTime> sorted)
        {
            // same as the monthly summary and Auto-Fill: compared with the last punch that was counted
            int n = 0;
            DateTime? last = null;
            foreach (var t in sorted)
            {
                if (last != null && (t - last.Value).TotalMinutes <= 5) continue;
                n++;
                last = t;
            }
            return n;
        }
    }
}
