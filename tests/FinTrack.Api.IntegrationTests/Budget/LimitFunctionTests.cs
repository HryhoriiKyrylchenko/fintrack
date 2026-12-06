using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FinTrack.Api.Budget;
using FinTrack.Api.Http;
using FinTrack.Budget.Application;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Domain.Buckets;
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
/// <c>POST /api/v1/buckets/{id}/limit</c> and a deposit with <c>raiseLimit</c> (plan 1b step 11) through the Api's own container: a
/// limit's life cycle with every refusal, its status, code and date, the bodies the Api cannot take, and the journal's JSON for
/// <c>LimitChanged</c> with and without a limit, from the real handler's output. The owner's time zone is UTC.
/// </summary>
public sealed class LimitFunctionTests(ApiFixture fixture)
{
    private readonly OwnerId owner = OwnerId.From(Guid.NewGuid());

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ALimit_IsSet_Reached_Raised_AndRemoved_WithEveryRefusalOnTheWay()
    {
        await SaveSettingsAsync();
        var cushion = await CreateBucketAsync("Cushion", "PLN");
        var euro = await CreateBucketAsync("Euro", "EUR");
        var body = $$"""{"id":"{{Guid.CreateVersion7()}}","limit":{"amount":"500","currency":"PLN"},"occurredOn":"{{Day(0)}}","note":"Goal"}""";

        (await SetLimitAsync(cushion, body)).ShouldBeOfType<NoContentResult>();
        var version = (await StateAsync()).Version;
        (await SetLimitAsync(cushion, body)).ShouldBeOfType<NoContentResult>();
        (await StateAsync()).Version.ShouldBe(version);
        Code(await SetLimitAsync(cushion, body.Replace("\"amount\":\"500\"", "\"amount\":\"501\"", StringComparison.Ordinal)), 409).ShouldBe("entry.id_reused");

        (await DepositAsync(cushion, "400", string.Empty)).ShouldBeOfType<NoContentResult>();
        var exceeded = Problem(await DepositAsync(cushion, "100.01", string.Empty), 422);
        exceeded.Extensions["code"].ShouldBe("bucket.limit_exceeded");
        Params(exceeded)["date"].ShouldBe(Day(0));
        Code(await DepositAsync(cushion, "200", Raise("599.99")), 422).ShouldBe("bucket.limit_exceeded");
        (await DepositAsync(cushion, "200", Raise("600"))).ShouldBeOfType<NoContentResult>();

        (await DepositAsync(null, "10", string.Empty)).ShouldBeOfType<NoContentResult>();
        var unallocated = (await StateAsync()).Buckets.Single(bucket => bucket.SystemRole == BucketSystemRole.Unallocated).Id;
        Code(await SetLimitAsync(unallocated, Limit("1", "PLN")), 422).ShouldBe("bucket.system_bucket");
        Code(await SetLimitAsync(Guid.CreateVersion7(), Limit("1", "PLN")), 404).ShouldBe("bucket.not_found");
        Code(await SetLimitAsync(euro, Limit("1", "PLN")), 422).ShouldBe("bucket.currency_mismatch");
        Code(await SetLimitAsync(cushion, Limit("0", "PLN")), 400).ShouldBe("money.amount_not_positive");
        Code(await SetLimitAsync(cushion, $$"""{"id":"{{Guid.CreateVersion7()}}","occurredOn":"{{Day(1)}}"}"""), 422).ShouldBe("entry.date_in_future");
        Code(await DepositAsync(null, "10", Raise("100")), 422).ShouldBe("bucket.system_bucket");

        (await SetLimitAsync(cushion, $$"""{"id":"{{Guid.CreateVersion7()}}","occurredOn":"{{Day(0)}}"}""")).ShouldBeOfType<NoContentResult>();
        (await DepositAsync(cushion, "1000", string.Empty)).ShouldBeOfType<NoContentResult>();

        var state = await StateAsync();
        state.Journal.Count.ShouldBe(7);
        state.StateAsOf(DateOnly.FromDateTime(DateTime.UtcNow)).LimitOn(BucketId.From(cushion), DateOnly.FromDateTime(DateTime.UtcNow)).ShouldBeNull();
    }

