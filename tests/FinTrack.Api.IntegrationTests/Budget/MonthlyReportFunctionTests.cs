using System.Globalization;
using System.Text;
using System.Text.Json;
using FinTrack.Api.Budget;
using FinTrack.Api.Http;
using FinTrack.Budget.Application.Reports;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Shared.Infrastructure.Mongo;
using FinTrack.Shared.Infrastructure.Owners;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Json;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace FinTrack.Api.IntegrationTests.Budget;

/// <summary>
/// <c>GET /api/v1/reports/monthly</c> (plan 2 step 8) through the Api's own container: the answer's JSON (camelCase, amounts as strings with
/// their scale, days as <c>yyyy-MM-dd</c>, the month as <c>yyyy-MM</c>, the pause mode as a name), the <c>month</c> query, its refusals and the
/// owner's isolation. Each test is a new owner; the owner's time zone is UTC and every amount is in PLN, the reporting currency, so no
/// exchange rate is asked for.
/// </summary>
public sealed class MonthlyReportFunctionTests(ApiFixture fixture)
{
    private readonly OwnerId owner = OwnerId.From(Guid.NewGuid());

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private static YearMonth Current => YearMonth.FromDate(Today);

    [Fact]
    public async Task TheAnswer_IsJson_WithAmountsAsStrings_APlanRow_AndTheReportingSummary()
    {
        await SaveSettingsAsync(owner);
        var bucket = await CreateBucketAsync(owner);
        await PostAsync<AddOpeningBalanceFunction>(owner, $$"""{"id":"{{Guid.CreateVersion7()}}","amount":{"amount":"100","currency":"PLN"},"occurredOn":"{{Day(0)}}","bucketId":"{{bucket}}"}""", (function, request) => function.Run(request, Cancellation));
        await PostAsync<AddDepositFunction>(owner, $$"""{"id":"{{Guid.CreateVersion7()}}","amount":{"amount":"50","currency":"PLN"},"occurredOn":"{{Day(0)}}","bucketId":"{{bucket}}"}""", (function, request) => function.Run(request, Cancellation));
        var plan = Guid.CreateVersion7();
        await PostAsync<CreatePlanFunction>(owner, $$"""{"id":"{{plan}}","bucketId":"{{bucket}}","amount":{"amount":"500","currency":"PLN"},"validFrom":"{{Current}}","occurredOn":"{{Day(0)}}"}""", (function, request) => function.Run(request, Cancellation));
        await PausePlanAsync(owner, plan, $$"""{"id":"{{Guid.CreateVersion7()}}","from":"{{Current}}","to":"{{Current}}","mode":"Skip","occurredOn":"{{Day(0)}}"}""");

        var report = Report(await ReportAsync(owner));

        var zero = Pln("0.00");
        var startDay = Current.FirstDay.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        JsonSerializer.Serialize(report, FinTrackJson.Options).ShouldBe(
            "{\"month\":\"" + Current + "\",\"startDay\":\"" + startDay + "\",\"endDay\":\"" + Day(0) + "\",\"knownOn\":\"" + Day(0) + "\",\"reportingCurrency\":\"PLN\","
            + "\"currencies\":[{\"currency\":\"PLN\",\"netWorthStart\":" + zero + ",\"netWorthEnd\":" + Pln("150.00") + ",\"netWorthChange\":" + Pln("150.00")
            + ",\"income\":" + Pln("50.00") + ",\"openingBalances\":" + Pln("100.00") + ",\"spends\":" + zero + ",\"transfersIn\":" + zero + ",\"transfersOut\":" + zero
            + ",\"adjustmentsUp\":" + zero + ",\"adjustmentsDown\":" + zero + ",\"loansOpened\":" + zero + ",\"loansOpenedToOutside\":" + zero
            + ",\"loansRepaid\":" + zero + ",\"loansRepaidFromOutside\":" + zero + ",\"waived\":" + zero + ",\"startConversion\":null,\"endConversion\":null,"
            + "\"plans\":[{\"planId\":\"" + plan + "\",\"bucketId\":\"" + bucket + "\",\"bucketName\":\"Holiday\",\"accrued\":" + zero + ",\"contributed\":" + zero
            + ",\"waived\":" + zero + ",\"shortfallCarried\":" + zero + ",\"paused\":\"Skip\"}]}],"
            + "\"reporting\":{\"start\":{\"amount\":" + zero + ",\"rateDate\":null,\"unavailableReason\":null},\"end\":{\"amount\":" + Pln("150.00")
            + ",\"rateDate\":null,\"unavailableReason\":null},\"change\":" + Pln("150.00") + "}}");
    }

