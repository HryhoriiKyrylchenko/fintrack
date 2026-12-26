using System.Globalization;
using System.Text;
using System.Text.Json;
using FinTrack.Api.Budget;
using FinTrack.Api.Http;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Plans;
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
/// <c>GET /api/v1/plans</c>, <c>GET /api/v1/plans/{id}</c>, the overview's "needs attention" list and the journal's <c>planId</c>
/// filter (plan 1b step 13) through the Api's own container, with plans written through the real functions: the V1 JSON pinned,
/// every state of a month and every attention kind appearing in a response, the refusals, and owner isolation. The owner's time
/// zone is UTC, so the current month is the month of today in UTC.
/// </summary>
public sealed class PlanReadFunctionTests(ApiFixture fixture)
{
    private readonly OwnerId owner = OwnerId.From(Guid.NewGuid());

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static YearMonth Current => YearMonth.FromDate(DateOnly.FromDateTime(DateTime.UtcNow));

    [Fact]
    public async Task APlan_IsListedAndShownInTheV1Shape_WithPaidPartlyPaidUnpaidAndFutureMonths()
    {
        await SaveSettingsAsync();
        var holiday = await CreateBucketAsync("Holiday");
        var plan = Guid.CreateVersion7();
        var from = Current.AddMonths(-3);
        var to = Current.AddMonths(2);
        (await CreatePlanAsync(plan, holiday, "100", from, to)).ShouldBeOfType<NoContentResult>();
        (await DepositAsync(holiday, "250", from.FirstDay, plan)).ShouldBeOfType<NoContentResult>();

        // 100 a month from three months ago: 400 accrued through now, 250 paid; 150 due, 50 of it from earlier months.
        var head = $"\"id\":\"{plan}\",\"bucketId\":\"{holiday}\",\"amount\":{M("100.00")},\"validFrom\":\"{from}\",\"validTo\":\"{to}\",\"effectiveEnd\":\"{to}\","
            + $"\"status\":\"Active\",\"dueNow\":{M("150.00")},\"shortfall\":{M("50.00")},\"prepaid\":{M("0.00")},\"currentPause\":null";

        var list = (await PlansAsync(string.Empty)).ShouldBeOfType<OkObjectResult>().Value.ShouldBeAssignableTo<IReadOnlyList<PlanDto>>()!;
        JsonSerializer.Serialize(list, FinTrackJson.Options).ShouldBe("[{" + head + "}]");

        var detail = (await PlanAsync(plan.ToString())).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<PlanDetailDto>();
        JsonSerializer.Serialize(detail, FinTrackJson.Options).ShouldBe(
            "{" + head + $",\"versions\":[{{\"id\":\"{plan}\",\"from\":\"{from}\",\"amount\":{M("100.00")},\"supersededInSameMonth\":false}}],\"pauses\":[],\"periods\":["
            + Row(from, "100.00", "100.00", "Paid", "0.00") + ","
            + Row(from.Next(), "100.00", "100.00", "Paid", "0.00") + ","
            + Row(Current.Previous(), "100.00", "50.00", "PartlyPaid", "0.00") + ","
            + Row(Current, "100.00", "0.00", "Unpaid", "0.00") + ","
            + Row(Current.Next(), "100.00", "0.00", "Future", "0.00") + ","
            + Row(to, "100.00", "0.00", "Future", "0.00") + "]}");
    }

