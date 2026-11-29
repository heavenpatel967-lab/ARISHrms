using System.Security.Claims;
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
                return Page();
            }

            var user = WebUserStore.Verify(userName, password);
            if (user == null)
            {
                LoginThrottle.Fail(userKey, ipKey);
                Error = "Wrong user name or password.";
                return Page();
            }

            LoginThrottle.Success(userKey);
            await SignIn(HttpContext, user);
            return LocalRedirect(ReturnUrl);
        }

        public static Task SignIn(Microsoft.AspNetCore.Http.HttpContext http, WebUser user)
        {
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Name, user.UserName),
                new Claim(WebUserStore.StampClaim, user.Stamp),
                new Claim(WebUserStore.AdminClaim, user.Admin ? "1" : "0")
            };
            var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
            return http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity),
                new AuthenticationProperties { IsPersistent = true });
        }
    }
}
