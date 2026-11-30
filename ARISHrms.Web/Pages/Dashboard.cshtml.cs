using ARISHrms.Data;
using ARISHrms.Services;
using Dapper;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Data.Sqlite;

namespace ARISHrms.Web.Pages
{
    /// <summary>Same numbers as the desktop Dashboard.</summary>
    public class DashboardModel : PageModel
    {
        public int Employees, TodayPunches, TodayExceptions, OnLeaveToday, LateReturns, DocsExpiring;
        public List<VillageVisit> Overdue { get; private set; } = new List<VillageVisit>();
        public Dictionary<string, string> Names { get; private set; } = new Dictionary<string, string>();
        public string Error { get; private set; }

        public void OnGet()
        {
            try
            {
                string today = DateTime.Now.ToString("yyyy-MM-dd");
                using (var c = new SqliteConnection(DatabaseInitializer.ConnectionString))
                {
                    c.Open();
                    Employees = c.QuerySingle<int>("SELECT COUNT(*) FROM Employees WHERE Status <> 'N'");
                    TodayPunches = c.QuerySingle<int>("SELECT COUNT(*) FROM DailyAttendance WHERE WorkDate = @today", new { today });
                    TodayExceptions = c.QuerySingle<int>("SELECT COUNT(*) FROM DailyAttendance WHERE WorkDate = @today AND IsException = 1", new { today });
                    OnLeaveToday = c.QuerySingle<int>(
                        "SELECT COUNT(*) FROM VillageVisits WHERE DepartureDate <= @today AND (ActualReturn IS NULL OR ActualReturn > @today)", new { today });
                    LateReturns = c.QuerySingle<int>(
                        "SELECT COUNT(*) FROM VillageVisits WHERE ActualReturn IS NULL AND ExpectedReturn < @today", new { today });
                    Overdue = c.Query<VillageVisit>(
                        "SELECT * FROM VillageVisits WHERE ActualReturn IS NULL AND ExpectedReturn < @today ORDER BY ExpectedReturn", new { today }).ToList();
                }
                DocsExpiring = DocumentService.GetExpiringDocuments(30).Count;
                foreach (var e in EmployeeLookup.LoadAll()) Names[e.EmpCode] = e.FullName;
            }
            catch (Exception ex) { Error = "Error loading dashboard data: " + ex.Message; }
        }
    }
}