    [Fact]
    public async Task WithoutAMonth_TheAnswerIsForTheCurrentOne_AndAMonthWithoutEntriesHasNoSections()
    {
        await SaveSettingsAsync(owner);

        var report = Report(await ReportAsync(owner));
        var earlier = Report(await ReportAsync(owner, "?month=2020-03"));

        report.Month.ShouldBe(Current);
        report.EndDay.ShouldBe(Today);
        earlier.Month.ShouldBe(new YearMonth(2020, 3));
        earlier.Currencies.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("?month=2026-1")]
    [InlineData("?month=2026-13")]
    [InlineData("?month=202612")]
    [InlineData("?month=2026-12-01")]
    [InlineData("?month=december")]
    [InlineData("?month=%202026-12")]
    [InlineData("?month=2026-12&month=2026-11")]
    public async Task AnUnreadableMonth_Is400QueryFormat(string query)
    {
        await SaveSettingsAsync(owner);

        var problem = Problem(await ReportAsync(owner, query), 400);

        problem.Extensions["code"].ShouldBe(ErrorCodes.ValidationFailed);
        var parameters = problem.Extensions["params"].ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>()!;
        parameters["field"].ShouldBe("month");
        parameters["rule"].ShouldBe(RequestValues.QueryFormatRule);
    }

    [Fact]
    public async Task TheFirstMonth_Is400MonthRange()
    {
        await SaveSettingsAsync(owner);

        var problem = Problem(await ReportAsync(owner, "?month=0001-01"), 400);

        problem.Extensions["code"].ShouldBe(ErrorCodes.ValidationFailed);
        var parameters = problem.Extensions["params"].ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>()!;
        parameters["field"].ShouldBe("month");
        parameters["rule"].ShouldBe(GetMonthlyReportValidator.MonthRange);
    }

    [Fact]
    public async Task AMonthAfterTheCurrentOne_Is422MonthInFuture()
    {
        await SaveSettingsAsync(owner);

        Code(await ReportAsync(owner, "?month=" + Current.Next()), 422).ShouldBe("report.month_in_future");
        Code(await ReportAsync(owner, "?month=9999-12"), 422).ShouldBe("report.month_in_future");
    }

    [Fact]
    public async Task BeforeTheFirstRun_Is404SettingsNotFound() =>
        Code(await ReportAsync(owner), 404).ShouldBe("settings.not_found");

    [Fact]
    public async Task AnotherOwnersBuckets_NeverCount_InEitherDirection()
    {
        var other = OwnerId.From(Guid.NewGuid());
        await SaveSettingsAsync(owner);
        await SaveSettingsAsync(other);
        var mine = await CreateBucketAsync(owner);
        var theirs = await CreateBucketAsync(other);
        await PostAsync<AddOpeningBalanceFunction>(owner, $$"""{"id":"{{Guid.CreateVersion7()}}","amount":{"amount":"100","currency":"PLN"},"occurredOn":"{{Day(0)}}","bucketId":"{{mine}}"}""", (function, request) => function.Run(request, Cancellation));
        await PostAsync<AddOpeningBalanceFunction>(other, $$"""{"id":"{{Guid.CreateVersion7()}}","amount":{"amount":"900","currency":"PLN"},"occurredOn":"{{Day(0)}}","bucketId":"{{theirs}}"}""", (function, request) => function.Run(request, Cancellation));

        var mineReport = Report(await ReportAsync(owner)).Currencies.ShouldHaveSingleItem();
        var theirReport = Report(await ReportAsync(other)).Currencies.ShouldHaveSingleItem();

        mineReport.NetWorthEnd.Amount.ShouldBe(100m);
        mineReport.OpeningBalances.Amount.ShouldBe(100m);
        theirReport.NetWorthEnd.Amount.ShouldBe(900m);
        theirReport.OpeningBalances.Amount.ShouldBe(900m);
    }

