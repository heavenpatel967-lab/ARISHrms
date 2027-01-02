using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Dapper;
using ARISHrms.Models;
using ARISHrms.Data;

namespace ARISHrms.Services
{
    public static class PunchParserService
    {
        public static void ParseAndSaveFile(string filePath)
        {
            var punchesToSave = new List<RawPunch>();
            string[] lines = File.ReadAllLines(filePath);

            foreach (string line in lines)
            {
                if (string.IsNullOrWhiteSpace(line) || line.Length < 14) continue;

                try
                {
                    string datePart = line.Substring(0, 6);
                    string timePart = line.Substring(8, 4);
                    DateTime punchTime = ParsePunchTime(datePart, timePart);

                    string rawEmpCode = line.Substring(13).Trim();
                    string finalEmpCode = int.Parse(rawEmpCode).ToString("D4");

                    punchesToSave.Add(new RawPunch { EmpCode = finalEmpCode, PunchTime = punchTime });
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error parsing line: {line}. Reason: {ex.Message}");
                }
            }

            using (var connection = new SqliteConnection(DatabaseInitializer.ConnectionString))
            {
                connection.Open();
                string sql = "INSERT INTO RawPunches (EmpCode, PunchTime) VALUES (@EmpCode, @PunchTime);";
                connection.Execute(sql, punchesToSave);
            }
        }

        /// <summary>
        /// "ddMMyy" + "HHmm" of a .ddd line. Hours 24 to 47 are the next day: the web export can write overtime after
        /// midnight on the work date ("011226012801" = 01/12 + 28:01 = 02/12 04:01), so such files read back the same.
        /// </summary>
        public static DateTime ParsePunchTime(string datePart, string timePart)
        {
            var inv = CultureInfo.InvariantCulture;
            DateTime day = DateTime.ParseExact(datePart, "ddMMyy", inv);
            if (timePart.Length != 4) throw new FormatException("The time is not 4 digits: " + timePart);
            int hh = int.Parse(timePart.Substring(0, 2), NumberStyles.None, inv);
            int mm = int.Parse(timePart.Substring(2, 2), NumberStyles.None, inv);
            if (hh > 47 || mm > 59) throw new FormatException("Not a valid time: " + timePart);
            return day.AddHours(hh).AddMinutes(mm);
        }

        public static int ParseEmployeesFromDbf(string filePath)
        {
            // 1) Preferred: read the real column names from the DBF header
            List<Employee> employees = null;
            try { employees = DbfReader.ReadEmployees(filePath); }
            catch (InvalidDataException) { /* not a standard DBF - try the legacy text scan below */ }

            // 2) Fallback: the original ARISAttendance fixed-layout text scan
            if (employees == null || employees.Count == 0)
                employees = DbfReader.ReadEmployeesLegacy(filePath);

            if (employees.Count == 0)
            {
                throw new InvalidDataException(
                    "No employee records could be read from this file.\n\n" +
                    DbfReader.Describe(filePath) +
                    "\nExpected a column for the employee code (e.g. EMPCODE / ECODE / EMPNO).");
            }

            DbfFolderScanner.UpsertEmployees(employees);

            return employees.Count;
        }
    }
}
