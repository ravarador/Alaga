using System.Text;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// What the server sends from the moment a page asks to be made live, kept until it is released: the page
/// stays as it was drawn for as long as a test needs, as it does for a moment on a slow network.
/// </summary>
internal sealed class HeldAnswers : IDisposable
{
    private static readonly byte[] Ask = Encoding.ASCII.GetBytes("StartCircuit");

    private readonly TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<Action> held = [];
    private bool holding;
    private bool over;

    private HeldAnswers()
    {
    }

    /// <summary>Holds what the server answers the next page that asks to be made live.</summary>
    public static async Task<HeldAnswers> ForNextPageAsync(IPage page)
    {
        var answers = new HeldAnswers();
        await page.RouteWebSocketAsync(url => url.Contains("/_blazor?", StringComparison.Ordinal), answers.Hold);
        return answers;
    }

    /// <summary>Until the page has asked, which it does once it is drawn.</summary>
    public Task AskedAsync() => asked.Task.WaitAsync(TimeSpan.FromSeconds(30));

    /// <summary>Lets the page come alive. Nothing is held after this.</summary>
    public void Release()
    {
        lock (held)
        {
            held.ForEach(pass => pass());
            End();
        }
    }

    public void Dispose()
    {
        lock (held)
        {
            End();
        }
    }

    /// <summary>How often a name is in what a page and the server send each other.</summary>
    public static int Count(IWebSocketFrame frame, byte[] name)
    {
        var count = 0;
        for (var rest = (frame.Binary ?? []).AsSpan(); rest.IndexOf(name) is >= 0 and var at; rest = rest[(at + name.Length)..])
        {
            count++;
        }
        return count;
    }

    private void Hold(IWebSocketRoute page)
    {
        var server = page.ConnectToServer();
        page.OnMessage(frame =>
        {
            if (Count(frame, Ask) > 0)
            {
                lock (held)
                {
                    holding = !over;
                }
                asked.TrySetResult();
            }
            Pass(frame, server);
        });
        server.OnMessage(frame =>
        {
            lock (held)
            {
                if (holding)
                {
                    held.Add(() => Pass(frame, page));
                }
                else
                {
                    Pass(frame, page);
                }
            }
        });
    }

    private void End()
    {
        (holding, over) = (false, true);
        held.Clear();
    }

    private static void Pass(IWebSocketFrame frame, IWebSocketRoute to)
    {
        if (frame.Binary is { } bytes)
        {
            to.Send(bytes);
        }
        else
        {
            to.Send(frame.Text!);
        }
    }
}