    [Fact]
    public async Task ARaise_WithoutAGroup_OrAGroupWithoutARaise_Is400ValidationFailed_AndItsValueHasTheCodesOfSetBucketLimit()
    {
        await SaveSettingsAsync();
        var cushion = await CreateBucketAsync("Cushion", "PLN");

        var noGroup = Problem(await DepositAsync(cushion, "1", $$$""","raiseLimit":{"id":"{{{Guid.CreateVersion7()}}}","limit":{"amount":"1","currency":"PLN"}}"""), 400);
        (Params(noGroup)["field"], Params(noGroup)["rule"]).ShouldBe(("groupId", "NotNullValidator"));
        var noRaise = Problem(await DepositAsync(cushion, "1", $$""","groupId":"{{Guid.CreateVersion7()}}" """), 400);
        (Params(noRaise)["field"], Params(noRaise)["rule"]).ShouldBe(("groupId", "NullValidator"));
        Code(await DepositAsync(cushion, "1", Raise("1", "EUR")), 422).ShouldBe("bucket.currency_mismatch");
        Code(await DepositAsync(cushion, "1", Raise("0")), 400).ShouldBe("money.amount_not_positive");
        (await StateAsync()).Journal.ShouldBeEmpty();
    }

    [Fact]
    public async Task ALimitWithANoteThatIsNotValid_OrAnEmptyBucket_Is400ValidationFailed()
    {
        await SaveSettingsAsync();

        var note = Problem(await SetLimitAsync(Guid.CreateVersion7(), $$"""{"id":"{{Guid.CreateVersion7()}}","occurredOn":"{{Day(0)}}","note":" padded"}"""), 400);
        (Params(note)["field"], Params(note)["rule"]).ShouldBe(("note", "NoSurroundingWhiteSpace"));
        var bucket = Problem(await SetLimitAsync(Guid.Empty, $$"""{"id":"{{Guid.CreateVersion7()}}","occurredOn":"{{Day(0)}}"}"""), 400);
        (Params(bucket)["field"], Params(bucket)["rule"]).ShouldBe(("bucketId", "NotEmptyValidator"));
    }

    [Theory]
    [InlineData("""{"id":"ID","limit":{"amount":1,"currency":"PLN"},"occurredOn":"DAY"}""", "limit")]
    [InlineData("""{"id":"ID","limit":"100","occurredOn":"DAY"}""", "limit")]
    [InlineData("""{"id":"ID","limit":{"amount":"1","currency":"PLN"}}""", null)]
    [InlineData("""{"id":"ID","occurredOn":"DAY","raise":true}""", null)]
    public async Task ALimitBody_ThatCannotBeRead_Is400JsonFormat(string template, string? field)
    {
        await SaveSettingsAsync();
        var json = template.Replace("ID", Guid.CreateVersion7().ToString(), StringComparison.Ordinal).Replace("DAY", Day(0), StringComparison.Ordinal);

        var problem = Problem(await SetLimitAsync(Guid.CreateVersion7(), json), 400);

        problem.Extensions["code"].ShouldBe(ErrorCodes.ValidationFailed);
        Params(problem)["rule"].ShouldBe(RequestBody.UnreadableRule);
        if (field is not null)
        {
            Params(problem)["field"].ShouldBe(field);
        }
    }

    [Theory]
    [InlineData(""","raiseLimit":{"id":"RAISE"},"groupId":"GROUP" """)]
    [InlineData(""","raiseLimit":{"limit":{"amount":"1","currency":"PLN"}},"groupId":"GROUP" """)]
    [InlineData(""","raiseLimit":{"id":"RAISE","limit":{"amount":"1","currency":"PLN"},"extra":1},"groupId":"GROUP" """)]
    public async Task ARaise_ThatCannotBeRead_Is400JsonFormat(string extra)
    {
        await SaveSettingsAsync();
        var cushion = await CreateBucketAsync("Cushion", "PLN");

        var problem = Problem(await DepositAsync(cushion, "1", extra.Replace("RAISE", Guid.CreateVersion7().ToString(), StringComparison.Ordinal)
            .Replace("GROUP", Guid.CreateVersion7().ToString(), StringComparison.Ordinal)), 400);

        Params(problem)["rule"].ShouldBe(RequestBody.UnreadableRule);
        (await StateAsync()).Journal.ShouldBeEmpty();
    }

