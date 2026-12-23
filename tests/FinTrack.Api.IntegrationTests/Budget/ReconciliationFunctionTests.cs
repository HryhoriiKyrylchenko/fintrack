using System.Globalization;
using System.Text;
using System.Text.Json;
using FinTrack.Api.Accounts;
using FinTrack.Api.Budget;
using FinTrack.Api.Http;
using FinTrack.Budget.Contracts.V1.Reconciliation;
using FinTrack.Shared.Infrastructure.Mongo;
using FinTrack.Shared.Infrastructure.Owners;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Json;
using FinTrack.Shared.Kernel.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace FinTrack.Api.IntegrationTests.Budget;

/// <summary>
/// <c>GET /api/v1/reconciliation</c> (plan 2 step 4) through the Api's own container: the answer's JSON (camelCase, amounts as strings
/// with their scale, days as <c>yyyy-MM-dd</c>, the direction as a name), the <c>asOf</c> query, its refusals and the owner's isolation.
/// The balances are recorded through the Accounts functions, and Budget's handler reads them by sending Accounts' contract query
/// <c>GetAccountBalancesOn</c> through the Api's source-generated mediator (plan 2 step 17, C22).
/// Each test is a new owner; the owner's time zone is UTC.
/// </summary>
public sealed class ReconciliationFunctionTests(ApiFixture fixture)
{
    private readonly OwnerId owner = OwnerId.From(Guid.NewGuid());

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheAnswer_IsJson_WithAmountsAsStrings_AndAnIncreaseOnUnallocated()
    {
        await SaveSettingsAsync(owner);
        await OpeningBalanceAsync(owner, "unallocated", "PLN", "100", -3);
        var bank = await CreateAccountAsync(owner, "Main bank", "PLN");
        await RecordAsync(owner, bank, "130", Day(-1));

        var rows = Rows(await ReconcileAsync(owner));
        var unallocated = rows.ShouldHaveSingleItem().Rest.BucketIds.ShouldHaveSingleItem();

        JsonSerializer.Serialize(rows, FinTrackJson.Options).ShouldBe(
            "[{\"currency\":\"PLN\",\"bucketsAvailable\":{\"amount\":\"100.00\",\"currency\":\"PLN\"},\"accounts\":[{\"accountId\":\"" + bank
            + "\",\"balance\":{\"amount\":\"130.00\",\"currency\":\"PLN\"},\"observedOn\":\"" + Day(-1) + "\",\"purpose\":\"Savings\"}],"
            + "\"difference\":{\"amount\":\"30.00\",\"currency\":\"PLN\"},\"reason\":null,\"mixedDates\":false,"
            + "\"proposedAdjustment\":{\"unallocated\":\"PLN\",\"amount\":{\"amount\":\"30.00\",\"currency\":\"PLN\"},\"direction\":\"Increase\",\"bucketId\":null},"
            + "\"unbudgeted\":{\"amount\":\"0.00\",\"currency\":\"PLN\"},\"groups\":[],"
            + "\"rest\":{\"bucketIds\":[\"" + unallocated + "\"],\"accounts\":[{\"accountId\":\"" + bank
            + "\",\"balance\":{\"amount\":\"130.00\",\"currency\":\"PLN\"},\"observedOn\":\"" + Day(-1) + "\",\"purpose\":\"Savings\"}],"
            + "\"bucketsAvailable\":{\"amount\":\"100.00\",\"currency\":\"PLN\"},\"difference\":{\"amount\":\"30.00\",\"currency\":\"PLN\"},\"reason\":null}}]");
    }

    [Fact]
    public async Task AGroup_IsJson_WithItsBucketsAccountsAndProposal()
    {
        await SaveSettingsAsync(owner);
        var holiday = Guid.CreateVersion7();
        await CreateBucketAsync(owner, holiday);
        await OpeningBalanceAsync(owner, "bucketId", holiday.ToString(), "100", -3);
        var bank = await CreateAccountAsync(owner, "Main bank", "PLN");
        var cash = await CreateAccountAsync(owner, "Wallet", "PLN", "Spending");
        await RecordAsync(owner, bank, "70", Day(0));
        await RecordAsync(owner, cash, "25", Day(0));
        await SetHomeAccountsAsync(owner, holiday, bank);

        var row = Rows(await ReconcileAsync(owner)).ShouldHaveSingleItem();

        var home = "{\"accountId\":\"" + bank + "\",\"balance\":{\"amount\":\"70.00\",\"currency\":\"PLN\"},\"observedOn\":\"" + Day(0) + "\",\"purpose\":\"Savings\"}";
        var spending = "{\"accountId\":\"" + cash + "\",\"balance\":{\"amount\":\"25.00\",\"currency\":\"PLN\"},\"observedOn\":\"" + Day(0) + "\",\"purpose\":\"Spending\"}";
        JsonSerializer.Serialize(row, FinTrackJson.Options).ShouldBe(
            "{\"currency\":\"PLN\",\"bucketsAvailable\":{\"amount\":\"100.00\",\"currency\":\"PLN\"},\"accounts\":[" + home + "," + spending + "],"
            + "\"difference\":{\"amount\":\"-30.00\",\"currency\":\"PLN\"},\"reason\":null,\"mixedDates\":false,\"proposedAdjustment\":null,"
            + "\"unbudgeted\":{\"amount\":\"25.00\",\"currency\":\"PLN\"},\"groups\":[{\"bucketIds\":[\"" + holiday + "\"],\"accounts\":[" + home + "],"
            + "\"bucketsAvailable\":{\"amount\":\"100.00\",\"currency\":\"PLN\"},\"difference\":{\"amount\":\"-30.00\",\"currency\":\"PLN\"},"
            + "\"unbudgeted\":{\"amount\":\"0.00\",\"currency\":\"PLN\"},\"reason\":null,"
            + "\"proposedAdjustment\":{\"unallocated\":null,\"amount\":{\"amount\":\"30.00\",\"currency\":\"PLN\"},\"direction\":\"Decrease\",\"bucketId\":\"" + holiday + "\"}}],"
            + "\"rest\":{\"bucketIds\":[],\"accounts\":[],\"bucketsAvailable\":{\"amount\":\"0.00\",\"currency\":\"PLN\"},"
            + "\"difference\":{\"amount\":\"0.00\",\"currency\":\"PLN\"},\"reason\":null}}");
    }

