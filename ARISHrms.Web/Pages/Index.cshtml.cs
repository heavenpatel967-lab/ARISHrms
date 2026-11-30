using ARISHrms.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ARISHrms.Web.Pages
{
    public class IndexModel : PageModel
    {
        public int Active { get; private set; }
        public int Left { get; private set; }

        public void OnGet()
        {
            var all = EmployeeLookup.LoadAll();
            Left = all.Count(AppData.IsLeft);
            Active = all.Count - Left;
        }
    }
}