    [Fact]
    public async Task ABucketIdThatIsNotAGuid_Is400RouteFormat()
    {
        await SaveSettingsAsync();
        await using var scope = await ScopeAsync();

        var result = await ActivatorUtilities.CreateInstance<SetBucketLimitFunction>(scope.ServiceProvider)
            .Run(JsonRequest(Limit("1", "PLN")), "nope", Cancellation);

        var problem = Problem(result, 400);
        (Params(problem)["field"], Params(problem)["rule"]).ShouldBe(("id", "RouteFormat"));
    }

    [Fact]
    public async Task TheJournal_ShowsLimitsWithAndWithoutALimit_AndTheRaiseWithItsGroup_InTheV1Shape()
    {
        await SaveSettingsAsync();
        var cushion = await CreateBucketAsync("Cushion", "PLN");
        var set = Guid.CreateVersion7();
        (await SetLimitAsync(cushion, $$"""{"id":"{{set}}","limit":{"amount":"100","currency":"PLN"},"occurredOn":"{{Day(-1)}}","note":"Goal"}""")).ShouldBeOfType<NoContentResult>();
        var (deposit, raise, group) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        (await DepositAsync(cushion, "150", $$$""","raiseLimit":{"id":"{{{raise}}}","limit":{"amount":"150.5","currency":"PLN"}},"groupId":"{{{group}}}" """, deposit))
            .ShouldBeOfType<NoContentResult>();
        var removed = Guid.CreateVersion7();
        (await SetLimitAsync(cushion, $$"""{"id":"{{removed}}","occurredOn":"{{Day(0)}}"}""")).ShouldBeOfType<NoContentResult>();

        var page = (await JournalAsync($"?bucketId={cushion}")).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<JournalPageDto>();
        var day = Day(0);
        const string Empty = "\"fromBucketId\":null,\"toBucketId\":null,\"fromAmount\":null,\"toAmount\":null,\"fee\":null,\"rate\":null,\"reversedEntryId\":null,\"reversedBy\":null,\"direction\":null,\"loanId\":null,"
            + "\"planId\":null,\"fromMonth\":null,\"toMonth\":null,\"pauseId\":null,\"pauseMode\":null,";

        page.Entries.Select(entry => entry.Id).ShouldBe([removed, deposit, raise, set], ignoreOrder: true);
        page.Entries[0].Id.ShouldBe(removed);
        page.Entries[^1].Id.ShouldBe(set);
        var byId = page.Entries.ToDictionary(entry => entry.Id);
        Json(byId[removed]).ShouldBe(
            "{\"id\":\"" + removed + "\",\"type\":\"LimitChanged\",\"occurredOn\":\"" + day + "\",\"note\":null,\"tags\":[],\"groupId\":null,\"source\":\"Manual\",\"externalId\":null,"
            + "\"bucketId\":\"" + cushion + "\",\"amount\":null," + Empty + "\"limit\":null,\"accountId\":null}");
        Json(byId[raise]).ShouldBe(
            "{\"id\":\"" + raise + "\",\"type\":\"LimitChanged\",\"occurredOn\":\"" + day + "\",\"note\":null,\"tags\":[],\"groupId\":\"" + group + "\",\"source\":\"Manual\",\"externalId\":null,"
            + "\"bucketId\":\"" + cushion + "\",\"amount\":null," + Empty + "\"limit\":{\"amount\":\"150.50\",\"currency\":\"PLN\"},\"accountId\":null}");
        Json(byId[deposit]).ShouldBe(
            "{\"id\":\"" + deposit + "\",\"type\":\"Deposit\",\"occurredOn\":\"" + day + "\",\"note\":null,\"tags\":[],\"groupId\":\"" + group + "\",\"source\":\"Manual\",\"externalId\":null,"
            + "\"bucketId\":\"" + cushion + "\",\"amount\":{\"amount\":\"150.00\",\"currency\":\"PLN\"}," + Empty + "\"limit\":null,\"accountId\":null}");
        Json(byId[set]).ShouldBe(
            "{\"id\":\"" + set + "\",\"type\":\"LimitChanged\",\"occurredOn\":\"" + Day(-1) + "\",\"note\":\"Goal\",\"tags\":[],\"groupId\":null,\"source\":\"Manual\",\"externalId\":null,"
            + "\"bucketId\":\"" + cushion + "\",\"amount\":null," + Empty + "\"limit\":{\"amount\":\"100.00\",\"currency\":\"PLN\"},\"accountId\":null}");
    }

