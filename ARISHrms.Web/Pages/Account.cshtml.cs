using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ARISHrms.Web.Pages
{
    public class AccountModel : PageModel
    {
        public string Error { get; private set; }

        public void OnGet() { }

        public async Task<IActionResult> OnPostAsync(string current, string password, string confirm)
        {
            if (!int.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out int id)) return LocalRedirect("/Login");
            var me = WebUserStore.ById(id);
            if (me == null || WebUserStore.Verify(me.UserName, current) == null) { Error = "The current password is wrong."; return Page(); }
            if (password != confirm) { Error = "The two new passwords are not the same."; return Page(); }

            string err = WebUserStore.SetPassword(id, password);
            if (err != null) { Error = err; return Page(); }

            await LoginModel.SignIn(HttpContext, WebUserStore.ById(id));   // keep this phone signed in
            TempData["Msg"] = "Password changed.";
            return LocalRedirect("/");
        }
    }
}