    [Fact]
    public async Task APauseOfEachMode_AppearsAsPausedAndSkipped_AndAsTheCurrentPause()
    {
        await SaveSettingsAsync();
        var holiday = await CreateBucketAsync("Holiday");
        var plan = Guid.CreateVersion7();
        (await CreatePlanAsync(plan, holiday, "100", Current, Current.AddMonths(4))).ShouldBeOfType<NoContentResult>();
        var shift = Guid.CreateVersion7();
        (await PauseAsync(plan, shift, Current.Next(), Current.Next(), "Shift")).ShouldBeOfType<NoContentResult>();
        var skip = Guid.CreateVersion7();
        (await PauseAsync(plan, skip, Current, Current, "Skip")).ShouldBeOfType<NoContentResult>();

        // The skip pause covers this month: the plan is paused now, and its first row is Skipped; the shift pause moves the end by one month.
        var detail = (await PlanAsync(plan.ToString())).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<PlanDetailDto>();

        detail.Status.ShouldBe(PlanStatus.Paused);
        detail.CurrentPause.ShouldBe(new PlanPauseDto(skip, Current, Current, PauseMode.Skip));
        detail.Pauses.ShouldBe([new PlanPauseDto(skip, Current, Current, PauseMode.Skip), new PlanPauseDto(shift, Current.Next(), Current.Next(), PauseMode.Shift)], ignoreOrder: true);
        detail.EffectiveEnd.ShouldBe(Current.AddMonths(5));
        detail.Periods.Select(row => (row.Month, row.State)).ShouldBe(
        [
            (Current, PlanPeriodState.Skipped),
            (Current.AddMonths(1), PlanPeriodState.Paused),
            (Current.AddMonths(2), PlanPeriodState.Future),
            (Current.AddMonths(3), PlanPeriodState.Future),
            (Current.AddMonths(4), PlanPeriodState.Future),
            (Current.AddMonths(5), PlanPeriodState.Future),
        ]);
    }

    [Fact]
    public async Task AWaiver_ShowsAsAWaivedMonth_WithTheWaivedPartOfWhatWasSettled()
    {
        await SaveSettingsAsync();
        var holiday = await CreateBucketAsync("Holiday");
        var plan = Guid.CreateVersion7();
        (await CreatePlanAsync(plan, holiday, "100", Current.AddMonths(-2), null)).ShouldBeOfType<NoContentResult>();
        (await DepositAsync(holiday, "50", Current.AddMonths(-2).FirstDay, plan)).ShouldBeOfType<NoContentResult>();
        (await WaiveAsync(plan, "150")).ShouldBeOfType<NoContentResult>();

        var detail = (await PlanAsync(plan.ToString())).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<PlanDetailDto>();

        detail.Shortfall.ShouldBe(Money("0.00"));
        detail.Periods.ShouldBe(
        [
            new PlanPeriodDto(Current.AddMonths(-2), Money("100.00"), Money("100.00"), PlanPeriodState.Waived, Money("50.00")),
            new PlanPeriodDto(Current.AddMonths(-1), Money("100.00"), Money("100.00"), PlanPeriodState.Waived, Money("100.00")),
            new PlanPeriodDto(Current, Money("100.00"), Money("0.00"), PlanPeriodState.Unpaid, Money("0.00")),
        ]);
    }

    [Fact]
    public async Task AMonthTheLimitLeftNoRoomFor_ShowsAsCappedByLimit_AndTheStatusIsLimitReached()
    {
        await SaveSettingsAsync();
        var car = await CreateBucketAsync("Car");
        (await SetLimitAsync(car, "300", Current.Previous().FirstDay)).ShouldBeOfType<NoContentResult>();
        (await DepositAsync(car, "300", Current.Previous().FirstDay, null)).ShouldBeOfType<NoContentResult>();
        var plan = Guid.CreateVersion7();
        (await CreatePlanAsync(plan, car, "100", Current, null)).ShouldBeOfType<NoContentResult>();

        var detail = (await PlanAsync(plan.ToString())).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<PlanDetailDto>();

        detail.Status.ShouldBe(PlanStatus.LimitReached);
        detail.Periods.ShouldBe([new PlanPeriodDto(Current, Money("0.00"), Money("0.00"), PlanPeriodState.CappedByLimit, Money("0.00"))]);
    }

    [Fact]
    public async Task ThePlansList_FiltersByBucket_AndHidesEndedPlansThatOweNothingUnlessAsked()
    {
        await SaveSettingsAsync();
        var holiday = await CreateBucketAsync("Holiday");
        var car = await CreateBucketAsync("Car");
        var running = Guid.CreateVersion7();
        var done = Guid.CreateVersion7();
        (await CreatePlanAsync(running, holiday, "10", Current, null)).ShouldBeOfType<NoContentResult>();
        (await CreatePlanAsync(done, holiday, "10", Current.AddMonths(-1), Current.AddMonths(-1))).ShouldBeOfType<NoContentResult>();
        (await DepositAsync(holiday, "10", Current.Previous().FirstDay, done)).ShouldBeOfType<NoContentResult>();
        var other = Guid.CreateVersion7();
        (await CreatePlanAsync(other, car, "5", Current, null)).ShouldBeOfType<NoContentResult>();

        Ids(await PlansAsync(string.Empty)).ShouldBe([running, other]);
        Ids(await PlansAsync("?includeEnded=true")).ShouldBe([running, done, other]);
        Ids(await PlansAsync($"?bucketId={holiday}&includeEnded=true")).ShouldBe([running, done]);
        Ids(await PlansAsync($"?bucketId={car}")).ShouldBe([other]);
    }