    [Fact]
    public async Task ADecreaseWithoutRoomOnUnallocated_NamesNoBucket_AsNull()
    {
        await SaveSettingsAsync(owner);
        var holiday = Guid.CreateVersion7();
        await CreateBucketAsync(owner, holiday);
        await OpeningBalanceAsync(owner, "bucketId", holiday.ToString(), "100", -3);
        var bank = await CreateAccountAsync(owner, "Main bank", "PLN");
        await RecordAsync(owner, bank, "70", Day(0));

        var row = Rows(await ReconcileAsync(owner)).ShouldHaveSingleItem();

        JsonSerializer.Serialize(row.ProposedAdjustment, FinTrackJson.Options).ShouldBe(
            "{\"unallocated\":null,\"amount\":{\"amount\":\"30.00\",\"currency\":\"PLN\"},\"direction\":\"Decrease\",\"bucketId\":null}");
    }

    [Fact]
    public async Task AnAsOfDay_IsRead_AndTheStateIsThatOfThatDay()
    {
        await SaveSettingsAsync(owner);
        await OpeningBalanceAsync(owner, "unallocated", "PLN", "100", -3);
        var bank = await CreateAccountAsync(owner, "Main bank", "PLN");
        await RecordAsync(owner, bank, "100", Day(-1));

        var before = Rows(await ReconcileAsync(owner, "?asOf=" + Day(-5))).ShouldHaveSingleItem();
        var after = Rows(await ReconcileAsync(owner, "?asOf=" + Day(-1))).ShouldHaveSingleItem();

        before.Reason.ShouldBe("reconciliation.balance_missing");
        before.Difference.ShouldBeNull();
        before.ProposedAdjustment.ShouldBeNull();
        JsonSerializer.Serialize(before.Accounts, FinTrackJson.Options).ShouldBe("[{\"accountId\":\"" + bank + "\",\"balance\":null,\"observedOn\":null,\"purpose\":\"Savings\"}]");
        after.Difference!.Amount.ShouldBe(0m);
        after.ProposedAdjustment.ShouldBeNull();
    }

    [Fact]
    public async Task ADayAfterToday_Is422DateInFuture()
    {
        await SaveSettingsAsync(owner);

        Code(await ReconcileAsync(owner, "?asOf=" + Day(2)), 422).ShouldBe("entry.date_in_future");
    }

    [Theory]
    [InlineData("?asOf=15.01.2026")]
    [InlineData("?asOf=2026-1-5")]
    [InlineData("?asOf=today")]
    [InlineData("?asOf=2026-02-30")]
    public async Task AnUnreadableAsOf_Is400QueryFormat(string query)
    {
        await SaveSettingsAsync(owner);

        var problem = Problem(await ReconcileAsync(owner, query), 400);

        problem.Extensions["code"].ShouldBe(ErrorCodes.ValidationFailed);
        var parameters = problem.Extensions["params"].ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>()!;
        parameters["field"].ShouldBe("asOf");
        parameters["rule"].ShouldBe(RequestValues.QueryFormatRule);
    }

    [Fact]
    public async Task BeforeTheFirstRun_Is404SettingsNotFound() =>
        Code(await ReconcileAsync(owner), 404).ShouldBe("settings.not_found");

