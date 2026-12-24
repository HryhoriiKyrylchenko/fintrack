using System.Text;
using FinTrack.Api.Budget;
using FinTrack.Api.Http;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Shared.Infrastructure.Mongo;
using FinTrack.Shared.Infrastructure.Owners;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace FinTrack.Api.IntegrationTests.Budget;

/// <summary>
/// <c>POST /api/v1/buckets/{id}/priority</c> (plan 2 step 27) through the Api's own container, read back through <c>GET /api/v1/buckets</c>
/// and the overview. Each test is a new owner; no settings are needed to set a priority.
/// </summary>
public sealed class BucketPriorityFunctionTests(ApiFixture fixture)
{
    private readonly OwnerId owner = OwnerId.From(Guid.NewGuid());

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task APriority_Is204_Listed_AndClearedByNullOrAnAbsentProperty()
    {
        var bucket = await CreateBucketAsync();

        foreach (var clearing in new[] { """{"priority":null}""", "{}" })
        {
            (await PriorityAsync(bucket.ToString(), """{"priority":99}""")).ShouldBeOfType<NoContentResult>();
            (await PriorityAsync(bucket.ToString(), """{"priority":99}""")).ShouldBeOfType<NoContentResult>();

            (await ListedAsync()).Priority.ShouldBe(99);

            (await PriorityAsync(bucket.ToString(), clearing)).ShouldBeOfType<NoContentResult>();
            (await PriorityAsync(bucket.ToString(), clearing)).ShouldBeOfType<NoContentResult>();

            (await ListedAsync()).Priority.ShouldBeNull();
        }
    }

    [Fact]
    public async Task TheOverview_ShowsThePriority()
    {
        await SaveSettingsAsync();
        var bucket = await CreateBucketAsync();

        (await PriorityAsync(bucket.ToString(), """{"priority":1}""")).ShouldBeOfType<NoContentResult>();

        (await SummaryAsync()).Priority.ShouldBe(1);
    }

    [Theory]
    [InlineData("""{"priority":0}""")]
    [InlineData("""{"priority":100}""")]
    [InlineData("""{"priority":-1}""")]
    public async Task APriorityOutOfBounds_Is400_BeforeTheBucketIsLookedUp(string json)
    {
        var parameters = Parameters(await PriorityAsync(Guid.CreateVersion7().ToString(), json), 400);

        parameters["field"].ShouldBe("priority");
    }

    [Fact]
    public async Task APriorityOfAnUnknownBucket_Is404() =>
        Code(await PriorityAsync(Guid.CreateVersion7().ToString(), """{"priority":1}"""), 404).ShouldBe("bucket.not_found");

    [Fact]
    public async Task AnotherOwnersBucket_Is404_AndKeepsItsPriority()
    {
        var bucket = await CreateBucketAsync();
        (await PriorityAsync(bucket.ToString(), """{"priority":4}""")).ShouldBeOfType<NoContentResult>();

        Code(await PriorityAsync(bucket.ToString(), "{}", OwnerId.From(Guid.NewGuid())), 404).ShouldBe("bucket.not_found");

        (await ListedAsync()).Priority.ShouldBe(4);
    }

    [Fact]
    public async Task APriorityOfAnArchivedBucket_Is422()
    {
        await SaveSettingsAsync();
        var bucket = await CreateBucketAsync();
        await using (var scope = await ScopeAsync())
        {
            (await ActivatorUtilities.CreateInstance<ArchiveBucketFunction>(scope.ServiceProvider).Run(new DefaultHttpContext().Request, bucket.ToString(), Cancellation))
                .ShouldBeOfType<NoContentResult>();
        }

        Code(await PriorityAsync(bucket.ToString(), "{}"), 422).ShouldBe("bucket.archived");
    }

    [Theory]
    [InlineData("""{"priority":"1"}""")]
    [InlineData("""{"priority":1.5}""")]
    [InlineData("""{"priority":3000000000}""")]
    [InlineData("""{"rank":1}""")]
    [InlineData("")]
    public async Task AnUnreadableBody_Is400JsonFormat(string json)
    {
        var parameters = Parameters(await PriorityAsync(Guid.CreateVersion7().ToString(), json), 400);

        parameters["rule"].ShouldBe(RequestBody.UnreadableRule);
    }

    [Fact]
    public async Task AMalformedId_Is400RouteFormat()
    {
        var parameters = Parameters(await PriorityAsync("nope", "{}"), 400);

        (parameters["field"], parameters["rule"]).ShouldBe(("id", "RouteFormat"));
    }

    private async Task SaveSettingsAsync()
    {
        await using var scope = await ScopeAsync();
        var request = JsonRequest("""{"reportingCurrency":"PLN","timeZone":"Etc/UTC","locale":"pl-PL"}""");
        (await ActivatorUtilities.CreateInstance<SaveOwnerSettingsFunction>(scope.ServiceProvider).Run(request, Cancellation)).ShouldBeOfType<NoContentResult>();
    }

    private async Task<Guid> CreateBucketAsync()
    {
        var id = Guid.CreateVersion7();
        await using var scope = await ScopeAsync();
        var request = JsonRequest($$"""{"id":"{{id}}","name":"Holiday","currency":"PLN","kind":"Savings"}""");
        (await ActivatorUtilities.CreateInstance<CreateBucketFunction>(scope.ServiceProvider).Run(request, Cancellation)).ShouldBeOfType<NoContentResult>();
        return id;
    }

    private async Task<IActionResult> PriorityAsync(string id, string json, OwnerId? who = null)
    {
        await using var scope = await ScopeAsync(who);
        return await ActivatorUtilities.CreateInstance<SetBucketPriorityFunction>(scope.ServiceProvider).Run(JsonRequest(json), id, Cancellation);
    }

    private async Task<BucketDto> ListedAsync()
    {
        await using var scope = await ScopeAsync();
        var result = await ActivatorUtilities.CreateInstance<GetBucketsFunction>(scope.ServiceProvider).Run(new DefaultHttpContext().Request, Cancellation);
        return result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeAssignableTo<IReadOnlyList<BucketDto>>()!.ShouldHaveSingleItem();
    }

    private async Task<BucketSummaryDto> SummaryAsync()
    {
        await using var scope = await ScopeAsync();
        var result = await ActivatorUtilities.CreateInstance<GetBudgetOverviewFunction>(scope.ServiceProvider).Run(new DefaultHttpContext().Request, Cancellation);
        return result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<BudgetOverviewDto>().Buckets.ShouldHaveSingleItem();
    }

    private async Task<AsyncServiceScope> ScopeAsync(OwnerId? who = null)
    {
        await fixture.Services.GetRequiredService<MongoIndexRunner>().EnsureCreatedAsync(Cancellation);
        var scope = fixture.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ScopedOwnerContext>().Set(who ?? owner);
        return scope;
    }

    private static HttpRequest JsonRequest(string json)
    {
        var request = new DefaultHttpContext().Request;
        request.ContentType = "application/json";
        request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return request;
    }

    private static string Code(IActionResult result, int status) =>
        (string)Problem(result, status).Extensions["code"]!;

    private static IReadOnlyDictionary<string, object> Parameters(IActionResult result, int status)
    {
        var problem = Problem(result, status);
        problem.Extensions["code"].ShouldBe(ErrorCodes.ValidationFailed);
        return problem.Extensions["params"].ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>()!;
    }

    private static ProblemDetails Problem(IActionResult result, int status)
    {
        var objectResult = result.ShouldBeOfType<ObjectResult>();
        objectResult.StatusCode.ShouldBe(status);
        return objectResult.Value.ShouldBeOfType<ProblemDetails>();
    }
}
