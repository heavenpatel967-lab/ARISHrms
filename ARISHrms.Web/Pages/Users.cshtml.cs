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

        public IActionResult OnPostAdd(string userName, string password, bool admin)
        {
            string err = WebUserStore.Create(userName, password, admin);
            if (err != null) TempData["Err"] = err; else TempData["Msg"] = $"User {userName.Trim()} added.";
            return RedirectToPage();
        }

        public IActionResult OnPostReset(int id, string password)
        {
            string err = WebUserStore.SetPassword(id, password);
            if (err != null) TempData["Err"] = err; else TempData["Msg"] = "Password set. That user is signed out everywhere.";
            return RedirectToPage();
        }

        public IActionResult OnPostDelete(int id)
        {
            Load();
            string err = WebUserStore.Delete(id, MyId);
            if (err != null) TempData["Err"] = err; else TempData["Msg"] = "User deleted.";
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
