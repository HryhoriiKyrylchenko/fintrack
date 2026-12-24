using System.Globalization;
using System.Text;
using FinTrack.Api.Budget;
using FinTrack.Api.Http;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Shared.Infrastructure.Mongo;
using FinTrack.Shared.Infrastructure.Owners;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace FinTrack.Api.IntegrationTests.Budget;

/// <summary>
/// <c>POST /api/v1/buckets/{id}/goal</c> (plan 2 step 25) through the Api's own container, read back through <c>GET /api/v1/buckets</c> and
/// the overview. Each test is a new owner in UTC.
/// </summary>
public sealed class BucketGoalFunctionTests(ApiFixture fixture)
{
    private readonly OwnerId owner = OwnerId.From(Guid.NewGuid());

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AGoal_Is204_ListedWithItsFigures_AndClearedByNullOrAnAbsentProperty()
    {
        await SaveSettingsAsync();
        var bucket = await CreateBucketAsync();
        await SetLimitAsync(bucket);
        var target = Month(3);
        var expected = new GoalDto(target, Money.From(250.00m, Currency.Pln), null);

        foreach (var clearing in new[] { """{"targetMonth":null}""", "{}" })
        {
            (await GoalAsync(bucket.ToString(), Body(target))).ShouldBeOfType<NoContentResult>();
            (await GoalAsync(bucket.ToString(), Body(target))).ShouldBeOfType<NoContentResult>();

            (await ListedAsync()).Goal.ShouldBe(expected);
            (await SummaryAsync()).Goal.ShouldBe(expected);

            (await GoalAsync(bucket.ToString(), clearing)).ShouldBeOfType<NoContentResult>();
            (await GoalAsync(bucket.ToString(), clearing)).ShouldBeOfType<NoContentResult>();

            (await ListedAsync()).Goal.ShouldBeNull();
            (await SummaryAsync()).Goal.ShouldBeNull();
        }
    }

    [Fact]
    public async Task AGoalOfAnUnknownBucket_Is404() =>
        Code(await GoalAsync(Guid.CreateVersion7().ToString(), Body(Month(1))), 404).ShouldBe("bucket.not_found");

    [Fact]
    public async Task AnotherOwnersBucket_Is404_AndKeepsItsGoal()
    {
        await SaveSettingsAsync();
        var bucket = await CreateBucketAsync();
        await SetLimitAsync(bucket);
        (await GoalAsync(bucket.ToString(), Body(Month(1)))).ShouldBeOfType<NoContentResult>();

        Code(await GoalAsync(bucket.ToString(), "{}", OwnerId.From(Guid.NewGuid())), 404).ShouldBe("bucket.not_found");

        (await ListedAsync()).Goal!.TargetMonth.ShouldBe(Month(1));
    }

    [Fact]
    public async Task AGoalBeforeTheFirstRun_Is404SettingsNotFound()
    {
        var bucket = await CreateBucketAsync();

        Code(await GoalAsync(bucket.ToString(), Body(Month(1))), 404).ShouldBe("settings.not_found");
    }

    [Fact]
    public async Task AGoalOfAnArchivedBucket_Is422()
    {
        await SaveSettingsAsync();
        var bucket = await CreateBucketAsync();
        await using (var scope = await ScopeAsync())
        {
            (await ActivatorUtilities.CreateInstance<ArchiveBucketFunction>(scope.ServiceProvider).Run(new DefaultHttpContext().Request, bucket.ToString(), Cancellation))
                .ShouldBeOfType<NoContentResult>();
        }

        Code(await GoalAsync(bucket.ToString(), Body(Month(1))), 422).ShouldBe("bucket.archived");
    }

    [Fact]
    public async Task APastMonth_AndABucketWithoutALimit_Are422()
    {
        await SaveSettingsAsync();
        var bucket = await CreateBucketAsync();

        Code(await GoalAsync(bucket.ToString(), Body(Month(-1))), 422).ShouldBe("goal.month_past");
        Code(await GoalAsync(bucket.ToString(), Body(Month(0))), 422).ShouldBe("goal.limit_required");
        (await ListedAsync()).Goal.ShouldBeNull();
    }

    [Theory]
    [InlineData("""{"targetMonth":"2027-13"}""")]
    [InlineData("""{"targetMonth":"2027-3"}""")]
    [InlineData("""{"targetMonth":"2027-03-01"}""")]
    [InlineData("""{"targetMonth":""}""")]
    [InlineData("""{"targetMonth":202703}""")]
    [InlineData("""{"month":"2027-03"}""")]
    [InlineData("")]
    public async Task AnUnreadableBody_Is400JsonFormat(string json)
    {
        var parameters = Parameters(await GoalAsync(Guid.CreateVersion7().ToString(), json), 400);

        parameters["rule"].ShouldBe(RequestBody.UnreadableRule);
    }

    [Fact]
    public async Task AMalformedId_Is400RouteFormat()
    {
        var parameters = Parameters(await GoalAsync("nope", "{}"), 400);

        (parameters["field"], parameters["rule"]).ShouldBe(("id", "RouteFormat"));
    }

    private static YearMonth Month(int offset) => YearMonth.FromDate(DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(offset));

    private static string Body(YearMonth month) =>
        $$"""{"targetMonth":"{{month.Year.ToString("D4", CultureInfo.InvariantCulture)}}-{{month.Month.ToString("D2", CultureInfo.InvariantCulture)}}"}""";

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

    // A limit of 1000 PLN from today.
    private async Task SetLimitAsync(Guid bucket)
    {
        await using var scope = await ScopeAsync();
        var today = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var request = JsonRequest($$"""{"id":"{{Guid.CreateVersion7()}}","limit":{"amount":"1000","currency":"PLN"},"occurredOn":"{{today}}"}""");
        (await ActivatorUtilities.CreateInstance<SetBucketLimitFunction>(scope.ServiceProvider).Run(request, bucket.ToString(), Cancellation)).ShouldBeOfType<NoContentResult>();
    }

    private async Task<IActionResult> GoalAsync(string id, string json, OwnerId? who = null)
    {
        await using var scope = await ScopeAsync(who);
        return await ActivatorUtilities.CreateInstance<SetBucketGoalFunction>(scope.ServiceProvider).Run(JsonRequest(json), id, Cancellation);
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