    [Fact]
    public async Task TheOverview_ListsEveryAttentionKind_InOrder_AndTheBucketsCarryTheirLimitAndDue()
    {
        await SaveSettingsAsync();
        var holiday = await CreateBucketAsync("Holiday");
        var cushion = await CreateBucketAsync("Cushion");
        var car = await CreateBucketAsync("Car");
        var older = Current.AddMonths(-2);
        var previous = Current.Previous();

        var shortfallPlan = Guid.CreateVersion7();
        (await CreatePlanAsync(shortfallPlan, holiday, "100", older, null)).ShouldBeOfType<NoContentResult>();

        (await DepositAsync(cushion, "1000", Current.AddMonths(-3).FirstDay, null)).ShouldBeOfType<NoContentResult>();
        var loan = Guid.CreateVersion7();
        (await BorrowAsync(loan, cushion, "600", older.FirstDay)).ShouldBeOfType<NoContentResult>();
        (await SetRepaymentPlanAsync(loan, "100", older)).ShouldBeOfType<NoContentResult>();

        (await SetLimitAsync(car, "300", previous.FirstDay)).ShouldBeOfType<NoContentResult>();
        (await DepositAsync(car, "300", previous.FirstDay, null)).ShouldBeOfType<NoContentResult>();
        var limitPlan = Guid.CreateVersion7();
        (await CreatePlanAsync(limitPlan, car, "100", Current, null)).ShouldBeOfType<NoContentResult>();

        var overview = (await OverviewAsync()).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<BudgetOverviewDto>();

        JsonSerializer.Serialize(overview.Attention, FinTrackJson.Options).ShouldBe(
            "[" + $"{{\"kind\":\"PlanShortfall\",\"bucketId\":\"{holiday}\",\"planId\":\"{shortfallPlan}\",\"loanId\":null,\"amount\":{M("200.00")},\"since\":\"{older}\"}},"
            + $"{{\"kind\":\"RepaymentBehind\",\"bucketId\":\"{cushion}\",\"planId\":null,\"loanId\":\"{loan}\",\"amount\":{M("200.00")},\"since\":\"{older}\"}},"
            + $"{{\"kind\":\"LimitReached\",\"bucketId\":\"{car}\",\"planId\":\"{limitPlan}\",\"loanId\":null,\"amount\":{M("300.00")},\"since\":\"{previous}\"}}" + "]");

        var carSummary = overview.Buckets.Single(bucket => bucket.Id == car);
        carSummary.Limit.ShouldBe(Money("300.00"));
        carSummary.LimitReached.ShouldBeTrue();
        carSummary.DueByPlans.ShouldBe(Money("0.00"));
        var holidaySummary = overview.Buckets.Single(bucket => bucket.Id == holiday);
        holidaySummary.Limit.ShouldBeNull();
        holidaySummary.LimitReached.ShouldBeFalse();
        holidaySummary.DueByPlans.ShouldBe(Money("300.00"));
        holidaySummary.Shortfall.ShouldBe(Money("200.00"));
    }

    [Fact]
    public async Task TheJournal_KeepsOnlyThePlansEntries_WhenAskedByPlanId()
    {
        await SaveSettingsAsync();
        var holiday = await CreateBucketAsync("Holiday");
        var plan = Guid.CreateVersion7();
        var other = Guid.CreateVersion7();
        (await CreatePlanAsync(plan, holiday, "100", Current, null)).ShouldBeOfType<NoContentResult>();
        (await CreatePlanAsync(other, holiday, "10", Current, null)).ShouldBeOfType<NoContentResult>();
        (await PauseAsync(plan, Guid.CreateVersion7(), Current.Next(), Current.Next(), "Shift")).ShouldBeOfType<NoContentResult>();
        (await DepositAsync(holiday, "40", Current.FirstDay, plan)).ShouldBeOfType<NoContentResult>();
        (await DepositAsync(holiday, "5", Current.FirstDay, other)).ShouldBeOfType<NoContentResult>();
        (await DepositAsync(holiday, "1", Current.FirstDay, null)).ShouldBeOfType<NoContentResult>();

        var page = (await JournalAsync($"?planId={plan}")).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<JournalPageDto>();

        page.Entries.Select(entry => entry.Type).ShouldBe([JournalEntryType.Deposit, JournalEntryType.PlanPaused, JournalEntryType.PlanCreated], ignoreOrder: true);
        page.Entries.ShouldAllBe(entry => entry.PlanId == plan);
    }

