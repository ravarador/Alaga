using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>Choosing a file in a Blazor <c>InputFile</c> from a browser test.</summary>
internal static class FileInputs
{
    /// <summary>
    /// Waits until Blazor listens to the input, then chooses the file once. InputFile starts listening
    /// only after its first render (OnAfterRenderAsync calls InputFileInterop.Init: source.dot.net,
    /// Forms/InputFile.cs), a round trip after the input appears, so a file set at once can go unseen.
    /// Init sets <c>_blazorInputFileNextFileId</c> on the element before adding its change listener
    /// (checked in blazor.web.js of Microsoft.AspNetCore.App.Internal.Assets 11.0.0). Choosing again
    /// instead, as the tests used to, could start a second read while the first was still being sent.
    /// </summary>
    public static async Task ChooseAsync(ILocator input, string path)
    {
        await ReadyAsync(input);
        await input.SetInputFilesAsync(path);
    }

    /// <summary>Chooses a file the test has made, once Blazor listens to the input.</summary>
    public static async Task ChooseAsync(ILocator input, FilePayload file)
    {
        await ReadyAsync(input);
        await input.SetInputFilesAsync(file);
    }

    private static async Task ReadyAsync(ILocator input)
    {
        await input.WaitForAsync(new() { State = WaitForSelectorState.Attached });
        var handle = await input.ElementHandleAsync();
        await input.Page.WaitForFunctionAsync("el => el._blazorInputFileNextFileId !== undefined", handle);
    }
}
