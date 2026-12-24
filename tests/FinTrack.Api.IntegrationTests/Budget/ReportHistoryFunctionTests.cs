using System.Globalization;
using System.Text;
using FinTrack.Api.Budget;
using FinTrack.Api.Http;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Shared.Infrastructure.Mongo;
using FinTrack.Shared.Infrastructure.Owners;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace FinTrack.Api.IntegrationTests.Budget;

/// <summary>
/// The report queries over time (plan 2 step 23) through the Api's own container: net worth, bucket history, plan versus actual and
/// allocation, their route and query values, refusals and the owner's isolation. Each test is a new owner; the owner's time zone is
/// UTC and every amount is in PLN, the reporting currency, so no exchange rate is asked for.
/// </summary>
public sealed class ReportHistoryFunctionTests(ApiFixture fixture)
{
    private readonly OwnerId owner = OwnerId.From(Guid.NewGuid());

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static YearMonth Current => YearMonth.FromDate(DateOnly.FromDateTime(DateTime.UtcNow));

    [Fact]
    public async Task EveryReport_AnswersWithTheOwnersFigures()
    {
        await SaveSettingsAsync(owner);
        var bucket = await CreateBucketAsync(owner);
        await OpenAsync(owner, bucket, "100");
        await CreatePlanAsync(owner, bucket, "500");

        var worth = Ok<NetWorthHistoryDto>(await NetWorthAsync(owner));
        var history = Ok<BucketHistoryDto>(await HistoryAsync(owner, bucket.ToString()));
        var plans = Ok<PlanVersusActualDto>(await PlanVersusActualAsync(owner, $"?bucketId={bucket}"));
        var allocation = Ok<AllocationSharesDto>(await AllocationAsync(owner));

        (worth.From, worth.To).ShouldBe((Current.AddMonths(-11), Current));
        worth.Points.Count.ShouldBe(12);
        worth.Points[^1].Reporting.Amount!.Amount.ShouldBe(100m);
        worth.FirstEntryMonth.ShouldBe(Current);
        (history.BucketId, history.From, history.To).ShouldBe((bucket, Current.AddMonths(-11), Current));
        history.Points[^1].OpeningBalance.Amount.ShouldBe(100m);
        plans.Buckets.ShouldHaveSingleItem().Points[^1].Accrued.Amount.ShouldBe(500m);
        allocation.Total.Amount!.Amount.ShouldBe(100m);
        allocation.Buckets.ShouldHaveSingleItem().Share.ShouldBe(1m);
    }

    [Fact]
    public async Task TheRangeOfTheQuery_IsUsed_ByEveryRangeReport()
    {
        await SaveSettingsAsync(owner);
        var bucket = await CreateBucketAsync(owner);
        var query = "?from=2020-03&to=2020-05";
        var range = (new YearMonth(2020, 3), new YearMonth(2020, 5));

        var worth = Ok<NetWorthHistoryDto>(await NetWorthAsync(owner, query));
        var history = Ok<BucketHistoryDto>(await HistoryAsync(owner, bucket.ToString(), query));
        var plans = Ok<PlanVersusActualDto>(await PlanVersusActualAsync(owner, query));

        (worth.From, worth.To).ShouldBe(range);
        worth.Points.Count.ShouldBe(3);
        (history.From, history.To).ShouldBe(range);
        history.Points.Count.ShouldBe(3);
        (plans.From, plans.To).ShouldBe(range);
        plans.Buckets.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("?from=2026-1", "from")]
    [InlineData("?from=", "from")]
    [InlineData("?to=2026-13", "to")]
    [InlineData("?to=2026-12-01", "to")]
    [InlineData("?from=2026-01&from=2026-02", "from")]
    public async Task AnUnreadableMonth_Is400QueryFormat(string query, string field)
    {
        await SaveSettingsAsync(owner);
        var bucket = await CreateBucketAsync(owner);

        foreach (var result in await RangeReportsAsync(owner, bucket, query))
        {
            ShouldBeRefused(result, field, RequestValues.QueryFormatRule);
        }
    }

    [Theory]
    [InlineData("?bucketId=nope")]
    [InlineData("?bucketId=")]
    public async Task AnUnreadableBucketId_Is400QueryFormat(string query)
    {
        await SaveSettingsAsync(owner);

        ShouldBeRefused(await PlanVersusActualAsync(owner, query), "bucketId", RequestValues.QueryFormatRule);
    }

    [Fact]
    public async Task ARouteIdThatIsNoGuid_Is400RouteFormat()
    {
        await SaveSettingsAsync(owner);

        ShouldBeRefused(await HistoryAsync(owner, "nope"), "id", RequestValues.RouteFormatRule);
    }

