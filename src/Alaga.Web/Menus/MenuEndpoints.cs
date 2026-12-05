using System.Text;
using Alaga.Web.Identity;

namespace Alaga.Web.Menus;

public static class MenuEndpoints
{
    public const string TemplatePath = "/app/menus/template.csv";

    public const string TemplateFileName = "alaga-menu-template.csv";

    /// <summary>
    /// GET <see cref="TemplatePath"/>: a week's menu headings and a row for each weekday, as UTF-8
    /// with a byte order mark so Excel shows accented food names correctly.
    /// </summary>
    public static IEndpointRouteBuilder MapMenuTemplate(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(TemplatePath, () =>
            Results.File(
                [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(MenuFile.Template())],
                "text/csv; charset=utf-8",
                TemplateFileName))
            .RequireAuthorization(AppAreas.MenusPolicy);
        return endpoints;
    }
}
