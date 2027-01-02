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

        /// <summary>"MAHENDRABHAI CHAUHAN" -> "MC"; falls back to the code.</summary>
        public static string Initials(string name, string code)
        {
            var parts = (name ?? "").Split(new[] { ' ', '.', '-' }, StringSplitOptions.RemoveEmptyEntries)
                                    .Where(p => char.IsLetter(p[0])).ToList();
            if (parts.Count == 0)
            {
                string c = (code ?? "").Trim().TrimStart('0');
                return c.Length == 0 ? "#" : c.Length > 2 ? c.Substring(c.Length - 2) : c;
            }
            string s = parts[0].Substring(0, 1) + (parts.Count > 1 ? parts[parts.Count - 1].Substring(0, 1) : "");
            return s.ToUpperInvariant();
        }

        private static readonly string[] AvatarColors = { "#2563EB", "#059669", "#7C3AED", "#0E7490", "#D97706", "#DB2777", "#4F46E5", "#0891B2", "#65A30D", "#C2410C" };

        /// <summary>Same colour for the same employee every time; grey for people who have left.</summary>
        public static string AvatarColor(string code, bool left)
        {
            if (left) return "#94A3B8";
            int h = 0;
            foreach (char c in code ?? "") h = (h * 31 + c) & 0x7FFFFFFF;
            return AvatarColors[h % AvatarColors.Length];
        }

        public static bool IsAdmin(System.Security.Claims.ClaimsPrincipal user) => user?.HasClaim(WebUserStore.AdminClaim, "1") == true;

        public static string Hm(DateTime? t) => t.HasValue ? t.Value.ToString("HH:mm", CultureInfo.InvariantCulture) : "";

        /// <summary>"04:01+1" when the punch is on the day after the work date (overtime after midnight).</summary>
        public static string Hm(DateTime? t, DateTime workDate) => t.HasValue ? AttendanceProcessorService.ShowTime(t.Value, workDate) : "";

        public static string Date(DateTime d) => d.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture);
        public static string Date(DateTime? d) => d.HasValue ? Date(d.Value) : "";
    }
}
