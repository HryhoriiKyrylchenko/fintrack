using System.Net;
using System.Text;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Api;
using FinTrack.Web.Buckets;

namespace FinTrack.Web.Tests.Buckets;

/// <summary>The bucket calls go to the Api's routes (plan 1a, API surface) with the contract's bodies.</summary>
public class BucketsClientTests
{
    private const string Base = "http://localhost:7071/api/";
    private const string IdText = "0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b";
    private static readonly Guid Id = Guid.Parse(IdText);

    private readonly List<(HttpMethod Method, string Uri, string? Body)> sent = [];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false, Base + "v1/buckets")]
    [InlineData(true, Base + "v1/buckets?includeArchived=true")]
    public async Task List_AsksForArchivedBucketsOnlyWhenWanted(bool includeArchived, string expected)
    {
        var client = Client("[{\"id\":\"" + IdText + "\",\"name\":\"Cushion\",\"currency\":\"PLN\",\"kind\":\"Savings\",\"profile\":null,\"status\":\"Active\",\"systemRole\":\"None\"}]");

        var result = await client.ListAsync(includeArchived, Cancellation);

        result.Value!.ShouldHaveSingleItem().Name.ShouldBe("Cushion");
        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Get, expected, null));
    }

    [Fact]
    public async Task Create_PostsTheRequest()
    {
        await Client().CreateAsync(new CreateBucketRequest(Id, "Cushion", Currency.Pln, BucketKind.Savings), Cancellation);

        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Post, Base + "v1/buckets",
            "{\"id\":\"" + IdText + "\",\"name\":\"Cushion\",\"currency\":\"PLN\",\"kind\":\"Savings\",\"profile\":null}"));
    }

    [Fact]
    public async Task Rename_PostsTheNewName_ToTheBucket()
    {
        await Client().RenameAsync(Id, new RenameBucketRequest("Safety net"), Cancellation);

        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Post, Base + "v1/buckets/" + IdText + "/rename", "{\"name\":\"Safety net\"}"));
    }

    [Fact]
    public async Task SetPriority_PostsThePriority_AndAnAbsentOneClearsIt()
    {
        await Client().SetPriorityAsync(Id, new SetBucketPriorityRequest(3), Cancellation);
        await Client().SetPriorityAsync(Id, new SetBucketPriorityRequest(), Cancellation);

        sent.ShouldBe(
        [
            (HttpMethod.Post, Base + "v1/buckets/" + IdText + "/priority", "{\"priority\":3}"),
            (HttpMethod.Post, Base + "v1/buckets/" + IdText + "/priority", "{\"priority\":null}"),
        ]);
    }

    [Fact]
    public async Task Archive_PostsWithoutABody()
    {
        var result = await Client().ArchiveAsync(Id, Cancellation);

        result.IsSuccess.ShouldBeTrue();
        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Post, Base + "v1/buckets/" + IdText + "/archive", null));
    }

    [Fact]
    public async Task Unarchive_PostsWithoutABody()
    {
        var result = await Client().UnarchiveAsync(Id, Cancellation);

        result.IsSuccess.ShouldBeTrue();
        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Post, Base + "v1/buckets/" + IdText + "/unarchive", null));
    }

    [Fact]
    public async Task SetLimit_PostsTheRequest_ToTheBucketsLimitRoute_AndAnAbsentLimitRemovesIt()
    {
        var day = new DateOnly(2026, 11, 29);

        await Client().SetLimitAsync(Id, new SetBucketLimitRequest(Id, day, Money.From(5000m, Currency.Pln), "Cap"), Cancellation);
        await Client().SetLimitAsync(Id, new SetBucketLimitRequest(Id, day), Cancellation);

        sent.Count.ShouldBe(2);
        sent[0].ShouldBe((HttpMethod.Post, Base + "v1/buckets/" + IdText + "/limit",
            "{\"id\":\"" + IdText + "\",\"occurredOn\":\"2026-11-29\",\"limit\":{\"amount\":\"5000.00\",\"currency\":\"PLN\"},\"note\":\"Cap\",\"tags\":null}"));
        sent[1].Body.ShouldBe("{\"id\":\"" + IdText + "\",\"occurredOn\":\"2026-11-29\",\"limit\":null,\"note\":null,\"tags\":null}");
    }

    [Fact]
    public async Task SetGoal_PostsTheMonth_ToTheBucketsGoalRoute_AndNoMonthClearsIt()
    {
        await Client().SetGoalAsync(Id, new SetBucketGoalRequest(new YearMonth(2027, 6)), Cancellation);
        await Client().SetGoalAsync(Id, new SetBucketGoalRequest(), Cancellation);

        sent.Count.ShouldBe(2);
        sent[0].ShouldBe((HttpMethod.Post, Base + "v1/buckets/" + IdText + "/goal", "{\"targetMonth\":\"2027-06\"}"));
        sent[1].Body.ShouldBe("{\"targetMonth\":null}");
    }

    private BucketsClient Client(string? answer = null) =>
        new(new ApiClient(new HttpClient(new RecordingHandler(sent, answer)) { BaseAddress = new Uri(Base) }));

    private sealed class RecordingHandler(List<(HttpMethod, string, string?)> sent, string? answer) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            sent.Add((request.Method, request.RequestUri!.ToString(), body));
            return answer is null
                ? new HttpResponseMessage(HttpStatusCode.NoContent)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
        }
    }
}