    [Fact]
    public async Task UnreadableValues_AreReportedTogether_BeforeTheSettings()
    {
        // No settings saved: these would be settings.not_found.
        Fields(await HistoryAsync(owner, "nope", "?from=x&to=y")).ShouldBe(["id", "from", "to"], ignoreOrder: true);
        Fields(await PlanVersusActualAsync(owner, "?from=x&to=y&bucketId=z")).ShouldBe(["from", "to", "bucketId"], ignoreOrder: true);
        Fields(await NetWorthAsync(owner, "?from=x&to=y")).ShouldBe(["from", "to"], ignoreOrder: true);
    }

    [Theory]
    [InlineData("?from=2020-02&to=2020-01", "MonthOrder")]
    [InlineData("?from=2000-01&to=2020-01", "RangeTooLong")]
    public async Task ARefusedRange_Is400AtFrom(string query, string rule)
    {
        await SaveSettingsAsync(owner);
        var bucket = await CreateBucketAsync(owner);

        foreach (var result in await RangeReportsAsync(owner, bucket, query))
        {
            ShouldBeRefused(result, "from", rule);
        }
    }

    [Fact]
    public async Task AMonthAfterTheCurrentOne_Is422MonthInFuture()
    {
        await SaveSettingsAsync(owner);
        var bucket = await CreateBucketAsync(owner);

        foreach (var result in await RangeReportsAsync(owner, bucket, "?to=" + Current.Next()))
        {
            Code(result, 422).ShouldBe("report.month_in_future");
        }
    }

    [Fact]
    public async Task BeforeTheFirstRun_EveryReportIs404SettingsNotFound()
    {
        var results = await RangeReportsAsync(owner, Guid.CreateVersion7(), string.Empty);

        foreach (var result in (IActionResult[])[.. results, await AllocationAsync(owner)])
        {
            Code(result, 404).ShouldBe("settings.not_found");
        }
    }

    [Fact]
    public async Task AnUnknownBucket_Is404BucketNotFound()
    {
        await SaveSettingsAsync(owner);
        var unknown = Guid.CreateVersion7();

        Code(await HistoryAsync(owner, unknown.ToString()), 404).ShouldBe("bucket.not_found");
        Code(await PlanVersusActualAsync(owner, $"?bucketId={unknown}"), 404).ShouldBe("bucket.not_found");
    }

    [Fact]
    public async Task AnotherOwnersBuckets_NeverShowOrCount_InAnyReport()
    {
        var other = OwnerId.From(Guid.NewGuid());
        await SaveSettingsAsync(owner);
        await SaveSettingsAsync(other);
        var mine = await CreateBucketAsync(owner);
        var theirs = await CreateBucketAsync(other);
        await OpenAsync(owner, mine, "100");
        await OpenAsync(other, theirs, "900");
        await CreatePlanAsync(owner, mine, "10");
        await CreatePlanAsync(other, theirs, "70");

        var worth = Ok<NetWorthHistoryDto>(await NetWorthAsync(owner));
        var plans = Ok<PlanVersusActualDto>(await PlanVersusActualAsync(owner));
        var allocation = Ok<AllocationSharesDto>(await AllocationAsync(owner));

        worth.Points[^1].Currencies.ShouldHaveSingleItem().Amount.Amount.ShouldBe(100m);
        plans.Buckets.ShouldHaveSingleItem().BucketId.ShouldBe(mine);
        plans.Currencies.ShouldHaveSingleItem().Points[^1].Accrued.Amount.ShouldBe(10m);
        allocation.Total.Amount!.Amount.ShouldBe(100m);
        allocation.Buckets.ShouldHaveSingleItem().BucketId.ShouldBe(mine);
        Code(await HistoryAsync(owner, theirs.ToString()), 404).ShouldBe("bucket.not_found");
        Code(await PlanVersusActualAsync(owner, $"?bucketId={theirs}"), 404).ShouldBe("bucket.not_found");
    }

    private static string Today => DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // The three reports with a range, in one go: they refuse the same queries.
    private async Task<IActionResult[]> RangeReportsAsync(OwnerId who, Guid bucket, string query) =>
    [
        await NetWorthAsync(who, query),
        await HistoryAsync(who, bucket.ToString(), query),
        await PlanVersusActualAsync(who, query),
    ];

    private Task<IActionResult> NetWorthAsync(OwnerId who, string query = "") =>
        GetAsync<GetNetWorthHistoryFunction>(who, query, (function, request) => function.Run(request, Cancellation));