    [Fact]
    public async Task BeforeTheFirstRun_BothQueriesAre404SettingsNotFound()
    {
        Code(await PlansAsync(string.Empty), 404).ShouldBe("settings.not_found");
        Code(await PlanAsync(Guid.CreateVersion7().ToString()), 404).ShouldBe("settings.not_found");
    }

    [Fact]
    public async Task AnUnknownPlan_OrBucket_Is404()
    {
        await SaveSettingsAsync();

        Code(await PlanAsync(Guid.CreateVersion7().ToString()), 404).ShouldBe("plan.not_found");
        Code(await PlansAsync($"?bucketId={Guid.CreateVersion7()}"), 404).ShouldBe("bucket.not_found");
        Code(await JournalAsync($"?planId={Guid.CreateVersion7()}"), 404).ShouldBe("plan.not_found");
    }

    [Fact]
    public async Task AReversedPlan_IsNoPlan_ButItsJournalStaysReadable()
    {
        await SaveSettingsAsync();
        var holiday = await CreateBucketAsync("Holiday");
        var plan = Guid.CreateVersion7();
        (await CreatePlanAsync(plan, holiday, "10", Current, null)).ShouldBeOfType<NoContentResult>();
        (await ReverseAsync(plan)).ShouldBeOfType<NoContentResult>();

        Code(await PlanAsync(plan.ToString()), 404).ShouldBe("plan.not_found");
        Ids(await PlansAsync("?includeEnded=true")).ShouldBeEmpty();
        var page = (await JournalAsync($"?planId={plan}")).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<JournalPageDto>();
        page.Entries.Select(entry => entry.Type).ShouldBe([JournalEntryType.Reversal, JournalEntryType.PlanCreated]);
    }

    [Theory]
    [InlineData("plans", "?includeEnded=yes", "includeEnded")]
    [InlineData("plans", "?bucketId=not-a-guid", "bucketId")]
    [InlineData("journal", "?planId=not-a-guid", "planId")]
    public async Task AQueryValueThatCannotBeRead_Is400QueryFormat(string function, string query, string field)
    {
        await SaveSettingsAsync();

        var problem = Problem(function == "plans" ? await PlansAsync(query) : await JournalAsync(query), 400);

        problem.Extensions["code"].ShouldBe(ErrorCodes.ValidationFailed);
        Params(problem)["field"].ShouldBe(field);
        Params(problem)["rule"].ShouldBe(RequestValues.QueryFormatRule);
    }

    [Fact]
    public async Task APlanIdThatIsNotAGuid_Is400RouteFormat()
    {
        await SaveSettingsAsync();

        var problem = Problem(await PlanAsync("not-a-guid"), 400);

        problem.Extensions["code"].ShouldBe(ErrorCodes.ValidationFailed);
        (Params(problem)["field"], Params(problem)["rule"]).ShouldBe(("id", RequestValues.RouteFormatRule));
    }

    [Fact]
    public async Task AnotherOwner_NeverSeesThePlan_OrItsAttention()
    {
        await SaveSettingsAsync();
        var holiday = await CreateBucketAsync("Holiday");
        var plan = Guid.CreateVersion7();
        (await CreatePlanAsync(plan, holiday, "100", Current.AddMonths(-2), null)).ShouldBeOfType<NoContentResult>();
        (await OverviewAsync()).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<BudgetOverviewDto>().Attention.ShouldHaveSingleItem();

        var stranger = OwnerId.From(Guid.NewGuid());
        await SaveSettingsAsync(stranger);

        Code(await PlanAsync(plan.ToString(), stranger), 404).ShouldBe("plan.not_found");
        Ids(await PlansAsync("?includeEnded=true", stranger)).ShouldBeEmpty();
        Code(await PlansAsync($"?bucketId={holiday}", stranger), 404).ShouldBe("bucket.not_found");
        Code(await JournalAsync($"?planId={plan}", stranger), 404).ShouldBe("plan.not_found");
        (await OverviewAsync(stranger)).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<BudgetOverviewDto>().Attention.ShouldBeEmpty();
    }