    [Fact]
    public async Task AnotherOwnersBucketsAndAccounts_NeverCount()
    {
        var other = OwnerId.From(Guid.NewGuid());
        await SaveSettingsAsync(owner);
        await SaveSettingsAsync(other);
        await OpeningBalanceAsync(other, "unallocated", "EUR", "900", -3, "EUR");
        var theirs = await CreateAccountAsync(other, "Their bank", "EUR");
        await RecordAsync(other, theirs, "950", Day(0), "EUR");

        Rows(await ReconcileAsync(owner)).ShouldBeEmpty();

        var mine = await CreateAccountAsync(owner, "My bank", "PLN");
        await RecordAsync(owner, mine, "10", Day(0));
        var rows = Rows(await ReconcileAsync(owner));
        rows.ShouldHaveSingleItem().Accounts.Select(account => account.AccountId).ShouldBe([mine]);
        Rows(await ReconcileAsync(other)).ShouldHaveSingleItem().Accounts.Select(account => account.AccountId).ShouldBe([theirs]);
    }

    private static string Day(int offset) => DateOnly.FromDateTime(DateTime.UtcNow.AddDays(offset)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private async Task SaveSettingsAsync(OwnerId who)
    {
        await using var scope = await ScopeAsync(who);
        var request = JsonRequest("""{"reportingCurrency":"PLN","timeZone":"Etc/UTC","locale":"pl-PL"}""");
        (await ActivatorUtilities.CreateInstance<SaveOwnerSettingsFunction>(scope.ServiceProvider).Run(request, Cancellation)).ShouldBeOfType<NoContentResult>();
    }

    private async Task CreateBucketAsync(OwnerId who, Guid id)
    {
        await using var scope = await ScopeAsync(who);
        var request = JsonRequest($$"""{"id":"{{id}}","name":"Holiday","currency":"PLN","kind":"Savings"}""");
        (await ActivatorUtilities.CreateInstance<CreateBucketFunction>(scope.ServiceProvider).Run(request, Cancellation)).ShouldBeOfType<NoContentResult>();
    }

    private async Task OpeningBalanceAsync(OwnerId who, string targetField, string targetValue, string amount, int day, string currency = "PLN")
    {
        await using var scope = await ScopeAsync(who);
        var json = $$"""{"id":"{{Guid.CreateVersion7()}}","amount":{"amount":"{{amount}}","currency":"{{currency}}"},"occurredOn":"{{Day(day)}}","{{targetField}}":"{{targetValue}}"}""";
        (await ActivatorUtilities.CreateInstance<AddOpeningBalanceFunction>(scope.ServiceProvider).Run(JsonRequest(json), Cancellation)).ShouldBeOfType<NoContentResult>();
    }

    private async Task SetHomeAccountsAsync(OwnerId who, Guid bucket, Guid account)
    {
        await using var scope = await ScopeAsync(who);
        var request = JsonRequest($$"""{"accountIds":["{{account}}"]}""");
        (await ActivatorUtilities.CreateInstance<SetBucketHomeAccountsFunction>(scope.ServiceProvider).Run(request, bucket.ToString(), Cancellation)).ShouldBeOfType<NoContentResult>();
    }

    private async Task<Guid> CreateAccountAsync(OwnerId who, string name, string currency, string purpose = "Savings")
    {
        var id = Guid.CreateVersion7();
        await using var scope = await ScopeAsync(who);
        var request = JsonRequest($$"""{"id":"{{id}}","name":"{{name}}","currency":"{{currency}}","kind":"Bank","purpose":"{{purpose}}"}""");
        (await ActivatorUtilities.CreateInstance<CreateAccountFunction>(scope.ServiceProvider).Run(request, Cancellation)).ShouldBeOfType<NoContentResult>();
        return id;
    }

    private async Task RecordAsync(OwnerId who, Guid account, string balance, string day, string currency = "PLN")
    {
        await using var scope = await ScopeAsync(who);
        var json = $$$"""{"occurredOn":"{{{day}}}","lines":[{"id":"{{{Guid.CreateVersion7()}}}","accountId":"{{{account}}}","balance":{"amount":"{{{balance}}}","currency":"{{{currency}}}"}}]}""";
        (await ActivatorUtilities.CreateInstance<RecordAccountBalancesFunction>(scope.ServiceProvider).Run(JsonRequest(json), Cancellation)).ShouldBeOfType<NoContentResult>();
    }

    private async Task<IActionResult> ReconcileAsync(OwnerId who, string query = "")
    {
        await using var scope = await ScopeAsync(who);
        var request = new DefaultHttpContext().Request;
        request.QueryString = new QueryString(query.Length == 0 ? null : query);
        return await ActivatorUtilities.CreateInstance<GetReconciliationFunction>(scope.ServiceProvider).Run(request, Cancellation);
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

    private static IReadOnlyList<ReconciliationDto> Rows(IActionResult result) =>
        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeAssignableTo<IReadOnlyList<ReconciliationDto>>()!;

    private static string Code(IActionResult result, int status) =>
        (string)Problem(result, status).Extensions["code"]!;

    private static ProblemDetails Problem(IActionResult result, int status)
    {
        var objectResult = result.ShouldBeOfType<ObjectResult>();
        objectResult.StatusCode.ShouldBe(status);
        return objectResult.Value.ShouldBeOfType<ProblemDetails>();
    }
}
