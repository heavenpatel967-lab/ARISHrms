using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ARISHrms.Web.Pages
{
    public class LoginModel : PageModel
    {
        public string Error { get; private set; }
        public string ReturnUrl { get; private set; } = "/";
        public bool NeedsSetup { get; private set; }

        public void OnGet(string returnUrl)
        {
            ReturnUrl = Url.IsLocalUrl(returnUrl) ? returnUrl : "/";
            NeedsSetup = WebUserStore.Count() == 0;
        }

        public async Task<IActionResult> OnPostAsync(string userName, string password, string returnUrl)
        {
            ReturnUrl = Url.IsLocalUrl(returnUrl) ? returnUrl : "/";
            NeedsSetup = WebUserStore.Count() == 0;

            string ip = HttpContext.Connection.RemoteIpAddress?.ToString();
            string userKey = "u:" + (userName ?? "").Trim();
            string ipKey = ip == null ? null : "ip:" + ip;

            if (LoginThrottle.IsLocked(userKey, ipKey))
            {
                Error = "Too many wrong attempts. Try again in 15 minutes.";
                return Page();      // not logged again: the lock-out was logged when it started
            }

            var user = WebUserStore.Verify(userName, password);
            if (user == null)
            {
                LoginThrottle.Fail(userKey, ipKey);
                Error = "Wrong user name or password.";
                // activity log: only real user names are written (never other typed text), and a lock-out once
                var known = WebUserStore.FindByName(userName);
                if (LoginThrottle.IsLocked(userKey, ipKey))
                    ActivityLog.SignIn(HttpContext, known, "Sign-in locked for 15 minutes", ActivityLog.Refused,
                        "Too many wrong attempts for this user name or from this address");
                else if (known != null)
                    ActivityLog.SignIn(HttpContext, known, "Wrong password", ActivityLog.Refused);
                return Page();
            }

            LoginThrottle.Success(userKey);
            await SignIn(HttpContext, user);
            ActivityLog.SignIn(HttpContext, user, "Signed in", ActivityLog.Done);
            return LocalRedirect(ReturnUrl);
        }

        public static Task SignIn(Microsoft.AspNetCore.Http.HttpContext http, WebUser user) =>
            http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, WebUserStore.Principal(user),
                new AuthenticationProperties { IsPersistent = true });
    }
}