    private static string M(string amount) => $"{{\"amount\":\"{amount}\",\"currency\":\"PLN\"}}";

    private static Shared.Kernel.Monetary.Money Money(string amount) => Shared.Kernel.Monetary.Money.From(decimal.Parse(amount, CultureInfo.InvariantCulture), Shared.Kernel.Monetary.Currency.Pln);

    private static string Row(YearMonth month, string accrued, string settled, string state, string waived) =>
        $"{{\"month\":\"{month}\",\"accrued\":{M(accrued)},\"settled\":{M(settled)},\"state\":\"{state}\",\"waived\":{M(waived)}}}";

    private static List<Guid> Ids(IActionResult result) =>
        [.. result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeAssignableTo<IReadOnlyList<PlanDto>>()!.Select(plan => plan.Id)];

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Today => Day(DateOnly.FromDateTime(DateTime.UtcNow));

    private async Task<IActionResult> PlansAsync(string query, OwnerId? who = null)
    {
        await using var scope = await ScopeAsync(who);
        var request = new DefaultHttpContext().Request;
        request.QueryString = new QueryString(query.Length == 0 ? null : query);
        return await ActivatorUtilities.CreateInstance<GetPlansFunction>(scope.ServiceProvider).Run(request, Cancellation);
    }

    private async Task<IActionResult> PlanAsync(string id, OwnerId? who = null)
    {
        await using var scope = await ScopeAsync(who);
        return await ActivatorUtilities.CreateInstance<GetPlanFunction>(scope.ServiceProvider).Run(new DefaultHttpContext().Request, id, Cancellation);
    }

    private async Task<IActionResult> JournalAsync(string query, OwnerId? who = null)
    {
        await using var scope = await ScopeAsync(who);
        var request = new DefaultHttpContext().Request;
        request.QueryString = new QueryString(query);
        return await ActivatorUtilities.CreateInstance<GetJournalFunction>(scope.ServiceProvider).Run(request, Cancellation);
    }

    private async Task<IActionResult> OverviewAsync(OwnerId? who = null)
    {
        await using var scope = await ScopeAsync(who);
        return await ActivatorUtilities.CreateInstance<GetBudgetOverviewFunction>(scope.ServiceProvider).Run(new DefaultHttpContext().Request, Cancellation);
    }

    private async Task SaveSettingsAsync(OwnerId? who = null)
    {
        await using var scope = await ScopeAsync(who);
        var request = JsonRequest("""{"reportingCurrency":"PLN","timeZone":"Etc/UTC","locale":"pl-PL"}""");
        (await ActivatorUtilities.CreateInstance<SaveOwnerSettingsFunction>(scope.ServiceProvider).Run(request, Cancellation)).ShouldBeOfType<NoContentResult>();
    }

    private async Task<Guid> CreateBucketAsync(string name)
    {
        var id = Guid.CreateVersion7();
        await using var scope = await ScopeAsync();
        var request = JsonRequest($$"""{"id":"{{id}}","name":"{{name}}","currency":"PLN","kind":"Savings"}""");
        (await ActivatorUtilities.CreateInstance<CreateBucketFunction>(scope.ServiceProvider).Run(request, Cancellation)).ShouldBeOfType<NoContentResult>();
        return id;
    }

    private async Task<IActionResult> DepositAsync(Guid bucket, string amount, DateOnly day, Guid? plan)
    {
        await using var scope = await ScopeAsync();
        var planPart = plan is { } id ? $",\"planId\":\"{id}\"" : string.Empty;
        var request = JsonRequest($$"""{"id":"{{Guid.CreateVersion7()}}","amount":{"amount":"{{amount}}","currency":"PLN"},"occurredOn":"{{Day(day)}}","bucketId":"{{bucket}}"{{planPart}}}""");
        return await ActivatorUtilities.CreateInstance<AddDepositFunction>(scope.ServiceProvider).Run(request, Cancellation);
    }

