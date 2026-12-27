using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ARISHrms.Web.Pages
{
    /// <summary>Admins only (see Program.cs).</summary>
    public class UsersModel : PageModel
    {
        public List<WebUser> All { get; private set; } = new List<WebUser>();
        public int MyId { get; private set; }

        public void OnGet() => Load();

        /// <summary>The tick boxes for one user (new users: every screen, no changes - an admin ticks what they need).</summary>
        public AccessFormView FormFor(WebUser u) => u == null
            ? new AccessFormView { Keys = new HashSet<string>(Access.ScreenKeys) }
            : new AccessFormView { Admin = u.Admin, Keys = Access.Parse(u.Access) };

        public IActionResult OnPostAdd(string userName, string password, bool admin, List<string> access)
        {
            string name = (userName ?? "").Trim();
            string err = WebUserStore.Create(userName, password, admin, access);
            if (err != null) TempData["Err"] = err;
            else
            {
                TempData["Msg"] = $"User {name} added.";
                ActivityLog.Note(HttpContext, "User: " + name);
                ActivityLog.Note(HttpContext, Access.Describe(admin, Access.Normalize(access)));
            }
            return RedirectToPage();
        }

        /// <summary>Admin on / off and which screens and changes this user may use.</summary>
        public IActionResult OnPostAccess(int id, bool admin, List<string> access)
        {
            Load();
            var before = WebUserStore.ById(id);
            string err = WebUserStore.SetAccess(id, admin, access, MyId);
            if (err != null) { TempData["Err"] = err; return RedirectToPage(); }

            var after = WebUserStore.ById(id);
            TempData["Msg"] = $"Access for {after.UserName} saved. It counts from their next tap.";
            ActivityLog.Note(HttpContext, "User: " + after.UserName);
            ActivityLog.Note(HttpContext, Access.Diff(before.Admin, before.Access, after.Admin, after.Access));
            return Redirect("/Users#u" + id);
        }

        public IActionResult OnPostReset(int id, string password)
        {
            var u = WebUserStore.ById(id);
            if (u == null) { TempData["Err"] = "User not found."; return RedirectToPage(); }
            string err = WebUserStore.SetPassword(id, password);
            if (err != null) TempData["Err"] = err; else TempData["Msg"] = "Password set. That user is signed out everywhere.";
            ActivityLog.Note(HttpContext, "User: " + u.UserName);
            return RedirectToPage();
        }

        public IActionResult OnPostDelete(int id)
        {
            Load();
            var u = WebUserStore.ById(id);
            if (u == null)
            {
                ActivityLog.Unchanged(HttpContext, "That user was already deleted");
                TempData["Msg"] = "That user was already deleted.";
                return RedirectToPage();
            }
            string err = WebUserStore.Delete(id, MyId);
            if (err != null) TempData["Err"] = err; else TempData["Msg"] = "User deleted.";
            ActivityLog.Note(HttpContext, "User: " + u.UserName);
            ActivityLog.Note(HttpContext, "Had: " + Access.Describe(u.Admin, u.Access));
            return RedirectToPage();
        }

        private void Load()
        {
            int.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out int id);
            MyId = id;
            All = WebUserStore.All();
        }
    }
}