    private Task<IActionResult> HistoryAsync(OwnerId who, string id, string query = "") =>
        GetAsync<GetBucketHistoryFunction>(who, query, (function, request) => function.Run(request, id, Cancellation));

    private Task<IActionResult> PlanVersusActualAsync(OwnerId who, string query = "") =>
        GetAsync<GetPlanVersusActualFunction>(who, query, (function, request) => function.Run(request, Cancellation));

    private Task<IActionResult> AllocationAsync(OwnerId who) =>
        GetAsync<GetAllocationSharesFunction>(who, string.Empty, (function, request) => function.Run(request, Cancellation));

    private async Task<IActionResult> GetAsync<TFunction>(OwnerId who, string query, Func<TFunction, HttpRequest, Task<IActionResult>> run)
        where TFunction : class
    {
        await using var scope = await ScopeAsync(who);
        var request = new DefaultHttpContext().Request;
        request.QueryString = new QueryString(query.Length == 0 ? null : query);
        return await run(ActivatorUtilities.CreateInstance<TFunction>(scope.ServiceProvider), request);
    }

    private async Task SaveSettingsAsync(OwnerId who) =>
        await PostAsync<SaveOwnerSettingsFunction>(who, """{"reportingCurrency":"PLN","timeZone":"Etc/UTC","locale":"pl-PL"}""", (function, request) => function.Run(request, Cancellation));

    private async Task<Guid> CreateBucketAsync(OwnerId who)
    {
        var id = Guid.CreateVersion7();
        await PostAsync<CreateBucketFunction>(who, $$"""{"id":"{{id}}","name":"Holiday","currency":"PLN","kind":"Savings"}""", (function, request) => function.Run(request, Cancellation));
        return id;
    }

    private async Task OpenAsync(OwnerId who, Guid bucket, string amount) =>
        await PostAsync<AddOpeningBalanceFunction>(who, $$"""{"id":"{{Guid.CreateVersion7()}}","amount":{"amount":"{{amount}}","currency":"PLN"},"occurredOn":"{{Today}}","bucketId":"{{bucket}}"}""", (function, request) => function.Run(request, Cancellation));

    private async Task CreatePlanAsync(OwnerId who, Guid bucket, string amount) =>
        await PostAsync<CreatePlanFunction>(who, $$"""{"id":"{{Guid.CreateVersion7()}}","bucketId":"{{bucket}}","amount":{"amount":"{{amount}}","currency":"PLN"},"validFrom":"{{Current}}","occurredOn":"{{Today}}"}""", (function, request) => function.Run(request, Cancellation));

    // One write through its own function, in a scope of the owner, as the worker gives each request; it must answer 204.
    private async Task PostAsync<TFunction>(OwnerId who, string json, Func<TFunction, HttpRequest, Task<IActionResult>> run)
        where TFunction : class
    {
        await using var scope = await ScopeAsync(who);
        var request = new DefaultHttpContext().Request;
        request.ContentType = "application/json";
        request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        (await run(ActivatorUtilities.CreateInstance<TFunction>(scope.ServiceProvider), request)).ShouldBeOfType<NoContentResult>();
    }

    // What the worker middleware does per request: indexes once, then the owner.
    private async Task<AsyncServiceScope> ScopeAsync(OwnerId who)
    {
        await fixture.Services.GetRequiredService<MongoIndexRunner>().EnsureCreatedAsync(Cancellation);
        var scope = fixture.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ScopedOwnerContext>().Set(who);
        return scope;
    }

    private static T Ok<T>(IActionResult result) => result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<T>();

    private static void ShouldBeRefused(IActionResult result, string field, string rule)
    {
        var problem = Problem(result, 400);
        problem.Extensions["code"].ShouldBe(ErrorCodes.ValidationFailed);
        var parameters = problem.Extensions["params"].ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>()!;
        (parameters["field"], parameters["rule"]).ShouldBe((field, rule));
    }

    private static IEnumerable<object> Fields(IActionResult result) =>
        Problem(result, 400).Extensions["errors"].ShouldBeAssignableTo<IReadOnlyList<ProblemError>>()!.Select(error => error.Params["field"]);

    private static string Code(IActionResult result, int status) =>
        (string)Problem(result, status).Extensions["code"]!;

    private static ProblemDetails Problem(IActionResult result, int status)
    {
        var objectResult = result.ShouldBeOfType<ObjectResult>();
        objectResult.StatusCode.ShouldBe(status);
        return objectResult.Value.ShouldBeOfType<ProblemDetails>();
    }
}
