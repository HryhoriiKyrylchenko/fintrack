using System.Net;
using System.Text;
using System.Text.Json;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Shared.Kernel.Json;
using FinTrack.Web.Api;
using FinTrack.Web.Journal;
using FinTrack.Web.Resources;

namespace FinTrack.Web.Tests.Journal;

/// <summary>
/// The pages of the Journal screen (plan 2 step 31): only the newest load may change what the screen shows, so an answer that
/// arrives after a change of filter, its error included, is dropped.
/// </summary>
public sealed class JournalFeedTests
{
    private readonly List<(string Uri, TaskCompletionSource<HttpResponseMessage> Answer)> asked = [];

    [Fact]
    public async Task APage_AddsItsEntries_AndTheNextOneAddsToThem()
    {
        var feed = Feed();
        var first = feed.ReadPageAsync(feed.Restart(), JournalFilter.None);
        Answer(0, Page("1", "AQ"));
        await first;

        var more = feed.ReadMoreAsync(JournalFilter.None);
        feed.LoadingMore.ShouldBeTrue();
        Answer(1, Page("2", null));
        await more;

        feed.Entries!.Select(entry => entry.Id).ShouldBe([Id("1"), Id("2")]);
        feed.NextCursor.ShouldBeNull();
        feed.LoadingMore.ShouldBeFalse();
        asked[1].Uri.ShouldEndWith("cursor=AQ");

        // With no next page nothing is asked: the first page must not be listed twice.
        await feed.ReadMoreAsync(JournalFilter.None);
        asked.Count.ShouldBe(2);
        feed.LoadingMore.ShouldBeFalse();
    }

    [Fact]
    public async Task ARestart_ForgetsEverything_UntilTheNewPageArrives()
    {
        var feed = await LoadedAsync();

        feed.Restart();

        feed.Entries.ShouldBeNull();
        feed.NextCursor.ShouldBeNull();
        feed.Error.ShouldBeNull();
    }

    [Fact]
    public async Task AfterTheEnd_NoLoadIsCurrent_AndAnAnswerChangesNothing()
    {
        var feed = Feed();
        var load = feed.Restart();
        var reading = feed.ReadPageAsync(load, JournalFilter.None);

        feed.End();
        Answer(0, Page("1", "AQ"));
        await reading;

        feed.IsCurrent(load).ShouldBeFalse();
        feed.Entries.ShouldBeNull();
        feed.NextCursor.ShouldBeNull();
        feed.IsCurrent(feed.Restart()).ShouldBeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnOlderAnswer_ChangesNothing_WhicheverArrivesFirst(bool olderFirst)
    {
        var feed = Feed();
        var older = feed.ReadPageAsync(feed.Restart(), JournalFilter.None);
        var newer = feed.ReadPageAsync(feed.Restart(), JournalFilter.None with { ShowDefinitions = false });

        if (olderFirst)
        {
            Answer(0, Page("1", "AQ"));
            Answer(1, Page("2", null));
        }
        else
        {
            Answer(1, Page("2", null));
            Answer(0, Page("1", "AQ"));
        }

        await Task.WhenAll(older, newer);

        feed.Entries!.Select(entry => entry.Id).ShouldBe([Id("2")]);
        feed.NextCursor.ShouldBeNull();
        feed.Error.ShouldBeNull();
    }

    [Fact]
    public async Task AnOlderError_IsDropped()
    {
        var feed = Feed();
        var older = feed.ReadPageAsync(feed.Restart(), JournalFilter.None);
        var load = feed.Restart();

        Answer(0, Failure());
        await older;

        feed.Error.ShouldBeNull();
        feed.Entries.ShouldBeNull();
        feed.IsCurrent(load).ShouldBeTrue();
    }

    [Fact]
    public async Task AnErrorOfTheCurrentLoad_IsShown()
    {
        var feed = Feed();
        var read = feed.ReadPageAsync(feed.Restart(), JournalFilter.None);

        Answer(0, Failure());
        await read;

        feed.Error!.Code.ShouldBe("bucket.not_found");
        feed.Entries.ShouldBeNull();
    }

    [Fact]
    public async Task ALoadMoreFromBeforeAFilterChange_AddsNothing_AndIsNotStuck()
    {
        var feed = await LoadedAsync();
        var more = feed.ReadMoreAsync(JournalFilter.None);

        var load = feed.Restart();
        feed.LoadingMore.ShouldBeFalse();
        var reload = feed.ReadPageAsync(load, JournalFilter.None);
        Answer(2, Page("3", "BQ"));
        await reload;
        var next = feed.ReadMoreAsync(JournalFilter.None);
        Answer(1, Page("2", null));
        await more;

        // The older one must not end the newer "Load more" either.
        feed.LoadingMore.ShouldBeTrue();
        feed.Entries!.Select(entry => entry.Id).ShouldBe([Id("3")]);
        feed.NextCursor.ShouldBe("BQ");
        Answer(3, Page("4", null));
        await next;
        feed.LoadingMore.ShouldBeFalse();
    }

    [Fact]
    public async Task ASecondLoadMore_WhileOneRuns_AsksNothing()
    {
        var feed = await LoadedAsync();

        var more = feed.ReadMoreAsync(JournalFilter.None);
        await feed.ReadMoreAsync(JournalFilter.None);
        asked.Count.ShouldBe(2);
        Answer(1, Page("2", null));
        await more;
    }

    [Fact]
    public void AnOlderLoad_CanNeitherFailNorEmptyTheFeed()
    {
        var feed = Feed();
        var older = feed.Restart();
        var load = feed.Restart();

        feed.Fail(older, ErrorInfo.FromApi("bucket.not_found", new Dictionary<string, JsonElement>()));
        feed.ShowNothing(older);

        feed.Error.ShouldBeNull();
        feed.Entries.ShouldBeNull();
        feed.ShowNothing(load);
        feed.Entries!.ShouldBeEmpty();
    }

    private async Task<JournalFeed> LoadedAsync()
    {
        var feed = Feed();
        var first = feed.ReadPageAsync(feed.Restart(), JournalFilter.None);
        Answer(0, Page("1", "AQ"));
        await first;
        return feed;
    }

    private JournalFeed Feed() =>
        new(new JournalClient(new ApiClient(new HttpClient(new Handler(request =>
        {
            var answer = new TaskCompletionSource<HttpResponseMessage>();
            asked.Add((request.RequestUri!.ToString(), answer));
            return answer.Task;
        }))
        { BaseAddress = new Uri("http://localhost:7071/api/") })));

    private void Answer(int call, HttpResponseMessage response) => asked[call].Answer.SetResult(response);

    private static Guid Id(string last) => Guid.Parse("0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a0" + last);

    private static HttpResponseMessage Page(string last, string? cursor)
    {
        var entry = new JournalEntryDto(Id(last), JournalEntryType.Deposit, new DateOnly(2026, 11, 15), new DateTimeOffset(2026, 11, 15, 9, 30, 0, TimeSpan.Zero),
            null, [], null, "Manual", null, null, null, null, null, null, null, null, null, null, null);
        return Json(HttpStatusCode.OK, JsonSerializer.Serialize(new JournalPageDto([entry], cursor), FinTrackJson.Options));
    }

    private static HttpResponseMessage Failure() =>
        Json(HttpStatusCode.NotFound, "{\"code\":\"bucket.not_found\",\"params\":{},\"errors\":[]}");

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, status == HttpStatusCode.OK ? "application/json" : "application/problem+json") };

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respond(request);
    }
}