    private async Task<IActionResult> CreatePlanAsync(Guid id, Guid bucket, string amount, YearMonth from, YearMonth? to)
    {
        await using var scope = await ScopeAsync();
        var end = to is { } month ? $",\"validTo\":\"{month}\"" : string.Empty;
        var request = JsonRequest($$"""{"id":"{{id}}","bucketId":"{{bucket}}","amount":{"amount":"{{amount}}","currency":"PLN"},"validFrom":"{{from}}","occurredOn":"{{Today}}"{{end}}}""");
        return await ActivatorUtilities.CreateInstance<CreatePlanFunction>(scope.ServiceProvider).Run(request, Cancellation);
    }

    private async Task<IActionResult> PauseAsync(Guid plan, Guid pause, YearMonth from, YearMonth? to, string mode)
    {
        await using var scope = await ScopeAsync();
        var end = to is { } month ? $",\"to\":\"{month}\"" : string.Empty;
        var request = JsonRequest($$"""{"id":"{{pause}}","from":"{{from}}","mode":"{{mode}}","occurredOn":"{{Today}}"{{end}}}""");
        return await ActivatorUtilities.CreateInstance<PausePlanFunction>(scope.ServiceProvider).Run(request, plan.ToString(), Cancellation);
    }

    private async Task<IActionResult> WaiveAsync(Guid plan, string amount)
    {
        await using var scope = await ScopeAsync();
        var request = JsonRequest($$"""{"id":"{{Guid.CreateVersion7()}}","amount":{"amount":"{{amount}}","currency":"PLN"},"occurredOn":"{{Today}}","note":"Agreed"}""");
        return await ActivatorUtilities.CreateInstance<WaiveShortfallFunction>(scope.ServiceProvider).Run(request, plan.ToString(), Cancellation);
    }

    private async Task<IActionResult> SetLimitAsync(Guid bucket, string limit, DateOnly day)
    {
        await using var scope = await ScopeAsync();
        var request = JsonRequest($$"""{"id":"{{Guid.CreateVersion7()}}","limit":{"amount":"{{limit}}","currency":"PLN"},"occurredOn":"{{Day(day)}}"}""");
        return await ActivatorUtilities.CreateInstance<SetBucketLimitFunction>(scope.ServiceProvider).Run(request, bucket.ToString(), Cancellation);
    }

    private async Task<IActionResult> BorrowAsync(Guid loan, Guid lender, string amount, DateOnly day)
    {
        await using var scope = await ScopeAsync();
        var request = JsonRequest($$"""{"id":"{{loan}}","lenderBucketId":"{{lender}}","principal":{"amount":"{{amount}}","currency":"PLN"},"occurredOn":"{{Day(day)}}"}""");
        return await ActivatorUtilities.CreateInstance<AddBorrowFunction>(scope.ServiceProvider).Run(request, Cancellation);
    }

    private async Task<IActionResult> SetRepaymentPlanAsync(Guid loan, string amount, YearMonth from)
    {
        await using var scope = await ScopeAsync();
        var request = JsonRequest($$"""{"id":"{{Guid.CreateVersion7()}}","amount":{"amount":"{{amount}}","currency":"PLN"},"from":"{{from}}","occurredOn":"{{Today}}"}""");
        return await ActivatorUtilities.CreateInstance<SetRepaymentPlanFunction>(scope.ServiceProvider).Run(request, loan.ToString(), Cancellation);
    }

    private async Task<IActionResult> ReverseAsync(Guid entry)
    {
        await using var scope = await ScopeAsync();
        var request = JsonRequest($$"""{"id":"{{Guid.CreateVersion7()}}","reversedEntryId":"{{entry}}","occurredOn":"{{Today}}"}""");
        return await ActivatorUtilities.CreateInstance<ReverseEntryFunction>(scope.ServiceProvider).Run(request, Cancellation);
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

    private static IReadOnlyDictionary<string, object> Params(ProblemDetails problem) =>
        problem.Extensions["params"].ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>()!;

    private static string Code(IActionResult result, int status) => (string)Problem(result, status).Extensions["code"]!;

    private static ProblemDetails Problem(IActionResult result, int status)
    {
        var objectResult = result.ShouldBeOfType<ObjectResult>();
        objectResult.StatusCode.ShouldBe(status);
        return objectResult.Value.ShouldBeOfType<ProblemDetails>();
    }
}
