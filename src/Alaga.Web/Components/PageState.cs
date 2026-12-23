using Microsoft.AspNetCore.Components;

namespace Alaga.Web.Components;

/// <summary>What a page says about itself in <c>data-render-mode</c>.</summary>
public static class PageState
{
    /// <summary>
    /// "interactive" once the page answers what is pressed and typed. "waking" while a live page is only drawn and
    /// waits for its connection to the server: its buttons and fields can't be used yet (Alaga.Shared's app.css).
    /// "static" for a page made of links and forms that are posted, which works from the start.
    /// </summary>
    public static string Of(RendererInfo renderer, IComponentRenderMode? assigned)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        return renderer.IsInteractive ? "interactive" : assigned is null ? "static" : "waking";
    }
}
