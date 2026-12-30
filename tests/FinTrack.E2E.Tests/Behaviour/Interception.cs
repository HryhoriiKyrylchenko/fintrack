using FinTrack.E2E.Tests.Harness;
using Microsoft.Playwright;

namespace FinTrack.E2E.Tests.Behaviour;

/// <summary>
/// Stands between the page and the Api for the calls to one path under <c>/api/</c>, so that a test can hold back an answer, lose it, or
/// keep the request from the Api altogether. Only the asked method is touched (Playwright answers the CORS preflight itself, and any
/// other method goes through). Disposing releases a held answer and takes the interception away.
/// </summary>
internal sealed class Interception : IAsyncDisposable
{
    private static readonly TimeSpan ReachTimeout = TimeSpan.FromSeconds(30);

    private readonly IPage page;
    private readonly Func<string, bool> matches;
    private readonly TaskCompletionSource<int> reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Func<IRoute, Task> handler = null!;
    private int count;

    private Interception(IPage page, Func<string, bool> matches)
    {
        this.page = page;
        this.matches = matches;
    }

    /// <summary>How many matching requests the page sent.</summary>
    public int Count => count;

    /// <summary>Whether a held answer was let through.</summary>
    public bool Released => release.Task.IsCompleted;

    /// <summary>
    /// Holds the answers to <paramref name="method"/> <c>/api/v1/<paramref name="path"/></c>: the request reaches the Api at once, and
    /// the page gets its answer only after <see cref="Release"/>.
    /// </summary>
    public static Task<Interception> HoldAsync(IPage page, string path, string method = "POST") =>
        StartAsync(page, Exactly(path), async (interception, route) =>
        {
            if (route.Request.Method != method)
            {
                await route.ContinueAsync();
                return;
            }

            interception.Record();
            var response = await interception.ForwardAsync(route);
            await interception.release.Task;
            await route.FulfillAsync(new() { Response = response });
        });

    /// <summary>
    /// Loses the first answer to <paramref name="method"/> <c>/api/v1/<paramref name="path"/></c> after the Api has handled the request;
    /// the page sees a connection that broke. Later requests go through, and are counted too.
    /// </summary>
    public static Task<Interception> LoseFirstAnswerAsync(IPage page, string path, string method = "POST") =>
        StartAsync(page, Exactly(path), async (interception, route) =>
        {
            if (route.Request.Method != method)
            {
                await route.ContinueAsync();
                return;
            }

            if (interception.Record() > 1)
            {
                await route.ContinueAsync();
                return;
            }

            await interception.ForwardAsync(route);
            await route.AbortAsync("failed");
        });

    /// <summary>Breaks every request to the Api before it gets there, as if nothing ran at its address.</summary>
    public static Task<Interception> CutOffApiAsync(IPage page) =>
        StartAsync(page, address => new Uri(address).AbsolutePath.StartsWith("/api/", StringComparison.Ordinal), async (interception, route) =>
        {
            interception.Record();
            await route.AbortAsync("connectionrefused");
        });

    /// <summary>Waits until the Api has answered the first held or lost request, and returns the answer's status.</summary>
    public Task<int> ReachedAsync() => reached.Task.WaitAsync(ReachTimeout, TestContext.Current.CancellationToken);

    /// <summary>Lets a held answer through to the page.</summary>
    public void Release() => release.TrySetResult();

    public async ValueTask DisposeAsync()
    {
        Release();
        try
        {
            await BrowserSession.WithinAsync(page.UnrouteAsync(matches, handler), BrowserSession.CloseLimit, $"Unrouting on {page.Url}");
        }
        catch (TimeoutException late)
        {
            // Not thrown: it would replace the failure of the test that is leaving this block. The page does not answer, so closing its
            // session reports that as a fault of the test.
            TestContext.Current.AddWarning(late.Message);
        }
    }

    private static Func<string, bool> Exactly(string path) => address => new Uri(address).AbsolutePath == $"/api/v1/{path}";

    private static async Task<Interception> StartAsync(IPage page, Func<string, bool> matches, Func<Interception, IRoute, Task> handle)
    {
        var interception = new Interception(page, matches);
        interception.handler = route => handle(interception, route);
        await page.RouteAsync(matches, interception.handler);
        return interception;
    }

    private int Record() => Interlocked.Increment(ref count);

    private async Task<IAPIResponse> ForwardAsync(IRoute route)
    {
        try
        {
            var response = await route.FetchAsync();
            reached.TrySetResult(response.Status);
            return response;
        }
        catch (Exception failure)
        {
            reached.TrySetException(failure);
            throw;
        }
    }
}
