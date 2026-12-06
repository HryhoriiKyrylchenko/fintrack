using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FinTrack.Api.Budget;
using FinTrack.Api.Http;
using FinTrack.Budget.Application;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Shared.Infrastructure.Mongo;
using FinTrack.Shared.Infrastructure.Owners;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Json;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using LoanDto = FinTrack.Budget.Contracts.V1.Loans.LoanDto;

namespace FinTrack.Api.IntegrationTests.Budget;

/// <summary>
/// <c>POST /api/v1/loans/{id}/repayment-plan</c> (plan 1b step 12) through the Api's own container: a loan's first version from a past
/// month, a later one from the current month, every refusal with its status and code (the month of a past change), the bodies and
/// routes the Api cannot take, the loans' JSON with the plan and the journal's JSON of a version. The owner's time zone is UTC, so the
/// months are computed from the real clock.
/// </summary>
public sealed class RepaymentPlanFunctionTests(ApiFixture fixture)
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);
    private static readonly YearMonth Current = YearMonth.FromDate(Today);

    private readonly OwnerId owner = OwnerId.From(Guid.NewGuid());

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ARepaymentPlan_IsSet_Changed_AndShown_WithEveryRefusalOnTheWay()
    {
        await SaveSettingsAsync();
        var cushion = await CreateBucketAsync("Cushion");
        (await DepositAsync(cushion, "1000.00", Current.AddMonths(-3).FirstDay)).ShouldBeOfType<NoContentResult>();
        var loan = Guid.CreateVersion7();
        (await BorrowAsync(loan, cushion, "600", Current.AddMonths(-2).FirstDay)).ShouldBeOfType<NoContentResult>();

        // The first version may start in the past; a later one from a past month that changes an expected figure may not.
        var first = Plan("100", Current.AddMonths(-2));
        (await SetAsync(loan, first)).ShouldBeOfType<NoContentResult>();
        var past = Problem(await SetAsync(loan, Plan("150", Current.AddMonths(-1))), 422);
        past.Extensions["code"].ShouldBe("plan.past_period_changed");
        Params(past)["month"].ShouldBe(Current.AddMonths(-1).ToString());
        (await SetAsync(loan, Plan("200", Current))).ShouldBeOfType<NoContentResult>();

        // A repeat writes nothing; the same ID with other content is refused.
        var version = (await StateAsync()).Version;
        (await SetAsync(loan, first)).ShouldBeOfType<NoContentResult>();
        (await StateAsync()).Version.ShouldBe(version);
        Code(await SetAsync(loan, first.Replace("\"100\"", "\"101\"", StringComparison.Ordinal)), 409).ShouldBe("entry.id_reused");

        Code(await SetAsync(Guid.CreateVersion7(), Plan("1", Current)), 404).ShouldBe("loan.not_found");
        Code(await SetAsync(loan, Plan("1", Current.AddMonths(-3))), 400).ShouldBe("plan.months_invalid");
        Code(await SetAsync(loan, Plan("0", Current)), 400).ShouldBe(ErrorCodes.MoneyAmountNotPositive);
        Code(await SetAsync(loan, Plan("1", Current).Replace("PLN", "EUR", StringComparison.Ordinal)), 422).ShouldBe("bucket.currency_mismatch");
        Code(await ReverseAsync(loan), 422).ShouldBe("entry.has_dependents");

        var closed = Guid.CreateVersion7();
        (await BorrowAsync(closed, cushion, "20", Today)).ShouldBeOfType<NoContentResult>();
        (await RepayAsync(closed, "20")).ShouldBeOfType<NoContentResult>();
        Code(await SetAsync(closed, Plan("5", Current)), 422).ShouldBe("loan.closed");
        (await StateAsync()).Version.ShouldBe(version + 2);

        // 100, 100, then 200 this month: 400 expected by its end; 50 repaid leaves 350 behind.
        (await RepayAsync(loan, "50")).ShouldBeOfType<NoContentResult>();
        var loans = (await LoansAsync()).ShouldBeOfType<OkObjectResult>().Value.ShouldBeAssignableTo<IReadOnlyList<LoanDto>>()!;
        JsonSerializer.Serialize(loans, FinTrackJson.Options).ShouldBe(
            "[{\"id\":\"" + loan + "\",\"lenderBucketId\":\"" + cushion + "\",\"toBucketId\":null,\"principal\":{\"amount\":\"600.00\",\"currency\":\"PLN\"},"
            + "\"borrowedOn\":\"" + Iso(Current.AddMonths(-2).FirstDay) + "\",\"repaid\":{\"amount\":\"50.00\",\"currency\":\"PLN\"},\"outstanding\":{\"amount\":\"550.00\",\"currency\":\"PLN\"},"
            + "\"status\":\"Open\",\"closedOn\":null,\"note\":null,\"repaymentPlan\":{\"amount\":{\"amount\":\"200.00\",\"currency\":\"PLN\"},\"from\":\"" + Current.AddMonths(-2)
            + "\",\"expectedByNow\":{\"amount\":\"400.00\",\"currency\":\"PLN\"},\"behind\":{\"amount\":\"350.00\",\"currency\":\"PLN\"}}}]");
    }

    [Fact]
    public async Task TheJournal_ShowsAVersionUnderItsLoanAndLender_InTheV1Shape()
    {
        await SaveSettingsAsync();
        var cushion = await CreateBucketAsync("Cushion");
        (await DepositAsync(cushion, "500.00", Today)).ShouldBeOfType<NoContentResult>();
        var loan = Guid.CreateVersion7();
        (await BorrowAsync(loan, cushion, "200", Today)).ShouldBeOfType<NoContentResult>();
        var id = Guid.CreateVersion7();
        (await SetAsync(loan, $$"""{"id":"{{id}}","amount":{"amount":"25","currency":"PLN"},"from":"{{Current.Next()}}","occurredOn":"{{Iso(Today)}}","note":"Monthly","tags":["car"]}"""))
            .ShouldBeOfType<NoContentResult>();

        foreach (var query in new[] { $"?loanId={loan}", $"?bucketId={cushion}" })
        {
            var page = (await JournalAsync(query)).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<JournalPageDto>();
            Json(page.Entries.Single(entry => entry.Id == id)).ShouldBe(
                "{\"id\":\"" + id + "\",\"type\":\"RepaymentPlanChanged\",\"occurredOn\":\"" + Iso(Today) + "\",\"note\":\"Monthly\",\"tags\":[\"car\"],\"groupId\":null,\"source\":\"Manual\",\"externalId\":null,"
                + "\"bucketId\":\"" + cushion + "\",\"amount\":{\"amount\":\"25.00\",\"currency\":\"PLN\"},\"fromBucketId\":null,\"toBucketId\":null,\"fromAmount\":null,\"toAmount\":null,"
                + "\"fee\":null,\"rate\":null,\"reversedEntryId\":null,\"reversedBy\":null,\"direction\":null,\"loanId\":\"" + loan + "\",\"planId\":null,\"fromMonth\":\"" + Current.Next()
                + "\",\"toMonth\":null,\"pauseId\":null,\"pauseMode\":null,\"limit\":null,\"accountId\":null}");
        }
    }

    [Theory]
    [InlineData("""{"id":"ID","amount":{"amount":"1.00","currency":"PLN"},"from":"2026-1","occurredOn":"DAY"}""", "from", RequestBody.UnreadableRule)]
    [InlineData("""{"id":"ID","amount":{"amount":"1.00","currency":"PLN"},"from":"2026-01-01","occurredOn":"DAY"}""", "from", RequestBody.UnreadableRule)]
    [InlineData("""{"id":"ID","amount":{"amount":1,"currency":"PLN"},"from":"2026-01","occurredOn":"DAY"}""", "amount", RequestBody.UnreadableRule)]
    [InlineData("""{"id":"ID","amount":{"amount":"1.00","currency":"PLN"},"occurredOn":"DAY"}""", null, RequestBody.UnreadableRule)]
    [InlineData("""{"id":"ID","amount":{"amount":"1.00","currency":"PLN"},"from":"2026-01","occurredOn":"DAY","loanId":"ID"}""", null, RequestBody.UnreadableRule)]
    [InlineData("""{"id":"ID","amount":{"amount":"1.00","currency":"PLN"},"from":"2026-01","occurredOn":"DAY","note":" x"}""", "note", "NoSurroundingWhiteSpace")]
    public async Task InvalidBody_Is400ValidationFailed_AtTheField(string template, string? field, string rule)
    {
        await SaveSettingsAsync();
        var json = template.Replace("ID", Guid.CreateVersion7().ToString(), StringComparison.Ordinal).Replace("DAY", Iso(Today), StringComparison.Ordinal);

        var problem = Problem(await SetAsync(Guid.CreateVersion7(), json), 400);

        problem.Extensions["code"].ShouldBe(ErrorCodes.ValidationFailed);
        Params(problem)["rule"].ShouldBe(rule);
        if (field is not null)
        {
            Params(problem)["field"].ShouldBe(field);
        }
    }

    [Fact]
    public async Task ALoanIdThatIsNotAGuid_Is400RouteFormat()
    {
        await SaveSettingsAsync();

        var problem = Problem(await SetAsync("not-a-guid", Plan("1", Current)), 400);

        problem.Extensions["code"].ShouldBe(ErrorCodes.ValidationFailed);
        (Params(problem)["field"], Params(problem)["rule"]).ShouldBe(("id", RequestValues.RouteFormatRule));
    }

    private static string Plan(string amount, YearMonth from) =>
        $$"""{"id":"{{Guid.CreateVersion7()}}","amount":{"amount":"{{amount}}","currency":"PLN"},"from":"{{from}}","occurredOn":"{{Iso(Today)}}"}""";

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // The entry as JSON, without the instant it was recorded (set by the clock).
    private static string Json(JournalEntryDto entry)
    {
        var node = JsonNode.Parse(JsonSerializer.Serialize(entry, FinTrackJson.Options))!.AsObject();
        node.Remove("recordedAt");
        return node.ToJsonString();
    }

    private Task<IActionResult> SetAsync(Guid loan, string json) => SetAsync(loan.ToString(), json);

    private async Task<IActionResult> SetAsync(string loan, string json)
    {
        await using var scope = await ScopeAsync();
        return await ActivatorUtilities.CreateInstance<SetRepaymentPlanFunction>(scope.ServiceProvider).Run(JsonRequest(json), loan, Cancellation);
    }

    private async Task<IActionResult> LoansAsync()
    {
        await using var scope = await ScopeAsync();
        return await ActivatorUtilities.CreateInstance<GetLoansFunction>(scope.ServiceProvider).Run(new DefaultHttpContext().Request, Cancellation);
    }

    private async Task<IActionResult> JournalAsync(string query)
    {
        await using var scope = await ScopeAsync();
        var request = new DefaultHttpContext().Request;
        request.QueryString = new QueryString(query);
        return await ActivatorUtilities.CreateInstance<GetJournalFunction>(scope.ServiceProvider).Run(request, Cancellation);
    }

    private async Task SaveSettingsAsync()
    {
        await using var scope = await ScopeAsync();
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

    private async Task<IActionResult> DepositAsync(Guid bucket, string amount, DateOnly day)
    {
        await using var scope = await ScopeAsync();
        var request = JsonRequest($$"""{"id":"{{Guid.CreateVersion7()}}","amount":{"amount":"{{amount}}","currency":"PLN"},"occurredOn":"{{Iso(day)}}","bucketId":"{{bucket}}"}""");
        return await ActivatorUtilities.CreateInstance<AddDepositFunction>(scope.ServiceProvider).Run(request, Cancellation);
    }

    private async Task<IActionResult> BorrowAsync(Guid id, Guid lender, string principal, DateOnly day)
    {
        await using var scope = await ScopeAsync();
        var json = $$"""{"id":"{{id}}","lenderBucketId":"{{lender}}","principal":{"amount":"{{principal}}","currency":"PLN"},"occurredOn":"{{Iso(day)}}"}""";
        return await ActivatorUtilities.CreateInstance<AddBorrowFunction>(scope.ServiceProvider).Run(JsonRequest(json), Cancellation);
    }

    private async Task<IActionResult> RepayAsync(Guid loan, string amount)
    {
        await using var scope = await ScopeAsync();
        var json = $$"""{"id":"{{Guid.CreateVersion7()}}","loanId":"{{loan}}","amount":{"amount":"{{amount}}","currency":"PLN"},"occurredOn":"{{Iso(Today)}}"}""";
        return await ActivatorUtilities.CreateInstance<AddRepaymentFunction>(scope.ServiceProvider).Run(JsonRequest(json), Cancellation);
    }

    private async Task<IActionResult> ReverseAsync(Guid entry)
    {
        await using var scope = await ScopeAsync();
        var json = $$"""{"id":"{{Guid.CreateVersion7()}}","reversedEntryId":"{{entry}}","occurredOn":"{{Iso(Today)}}"}""";
        return await ActivatorUtilities.CreateInstance<ReverseEntryFunction>(scope.ServiceProvider).Run(JsonRequest(json), Cancellation);
    }

    private async Task<BudgetSnapshot> StateAsync()
    {
        await using var scope = await ScopeAsync();
        return (await scope.ServiceProvider.GetRequiredService<BudgetStateLoader>().LoadAsync(Cancellation)).Value;
    }

    private async Task<AsyncServiceScope> ScopeAsync()
    {
        await fixture.Services.GetRequiredService<MongoIndexRunner>().EnsureCreatedAsync(Cancellation);
        var scope = fixture.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ScopedOwnerContext>().Set(owner);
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
