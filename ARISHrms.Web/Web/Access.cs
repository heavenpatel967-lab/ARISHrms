using System.Security.Claims;

namespace ARISHrms.Web
{
    /// <summary>
    /// What each web user may see and change. Admins can do everything. Every other user has a list of keys:
    /// a screen key (e.g. "advances") opens that screen, including its Excel / Print / PDF downloads, and an
    /// edit key (e.g. "advances.edit") allows that kind of change. The pages hide what a user may not use,
    /// and AccessFilter refuses it on the server as well.
    /// </summary>
    public static class Access
    {
        public const string Claim = "aris:access";

        public sealed class Option
        {
            public string Key { get; }
            public string Label { get; }
            public Option(string key, string label) { Key = key; Label = label; }
        }

        public sealed class Group
        {
            /// <summary>The screen key, or null for a group that is not a screen of its own (remarks).</summary>
            public string Screen { get; }
            public string Label { get; }
            public IReadOnlyList<Option> Edits { get; }
            public Group(string screen, string label, params Option[] edits) { Screen = screen; Label = label; Edits = edits; }
        }

        /// <summary>Same order and names as the menu.</summary>
        public static readonly IReadOnlyList<Group> Groups = new List<Group>
        {
            new Group("dashboard", "Dashboard"),
            new Group("employees", "Employee Master",
                new Option("employees.edit", "Edit name, phone, Aadhar and village")),
            new Group(null, "Remarks (track record on the profile and the ledgers)",
                new Option("remarks.add", "Add remarks"),
                new Option("remarks.delete", "Delete remarks")),
            new Group("leaves", "Village Visit / Leaves",
                new Option("visits.edit", "Add visits and enter return dates"),
                new Option("visits.delete", "Delete visits"),
                new Option("visits.import", "Import visits from CSV"),
                new Option("leavemarks.edit", "Mark leaves informed / without informing")),
            new Group("documents", "Document Manager",
                new Option("documents.upload", "Upload documents"),
                new Option("documents.delete", "Delete documents")),
            new Group("advances", "Advance Ledger",
                new Option("advances.edit", "Tick / untick, change dates, add advances"),
                new Option("advances.limit", "Change the monthly limit")),
            new Group("loans", "Loan Ledger"),
            new Group("attendance", "Attendance & Punches",
                new Option("attendance.import", "Import punches (.ddd / .ren)"),
                new Option("attendance.dbf", "Import employee master (.dbf)"),
                new Option("attendance.edit", "Edit punches (Edit selected)"),
                new Option("attendance.autofill", "Auto-Fill OUTs")),
            new Group("monthly", "Monthly summary",
                new Option("monthly.settings", "Change week off and OT rounding")),
            new Group("reports", "Late / Absent / History"),
            new Group("late", "Late coming (entered by hand)",
                new Option("late.add", "Add late entries"),
                new Option("late.delete", "Delete late entries")),
        };

        /// <summary>Every screen and edit key, in list order. Users who existed before access lists got all of them.</summary>
        public static readonly IReadOnlyList<string> AllKeys =
            Groups.SelectMany(g => (g.Screen == null ? new string[0] : new[] { g.Screen }).Concat(g.Edits.Select(o => o.Key))).ToList();

        public static IEnumerable<string> ScreenKeys => Groups.Where(g => g.Screen != null).Select(g => g.Screen);

        public static string Label(string key)
        {
            foreach (var g in Groups)
            {
                if (g.Screen == key) return g.Label;
                var o = g.Edits.FirstOrDefault(x => x.Key == key);
                if (o != null) return o.Label;
            }
            return key;
        }

        /// <summary>True when the signed-in user may open this screen or make this kind of change.</summary>
        public static bool Can(ClaimsPrincipal user, string key)
        {
            if (user?.Identity?.IsAuthenticated != true) return false;
            if (Ui.IsAdmin(user)) return true;
            return !string.IsNullOrEmpty(key) && Parse(user.FindFirst(Claim)?.Value).Contains(key);
        }

        public static HashSet<string> Parse(string list) =>
            new HashSet<string>((list ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.Ordinal);

        /// <summary>Known keys only, in list order. A ticked change also gives its screen, otherwise it could not be reached.</summary>
        public static string Normalize(IEnumerable<string> keys)
        {
            var set = new HashSet<string>(keys ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            foreach (var g in Groups)
                if (g.Screen != null && g.Edits.Any(o => set.Contains(o.Key))) set.Add(g.Screen);
            return string.Join(",", AllKeys.Where(set.Contains));
        }

        /// <summary>"Sees: Dashboard, Loan Ledger · Can: Add remarks" - for the user list and the activity log.</summary>
        public static string Describe(bool admin, string list)
        {
            if (admin) return "Admin: everything";
            var set = Parse(list);
            var sees = ScreenKeys.Where(set.Contains).Select(Label).ToList();
            var can = AllKeys.Where(k => set.Contains(k) && !ScreenKeys.Contains(k)).Select(Label).ToList();
            string s = "Sees: " + (sees.Count == 0 ? "nothing" : string.Join(", ", sees));
            return s + " · Can: " + (can.Count == 0 ? "view and download only" : string.Join(", ", can));
        }

        /// <summary>What an admin changed in someone's access, for the activity log.</summary>
        public static string Diff(bool oldAdmin, string oldList, bool newAdmin, string newList)
        {
            var lines = new List<string>();
            if (oldAdmin != newAdmin) lines.Add("Admin: " + (oldAdmin ? "yes" : "no") + " → " + (newAdmin ? "yes" : "no"));
            var before = Parse(oldList);
            var after = Parse(newList);
            var added = AllKeys.Where(k => after.Contains(k) && !before.Contains(k)).Select(Label).ToList();
            var removed = AllKeys.Where(k => before.Contains(k) && !after.Contains(k)).Select(Label).ToList();
            if (added.Count > 0) lines.Add("Given: " + string.Join(", ", added));
            if (removed.Count > 0) lines.Add("Taken away: " + string.Join(", ", removed));
            return lines.Count == 0 ? "No change" : string.Join("\n", lines);
        }
    }

    /// <summary>The tick boxes for one user's access (Web users screen).</summary>
    public class AccessFormView
    {
        public bool Admin { get; set; }
        public HashSet<string> Keys { get; set; } = new HashSet<string>();
    }
}
