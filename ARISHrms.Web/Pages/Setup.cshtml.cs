using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ARISHrms.Web.Pages
{
    /// <summary>Only works while there are no web users, and only with the code from the office PC.</summary>
    public class SetupModel : PageModel
    {
        private static readonly object Gate = new object();
        public string Error { get; private set; }

        public IActionResult OnGet()
        {
            if (WebUserStore.Count() > 0) return LocalRedirect("/Login");
            return Page();
        }

        public async Task<IActionResult> OnPostAsync(string code, string userName, string password, string confirm)
        {
            string ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "?";
            if (LoginThrottle.IsLocked("setup:" + ip))
            {
                Error = "Too many wrong attempts. Try again in 15 minutes.";
                return Page();
            }

            WebUser user;
            lock (Gate)
            {
                if (WebUserStore.Count() > 0) return LocalRedirect("/Login");
                if (!SetupCode.Matches(code))
                {
                    LoginThrottle.Fail("setup:" + ip);
                    Error = "Wrong setup code. Look in SETUP-CODE.txt on the office PC (restarting the program makes a new code).";
                    return Page();
                }
                if (password != confirm) { Error = "The two passwords are not the same."; return Page(); }

                string err = WebUserStore.Create(userName, password, admin: true);
                if (err != null) { Error = err; return Page(); }

                SetupCode.Clear();
                user = WebUserStore.Verify(userName, password);
            }

            await LoginModel.SignIn(HttpContext, user);
            ActivityLog.SignIn(HttpContext, user, "Created the first admin user", ActivityLog.Done);
            TempData["Msg"] = "Admin user created. Add the other users from the menu → Web users.";
            return LocalRedirect("/");
        }
    }
}
