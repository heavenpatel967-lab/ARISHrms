using System.Globalization;
using System.Text.RegularExpressions;
using ARISHrms.Services;

namespace ARISHrms.Web
{
    /// <summary>Small display helpers for the pages.</summary>
    public static class Ui
    {
        private static readonly Regex HexColor = new Regex("^#[0-9A-Fa-f]{6}$");

        /// <summary>Only plain #RRGGBB colours are ever written into a style attribute.</summary>
        public static string Color(string c, string fallback = "#94A3B8") => c != null && HexColor.IsMatch(c) ? c : fallback;

        public static string CellStyle(ReportCell c)
        {
            if (c == null) return "";
            string s = c.Color != null && HexColor.IsMatch(c.Color) ? $"color:{c.Color};" : "";
            if (c.Bold) s += "font-weight:700;";
            return s;
        }

        public static string Money(double v) => $"₹ {v:N2}";

        public static string Pct(double part, double total) =>
            (total <= 0 ? 0 : part * 100.0 / total).ToString("0.##", CultureInfo.InvariantCulture) + "%";

        public static bool IsAdmin(System.Security.Claims.ClaimsPrincipal user) => user?.HasClaim(WebUserStore.AdminClaim, "1") == true;

        public static string Hm(DateTime? t) => t.HasValue ? t.Value.ToString("HH:mm", CultureInfo.InvariantCulture) : "";

        public static string Date(DateTime d) => d.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture);
        public static string Date(DateTime? d) => d.HasValue ? Date(d.Value) : "";
    }
}