    private static string Day(int offset) => DateOnly.FromDateTime(DateTime.UtcNow.AddDays(offset)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Pln(string amount) => "{\"amount\":\"" + amount + "\",\"currency\":\"PLN\"}";

    private async Task SaveSettingsAsync(OwnerId who) =>
        await PostAsync<SaveOwnerSettingsFunction>(who, """{"reportingCurrency":"PLN","timeZone":"Etc/UTC","locale":"pl-PL"}""", (function, request) => function.Run(request, Cancellation));

    private async Task<Guid> CreateBucketAsync(OwnerId who)
    {
        var id = Guid.CreateVersion7();
        await PostAsync<CreateBucketFunction>(who, $$"""{"id":"{{id}}","name":"Holiday","currency":"PLN","kind":"Savings"}""", (function, request) => function.Run(request, Cancellation));
        return id;
    }

    // One write through its own function, in a scope of the owner, as the worker gives each request; it must answer 204.
    private async Task PostAsync<TFunction>(OwnerId who, string json, Func<TFunction, HttpRequest, Task<IActionResult>> run)
        where TFunction : class
    {
        await using var scope = await ScopeAsync(who);
        var result = await run(ActivatorUtilities.CreateInstance<TFunction>(scope.ServiceProvider), JsonRequest(json));
        result.ShouldBeOfType<NoContentResult>();
    }

    private async Task PausePlanAsync(OwnerId who, Guid plan, string json)
    {
        await using var scope = await ScopeAsync(who);
        var result = await ActivatorUtilities.CreateInstance<PausePlanFunction>(scope.ServiceProvider).Run(JsonRequest(json), plan.ToString(), Cancellation);
        result.ShouldBeOfType<NoContentResult>();
    }

    private async Task<IActionResult> ReportAsync(OwnerId who, string query = "")
    {
        await using var scope = await ScopeAsync(who);
        var request = new DefaultHttpContext().Request;
        request.QueryString = new QueryString(query.Length == 0 ? null : query);
        return await ActivatorUtilities.CreateInstance<GetMonthlyReportFunction>(scope.ServiceProvider).Run(request, Cancellation);
    }

    // What the worker middleware does per request: indexes once, then the owner.
    private async Task<AsyncServiceScope> ScopeAsync(OwnerId who)
    {
        await fixture.Services.GetRequiredService<MongoIndexRunner>().EnsureCreatedAsync(Cancellation);
        var scope = fixture.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ScopedOwnerContext>().Set(who);
        return scope;
    }

    private static HttpRequest JsonRequest(string json)
    {
        var request = new DefaultHttpContext().Request;
        request.ContentType = "application/json";
        request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return request;
    }

    private static MonthlyReportDto Report(IActionResult result) =>
        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<MonthlyReportDto>();

    private static string Code(IActionResult result, int status) =>
        (string)Problem(result, status).Extensions["code"]!;

    private static ProblemDetails Problem(IActionResult result, int status)
    {
        var objectResult = result.ShouldBeOfType<ObjectResult>();
        objectResult.StatusCode.ShouldBe(status);
        return objectResult.Value.ShouldBeOfType<ProblemDetails>();
    }
}
