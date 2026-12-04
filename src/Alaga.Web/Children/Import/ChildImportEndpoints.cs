using System.Text;
using Alaga.Web.Identity;

namespace Alaga.Web.Children.Import;

public static class ChildImportEndpoints
{
    public const string TemplatePath = "/app/children/import/template.csv";

    public const string TemplateFileName = "alaga-children-template.csv";

    /// <summary>
    /// GET <see cref="TemplatePath"/>: the children spreadsheet's headings and one example row, as
    /// UTF-8 with a byte order mark so Excel shows accented names correctly when it opens it.
    /// </summary>
    public static IEndpointRouteBuilder MapChildImportTemplate(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(TemplatePath, () =>
            Results.File(
                [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(ChildImportFile.Template())],
                "text/csv; charset=utf-8",
                TemplateFileName))
            .RequireAuthorization(AppAreas.ChildrenPolicy);
        return endpoints;
    }
}