    private static string Day(int offset) => DateOnly.FromDateTime(DateTime.UtcNow.AddDays(offset)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Limit(string amount, string currency) =>
        $$"""{"id":"{{Guid.CreateVersion7()}}","limit":{"amount":"{{amount}}","currency":"{{currency}}"},"occurredOn":"{{Day(0)}}"}""";

    private static string Raise(string limit, string currency = "PLN") =>
        $$$""","raiseLimit":{"id":"{{{Guid.CreateVersion7()}}}","limit":{"amount":"{{{limit}}}","currency":"{{{currency}}}"}},"groupId":"{{{Guid.CreateVersion7()}}}" """;

    // The entry as JSON, without the instant it was recorded (set by the clock).
    private static string Json(JournalEntryDto entry)
    {
        var node = JsonNode.Parse(JsonSerializer.Serialize(entry, FinTrackJson.Options))!.AsObject();
        node.Remove("recordedAt");
        return node.ToJsonString();
    }

    private async Task SaveSettingsAsync()
    {
        await using var scope = await ScopeAsync();
        var request = JsonRequest("""{"reportingCurrency":"PLN","timeZone":"Etc/UTC","locale":"pl-PL"}""");
        (await ActivatorUtilities.CreateInstance<SaveOwnerSettingsFunction>(scope.ServiceProvider).Run(request, Cancellation)).ShouldBeOfType<NoContentResult>();
    }

    private async Task<Guid> CreateBucketAsync(string name, string currency)
    {
        var id = Guid.CreateVersion7();
        await using var scope = await ScopeAsync();
        var request = JsonRequest($$"""{"id":"{{id}}","name":"{{name}}","currency":"{{currency}}","kind":"Savings"}""");
        (await ActivatorUtilities.CreateInstance<CreateBucketFunction>(scope.ServiceProvider).Run(request, Cancellation)).ShouldBeOfType<NoContentResult>();
        return id;
    }

    // A deposit of PLN into the bucket, or into Unallocated of PLN; "extra" is appended to the body (a raise and its group).
    private async Task<IActionResult> DepositAsync(Guid? bucket, string amount, string extra, Guid? id = null)
    {
        await using var scope = await ScopeAsync();
        var target = bucket is { } bucketId ? $"\"bucketId\":\"{bucketId}\"" : "\"unallocated\":\"PLN\"";
        var request = JsonRequest($$"""{"id":"{{id ?? Guid.CreateVersion7()}}","amount":{"amount":"{{amount}}","currency":"PLN"},"occurredOn":"{{Day(0)}}",{{target}}{{extra}}}""");
        return await ActivatorUtilities.CreateInstance<AddDepositFunction>(scope.ServiceProvider).Run(request, Cancellation);
    }

    private async Task<IActionResult> SetLimitAsync(Guid bucket, string json)
    {
        await using var scope = await ScopeAsync();
        return await ActivatorUtilities.CreateInstance<SetBucketLimitFunction>(scope.ServiceProvider).Run(JsonRequest(json), bucket.ToString(), Cancellation);
    }

    private async Task<IActionResult> JournalAsync(string query)
    {
        await using var scope = await ScopeAsync();
        var request = new DefaultHttpContext().Request;
        request.QueryString = new QueryString(query);
        return await ActivatorUtilities.CreateInstance<GetJournalFunction>(scope.ServiceProvider).Run(request, Cancellation);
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
