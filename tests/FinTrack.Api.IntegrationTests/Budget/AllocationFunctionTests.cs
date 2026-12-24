using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FinTrack.Api.Budget;
using FinTrack.Api.Http;
using FinTrack.Budget.Application;
using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Domain.Buckets;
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
/// <c>POST /api/v1/allocations/preview</c> and <c>POST /api/v1/allocations</c> (plan 1b step 17) through the Api's own container: the
/// prepared scenario's rows 12 and 13 (the preview's JSON, the allocation written once, the journal's JSON of its group), repeats,
/// the codes and statuses of the refusals, and the bodies the Api cannot take; and the automatic preview from the stored priorities and
/// remainder policy (plan 2 step 28: its <c>ask</c> and <c>preselected</c> JSON, <c>mode</c> and empty <c>lines</c>, nothing written).
/// Neither function has a route value, so there is no <c>RouteFormat</c> case. The owner's time zone is UTC.
/// </summary>
public sealed class AllocationFunctionTests(ApiFixture fixture)
{
    private readonly OwnerId owner = OwnerId.From(Guid.NewGuid());

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static YearMonth CurrentMonth => YearMonth.FromDate(DateOnly.FromDateTime(DateTime.UtcNow));

    [Fact]
    public async Task ThePreparedScenario_IsPreviewedInTheV1Shape_AllocatedOnce_AndItsGroupShowsInTheJournal()
    {
        var (car, plan, loan) = await PreparedAsync();

        var preview = (await PreviewAsync($$"""{"amount":{"amount":"2000","currency":"PLN"},"lines":[{"amount":{"amount":"800","currency":"PLN"},"planId":"{{plan}}"},{"amount":{"amount":"1000","currency":"PLN"},"loanId":"{{loan}}"}]}"""))
            .ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<AllocationPreviewDto>();
        JsonSerializer.Serialize(preview, FinTrackJson.Options).ShouldBe(
            "{\"amount\":{\"amount\":\"2000.00\",\"currency\":\"PLN\"},\"lines\":["
            + "{\"planId\":\"" + plan + "\",\"loanId\":null,\"bucketId\":null,\"unallocated\":null,\"requested\":{\"amount\":\"800.00\",\"currency\":\"PLN\"},"
            + "\"proposed\":{\"amount\":\"700.00\",\"currency\":\"PLN\"},\"cappedBy\":\"PlanDue\",\"loansOfBucketId\":null,\"loans\":null},"
            + "{\"planId\":null,\"loanId\":\"" + loan + "\",\"bucketId\":null,\"unallocated\":null,\"requested\":{\"amount\":\"1000.00\",\"currency\":\"PLN\"},"
            + "\"proposed\":{\"amount\":\"1000.00\",\"currency\":\"PLN\"},\"cappedBy\":null,\"loansOfBucketId\":null,\"loans\":null}],"
            + "\"remainder\":{\"amount\":\"300.00\",\"currency\":\"PLN\"},\"ask\":null,\"preselected\":null}");

        var (group, toPlan, toLoan, rest) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var body = $$"""
            {"groupId":"{{group}}","amount":{"amount":"2000","currency":"PLN"},"occurredOn":"{{Day(0)}}","lines":[
            {"id":"{{toPlan}}","amount":{"amount":"700","currency":"PLN"},"planId":"{{plan}}"},
            {"id":"{{toLoan}}","amount":{"amount":"1000","currency":"PLN"},"loanId":"{{loan}}"},
            {"id":"{{rest}}","amount":{"amount":"300","currency":"PLN"},"unallocated":"PLN"}],"note":"Salary","tags":["march"]}
            """;
        (await AllocateAsync(body)).ShouldBeOfType<NoContentResult>();
        var version = (await StateAsync()).Version;
        (await AllocateAsync(body)).ShouldBeOfType<NoContentResult>();
        (await StateAsync()).Version.ShouldBe(version);
        Code(await AllocateAsync(body.Replace("Salary", "Wages", StringComparison.Ordinal)), 409).ShouldBe("entry.id_reused");

        var state = await StateAsync();
        var unallocated = state.Buckets.Single(bucket => bucket.SystemRole == BucketSystemRole.Unallocated).Id;
        var cushion = state.Buckets.Single(bucket => bucket.Name == "Cushion").Id;
        var page = (await JournalAsync()).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<JournalPageDto>();
        var byId = page.Entries.Where(entry => entry.GroupId == group).ToDictionary(entry => entry.Id);
        byId.Keys.ShouldBe([toPlan, toLoan, rest], ignoreOrder: true);
        const string Rest = "\"fee\":null,\"rate\":null,\"reversedEntryId\":null,\"reversedBy\":null,\"direction\":null,";
        var head = "\"occurredOn\":\"" + Day(0) + "\",\"note\":\"Salary\",\"tags\":[\"march\"],\"groupId\":\"" + group + "\",\"source\":\"Manual\",\"externalId\":null,";
        Json(byId[toPlan]).ShouldBe(
            "{\"id\":\"" + toPlan + "\",\"type\":\"Deposit\"," + head + "\"bucketId\":\"" + car + "\",\"amount\":{\"amount\":\"700.00\",\"currency\":\"PLN\"},"
            + "\"fromBucketId\":null,\"toBucketId\":null,\"fromAmount\":null,\"toAmount\":null," + Rest
            + "\"loanId\":null,\"planId\":\"" + plan + "\",\"fromMonth\":null,\"toMonth\":null,\"pauseId\":null,\"pauseMode\":null,\"limit\":null,\"accountId\":null}");
        Json(byId[toLoan]).ShouldBe(
            "{\"id\":\"" + toLoan + "\",\"type\":\"Repayment\"," + head + "\"bucketId\":null,\"amount\":{\"amount\":\"1000.00\",\"currency\":\"PLN\"},"
            + "\"fromBucketId\":null,\"toBucketId\":\"" + cushion + "\",\"fromAmount\":null,\"toAmount\":null," + Rest
            + "\"loanId\":\"" + loan + "\",\"planId\":null,\"fromMonth\":null,\"toMonth\":null,\"pauseId\":null,\"pauseMode\":null,\"limit\":null,\"accountId\":null}");
        Json(byId[rest]).ShouldBe(
            "{\"id\":\"" + rest + "\",\"type\":\"Deposit\"," + head + "\"bucketId\":\"" + unallocated + "\",\"amount\":{\"amount\":\"300.00\",\"currency\":\"PLN\"},"
            + "\"fromBucketId\":null,\"toBucketId\":null,\"fromAmount\":null,\"toAmount\":null," + Rest
            + "\"loanId\":null,\"planId\":null,\"fromMonth\":null,\"toMonth\":null,\"pauseId\":null,\"pauseMode\":null,\"limit\":null,\"accountId\":null}");
    }

    [Fact]
    public async Task ALoansOfBucketLine_IsPreviewedAsOneItemPerLoan_AndItsItemsAreAllocatedAsOneRepaymentEach()
    {
        var (_, _, large) = await PreparedAsync();
        var cushion = (await StateAsync()).Buckets.Single(bucket => bucket.Name == "Cushion").Id;
        var small = Guid.CreateVersion7();
        await OkAsync<AddBorrowFunction>($$"""{"id":"{{small}}","lenderBucketId":"{{cushion}}","principal":{"amount":"500","currency":"PLN"},"occurredOn":"{{Day(0)}}"}""");

        // 1 100 and 500 outstanding: a payment of 800 is shared 550.00 and 250.00.
        var preview = (await PreviewAsync($$"""{"amount":{"amount":"800","currency":"PLN"},"lines":[{"amount":{"amount":"900","currency":"PLN"},"loansOfBucketId":"{{cushion}}"}]}"""))
            .ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<AllocationPreviewDto>();
        JsonSerializer.Serialize(preview, FinTrackJson.Options).ShouldBe(
            "{\"amount\":{\"amount\":\"800.00\",\"currency\":\"PLN\"},\"lines\":["
            + "{\"planId\":null,\"loanId\":null,\"bucketId\":null,\"unallocated\":null,\"requested\":{\"amount\":\"900.00\",\"currency\":\"PLN\"},"
            + "\"proposed\":{\"amount\":\"800.00\",\"currency\":\"PLN\"},\"cappedBy\":\"PaymentUsedUp\",\"loansOfBucketId\":\"" + cushion + "\",\"loans\":["
            + "{\"loanId\":\"" + large + "\",\"proposed\":{\"amount\":\"550.00\",\"currency\":\"PLN\"}},"
            + "{\"loanId\":\"" + small + "\",\"proposed\":{\"amount\":\"250.00\",\"currency\":\"PLN\"}}]}],"
            + "\"remainder\":{\"amount\":\"0.00\",\"currency\":\"PLN\"},\"ask\":null,\"preselected\":null}");

        var group = Guid.CreateVersion7();
        var body = $$"""
            {"groupId":"{{group}}","amount":{"amount":"800","currency":"PLN"},"occurredOn":"{{Day(0)}}","lines":[
            {"id":"{{Guid.CreateVersion7()}}","amount":{"amount":"550","currency":"PLN"},"loanId":"{{large}}"},
            {"id":"{{Guid.CreateVersion7()}}","amount":{"amount":"250","currency":"PLN"},"loanId":"{{small}}"}]}
            """;
        (await AllocateAsync(body)).ShouldBeOfType<NoContentResult>();
        var written = (await JournalAsync()).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<JournalPageDto>().Entries.Where(entry => entry.GroupId == group).ToList();
        written.Select(entry => (entry.Type, entry.LoanId)).ShouldBe([(JournalEntryType.Repayment, (Guid?)large), (JournalEntryType.Repayment, (Guid?)small)], ignoreOrder: true);

        // Refusals: the line's own, then one more with a loan of that lender.
        Code(await PreviewAsync($$"""{"amount":{"amount":"8","currency":"PLN"},"lines":[{"amount":{"amount":"8","currency":"PLN"},"loansOfBucketId":"{{cushion}}"}],"fromBucketId":"{{cushion}}"}"""), 422)
            .ShouldBe("repayment.from_lender");
        Code(await PreviewAsync($$"""{"amount":{"amount":"8","currency":"PLN"},"lines":[{"amount":{"amount":"4","currency":"PLN"},"loansOfBucketId":"{{cushion}}"},{"amount":{"amount":"4","currency":"PLN"},"loanId":"{{small}}"}]}"""), 400)
            .ShouldBe("allocation.duplicate_line");
        Code(await PreviewAsync($$"""{"amount":{"amount":"8","currency":"PLN"},"lines":[{"amount":{"amount":"8","currency":"PLN"},"loansOfBucketId":"{{Guid.CreateVersion7()}}"}]}"""), 404)
            .ShouldBe("bucket.not_found");
        Rule(await PreviewAsync($$"""{"amount":{"amount":"8","currency":"PLN"},"lines":[{"amount":{"amount":"8","currency":"PLN"},"loansOfBucketId":"{{cushion}}","bucketId":"{{cushion}}"}]}""")).ShouldBe(("lines[0]", "ExactlyOneTarget"));
    }

    [Fact]
    public async Task Refusals_HaveTheirCodesAndStatuses_AndWriteNothing()
    {
        var (car, plan, loan) = await PreparedAsync();
        var cushion = (await StateAsync()).Buckets.Single(bucket => bucket.Name == "Cushion").Id;
        var before = (await StateAsync()).Journal.Count;

        Code(await AllocateAsync(Allocation("10", Line("9", $"\"bucketId\":\"{car}\""))), 400).ShouldBe("allocation.sum_mismatch");
        Code(await AllocateAsync(Allocation("2", Line("1", $"\"planId\":\"{plan}\""), Line("1", $"\"planId\":\"{plan}\""))), 400).ShouldBe("allocation.duplicate_line");
        Code(await AllocateAsync(AllocationFrom("1", Line("1", $"\"loanId\":\"{loan}\""), from: $",\"fromBucketId\":\"{cushion}\"")), 422).ShouldBe("repayment.from_lender");
        Code(await AllocateAsync(Allocation("1", Line("1", $"\"planId\":\"{Guid.CreateVersion7()}\""))), 404).ShouldBe("plan.not_found");
        Code(await AllocateAsync(AllocationFrom("1", Line("1", "\"unallocated\":\"PLN\""), from: ",\"fromUnallocated\":\"PLN\"")), 422).ShouldBe("transfer.same_bucket");
        var exceeded = Problem(await AllocateAsync(Allocation("1101", Line("1101", $"\"loanId\":\"{loan}\""))), 422);
        exceeded.Extensions["code"].ShouldBe("loan.repayment_exceeds_outstanding");
        Params(exceeded)["date"].ShouldBe(Day(0));
        Code(await AllocateAsync(Allocation("0", Line("0", $"\"bucketId\":\"{car}\""))), 400).ShouldBe("money.amount_not_positive");

        Code(await PreviewAsync($$"""{"amount":{"amount":"2","currency":"PLN"},"lines":[{"amount":{"amount":"1","currency":"PLN"},"planId":"{{plan}}"},{"amount":{"amount":"1","currency":"PLN"},"planId":"{{plan}}"}]}"""), 400)
            .ShouldBe("allocation.duplicate_line");
        var lacking = Problem(await PreviewAsync($$"""{"amount":{"amount":"1","currency":"PLN"},"lines":[{"amount":{"amount":"1","currency":"PLN"},"bucketId":"{{car}}"}],"fromUnallocated":"PLN"}"""), 422);
        lacking.Extensions["code"].ShouldBe("bucket.insufficient_funds");
        Params(lacking)["date"].ShouldBe(Day(0));
        (await StateAsync()).Journal.Count.ShouldBe(before);
    }

    [Fact]
    public async Task AnAutomaticPreview_PlansByTheStoredPriorities_AsksOnATie_AndItsAnswerUsesThePaymentUp_WritingNothing()
    {
        var (car, plan, loan) = await PreparedAsync();
        var cushion = (await StateAsync()).Buckets.Single(bucket => bucket.Name == "Cushion").Id;
        var (trip, tripPlan) = await TripAsync();
        await SetPriorityAsync(cushion, 1);
        await SetPriorityAsync(car, 1);
        await SetPriorityAsync(trip, 1);
        await SaveSettingsAsync("ExtraDeposit");
        var before = await StateAsync();

        // Car's shortfall of 200 and the loan's 1 100 are served; the two dues (500 and 400) do not fit in the 400 left.
        JsonOf(await PreviewAsync("""{"amount":{"amount":"1700","currency":"PLN"},"lines":[],"mode":"Automatic"}""")).ShouldBe(
            "{\"amount\":{\"amount\":\"1700.00\",\"currency\":\"PLN\"},\"lines\":["
            + PlanLine(plan, "200.00", "200.00") + "," + LoanLine(loan, "1100.00") + "],"
            + "\"remainder\":{\"amount\":\"400.00\",\"currency\":\"PLN\"},"
            + "\"ask\":{\"priority\":1,\"stage\":\"Due\",\"targets\":["
            + "{\"planId\":\"" + plan + "\",\"loanId\":null,\"bucketId\":\"" + car + "\",\"amount\":{\"amount\":\"500.00\",\"currency\":\"PLN\"}},"
            + "{\"planId\":\"" + tripPlan + "\",\"loanId\":null,\"bucketId\":\"" + trip + "\",\"amount\":{\"amount\":\"400.00\",\"currency\":\"PLN\"}}]},"
            + "\"preselected\":null}");

        // The owner's answer, Trip then Car: the proposed lines stay, Trip takes the whole remainder, and Car's due gets no more.
        var answered = (await PreviewAsync($$"""{"amount":{"amount":"1700","currency":"PLN"},"mode":"Automatic","lines":[{"amount":{"amount":"200","currency":"PLN"},"planId":"{{plan}}"},{"amount":{"amount":"1100","currency":"PLN"},"loanId":"{{loan}}"},{"amount":{"amount":"400","currency":"PLN"},"planId":"{{tripPlan}}"}]}"""))
            .ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<AllocationPreviewDto>();
        answered.Ask.ShouldBeNull();
        answered.Lines.Select(line => line.Proposed.Amount).ShouldBe([200m, 1100m, 400m]);
        answered.Remainder.Amount.ShouldBe(0m);

        var after = await StateAsync();
        (after.Version, after.Journal.Count).ShouldBe((before.Version, before.Journal.Count));
    }

    [Fact]
    public async Task ThePreselection_FollowsTheStoredPolicy_InBothModes()
    {
        var (car, plan, loan) = await PreparedAsync();
        var cushion = (await StateAsync()).Buckets.Single(bucket => bucket.Name == "Cushion").Id;
        var (trip, tripPlan) = await TripAsync();
        await SetPriorityAsync(cushion, 1);
        await SetPriorityAsync(car, 2);
        await SetPriorityAsync(trip, 2);
        await SaveSettingsAsync("ExtraDeposit");

        // The loan first (priority 1), then Car's shortfall and due in one line and Trip's due; the best priority takes the rest.
        JsonOf(await PreviewAsync("""{"amount":{"amount":"2500","currency":"PLN"},"lines":[],"mode":"Automatic"}""")).ShouldBe(
            "{\"amount\":{\"amount\":\"2500.00\",\"currency\":\"PLN\"},\"lines\":["
            + LoanLine(loan, "1100.00") + "," + PlanLine(plan, "700.00", "700.00") + "," + PlanLine(tripPlan, "400.00", "400.00") + "],"
            + "\"remainder\":{\"amount\":\"300.00\",\"currency\":\"PLN\"},\"ask\":null,"
            + "\"preselected\":{\"planId\":null,\"loanId\":null,\"bucketId\":\"" + cushion + "\",\"amount\":{\"amount\":\"300.00\",\"currency\":\"PLN\"}}}");

        const string Manual = """{"amount":{"amount":"100","currency":"PLN"},"lines":[{"amount":{"amount":"40","currency":"PLN"},"unallocated":"PLN"}]}""";
        await SaveSettingsAsync("RepayLoan");
        JsonOf(await PreviewAsync(Manual)).ShouldEndWith(
            "\"ask\":null,\"preselected\":{\"planId\":null,\"loanId\":\"" + loan + "\",\"bucketId\":null,\"amount\":{\"amount\":\"60.00\",\"currency\":\"PLN\"}}}");

        await SaveSettingsAsync("Prepay");
        await SetPriorityAsync(car, 1);
        JsonOf(await PreviewAsync(Manual)).ShouldEndWith(
            "\"ask\":null,\"preselected\":{\"planId\":\"" + plan + "\",\"loanId\":null,\"bucketId\":null,\"amount\":{\"amount\":\"60.00\",\"currency\":\"PLN\"}}}");
    }

    [Fact]
    public async Task APreviewWithoutAMode_IsManual_AlsoWithPrioritiesSet()
    {
        var (car, plan, _) = await PreparedAsync();
        await SetPriorityAsync(car, 1);
        var body = $$"""{"amount":{"amount":"2000","currency":"PLN"},"lines":[{"amount":{"amount":"800","currency":"PLN"},"planId":"{{plan}}"}]""";

        var without = JsonOf(await PreviewAsync(body + "}"));

        without.ShouldBe(
            "{\"amount\":{\"amount\":\"2000.00\",\"currency\":\"PLN\"},\"lines\":[" + PlanLine(plan, "800.00", "700.00", "\"PlanDue\"") + "],"
            + "\"remainder\":{\"amount\":\"1300.00\",\"currency\":\"PLN\"},\"ask\":null,\"preselected\":null}");
        JsonOf(await PreviewAsync(body + ",\"mode\":\"Manual\"}")).ShouldBe(without);
    }

    [Theory]
    [InlineData(",\"lines\":[],\"mode\":\"automatic\"", "mode")]
    [InlineData(",\"lines\":[],\"mode\":\"Auto\"", "mode")]
    [InlineData(",\"lines\":[],\"mode\":\"1\"", "mode")]
    [InlineData(",\"lines\":[],\"mode\":1", "mode")]
    [InlineData(",\"lines\":[],\"mode\":null", "mode")]
    [InlineData(",\"mode\":\"Manual\"", null)]
    [InlineData(",\"mode\":\"Automatic\"", null)]
    [InlineData(",\"lines\":null", "lines")]
    [InlineData(",\"lines\":null,\"mode\":\"Automatic\"", "lines")]
    public async Task AModeOrLines_ThatCannotBeRead_Is400JsonFormat(string rest, string? field)
    {
        await SaveSettingsAsync();

        var problem = Problem(await PreviewAsync("{\"amount\":{\"amount\":\"1\",\"currency\":\"PLN\"}" + rest + "}"), 400);

        problem.Extensions["code"].ShouldBe(ErrorCodes.ValidationFailed);
        Params(problem)["rule"].ShouldBe(RequestBody.UnreadableRule);
        Params(problem).GetValueOrDefault("field").ShouldBe(field);
    }

    [Fact]
    public async Task EmptyLines_AreRefusedInManualMode_AndProposeNothingInAutomaticWithoutPriorities()
    {
        await SaveSettingsAsync();

        Rule(await PreviewAsync("""{"amount":{"amount":"1","currency":"PLN"},"lines":[],"mode":"Manual"}""")).ShouldBe(("lines", "NotEmptyValidator"));
        JsonOf(await PreviewAsync("""{"amount":{"amount":"1","currency":"PLN"},"lines":[],"mode":"Automatic"}""")).ShouldBe(
            "{\"amount\":{\"amount\":\"1.00\",\"currency\":\"PLN\"},\"lines\":[],\"remainder\":{\"amount\":\"1.00\",\"currency\":\"PLN\"},\"ask\":null,\"preselected\":null}");
    }

    [Fact]
    public async Task BeforeTheFirstSetup_BothAreSettingsNotFound()
    {
        Code(await PreviewAsync("""{"amount":{"amount":"1","currency":"PLN"},"lines":[{"amount":{"amount":"1","currency":"PLN"},"unallocated":"PLN"}]}"""), 404).ShouldBe("settings.not_found");
        Code(await AllocateAsync(Allocation("1", Line("1", "\"unallocated\":\"PLN\""))), 404).ShouldBe("settings.not_found");
    }

    [Fact]
    public async Task TheShape_IsValidationFailed_WithItsFieldAndRule()
    {
        await SaveSettingsAsync();
        var bucket = Guid.CreateVersion7();

        Rule(await AllocateAsync(Allocation("1"))).ShouldBe(("lines", "NotEmptyValidator"));
        Rule(await AllocateAsync(Allocation("1", Line("1", string.Empty)))).ShouldBe(("lines[0]", "ExactlyOneTarget"));
        Rule(await AllocateAsync(Allocation("1", Line("1", $"\"bucketId\":\"{bucket}\",\"unallocated\":\"PLN\"")))).ShouldBe(("lines[0]", "ExactlyOneTarget"));
        Rule(await AllocateAsync(Allocation("1", Line("1", $"\"loanId\":\"{bucket}\",\"raiseLimit\":{{\"id\":\"{Guid.CreateVersion7()}\",\"limit\":{{\"amount\":\"5\",\"currency\":\"PLN\"}}}}"))))
            .ShouldBe(("lines[0].raiseLimit", "RaiseOnPlanOrBucket"));
        var raiseId = Guid.CreateVersion7();
        string Raised(Guid target) => $"\"bucketId\":\"{target}\",\"raiseLimit\":{{\"id\":\"{raiseId}\",\"limit\":{{\"amount\":\"5\",\"currency\":\"PLN\"}}}}";
        Rule(await AllocateAsync(Allocation("2", Line("1", Raised(bucket)), Line("1", Raised(Guid.CreateVersion7())))))
            .ShouldBe(("lines", "DistinctIds"));
        Rule(await AllocateAsync(AllocationFrom("1", Line("1", "\"unallocated\":\"PLN\""), from: $",\"fromBucketId\":\"{bucket}\",\"fromUnallocated\":\"PLN\""))).ShouldBe(("fromBucketId", "AtMostOneTarget"));
        Rule(await AllocateAsync(AllocationFrom("1", Line("1", "\"unallocated\":\"PLN\""), from: ",\"note\":\" Salary\""))).ShouldBe(("note", "NoSurroundingWhiteSpace"));
        Rule(await PreviewAsync("""{"amount":{"amount":"1","currency":"PLN"},"lines":[]}""")).ShouldBe(("lines", "NotEmptyValidator"));
        Rule(await PreviewAsync("""{"amount":{"amount":"1","currency":"PLN"},"lines":[{"amount":{"amount":"1","currency":"PLN"}}]}""")).ShouldBe(("lines[0]", "ExactlyOneTarget"));
        (await StateAsync()).Journal.ShouldBeEmpty();
    }

    [Fact]
    public async Task AnIdThatIsNotVersion7_IsIdInvalid()
    {
        await SaveSettingsAsync();
        var body = $$"""{"groupId":"{{Guid.NewGuid()}}","amount":{"amount":"1","currency":"PLN"},"occurredOn":"{{Day(0)}}","lines":[{"id":"{{Guid.CreateVersion7()}}","amount":{"amount":"1","currency":"PLN"},"unallocated":"PLN"}]}""";

        Code(await AllocateAsync(body), 400).ShouldBe(ErrorCodes.IdInvalid);
    }

    [Theory]
    [InlineData("""{"amount":{"amount":1,"currency":"PLN"},"lines":[{"amount":{"amount":"1","currency":"PLN"},"unallocated":"PLN"}]}""", "amount")]
    [InlineData("""{"amount":{"amount":"1","currency":"PLN"}}""", null)]
    [InlineData("""{"amount":{"amount":"1","currency":"PLN"},"lines":[{"unallocated":"PLN"}]}""", null)]
    [InlineData("""{"amount":{"amount":"1","currency":"PLN"},"lines":[{"amount":{"amount":"1","currency":"PLN"},"unallocated":"PLN","extra":1}]}""", null)]
    [InlineData("""{"amount":{"amount":"1","currency":"PLN"},"lines":[],"fromUnallocated":"XXX"}""", null)]
    [InlineData("""{"amount":{"amount":"1","currency":"PLN"},"lines":[],"occurredOn":"2026-01-01"}""", null)]
    public async Task APreviewBody_ThatCannotBeRead_Is400JsonFormat(string json, string? field)
    {
        await SaveSettingsAsync();

        var problem = Problem(await PreviewAsync(json), 400);

        problem.Extensions["code"].ShouldBe(ErrorCodes.ValidationFailed);
        Params(problem)["rule"].ShouldBe(RequestBody.UnreadableRule);
        if (field is not null)
        {
            Params(problem)["field"].ShouldBe(field);
        }
    }

    [Theory]
    [InlineData("""{"groupId":"GROUP","amount":{"amount":"1","currency":"PLN"},"occurredOn":"DAY","lines":[{"id":"ID","amount":"1","unallocated":"PLN"}]}""")]
    [InlineData("""{"groupId":"GROUP","amount":{"amount":"1","currency":"PLN"},"lines":[{"id":"ID","amount":{"amount":"1","currency":"PLN"},"unallocated":"PLN"}]}""")]
    [InlineData("""{"amount":{"amount":"1","currency":"PLN"},"occurredOn":"DAY","lines":[{"id":"ID","amount":{"amount":"1","currency":"PLN"},"unallocated":"PLN"}]}""")]
    [InlineData("""{"groupId":"GROUP","amount":{"amount":"1","currency":"PLN"},"occurredOn":"DAY","lines":[{"amount":{"amount":"1","currency":"PLN"},"unallocated":"PLN"}]}""")]
    [InlineData("""{"groupId":"GROUP","amount":{"amount":"1","currency":"PLN"},"occurredOn":"DAY","lines":[{"id":"ID","amount":{"amount":"1","currency":"PLN"},"bucketId":"ID","raiseLimit":{"id":"ID"}}]}""")]
    [InlineData("""{"groupId":"GROUP","amount":{"amount":"1","currency":"PLN"},"occurredOn":"DAY","lines":[{"id":"ID","amount":{"amount":"1","currency":"PLN"},"unallocated":"PLN"}],"remainder":"x"}""")]
    public async Task AnAllocationBody_ThatCannotBeRead_Is400JsonFormat(string template)
    {
        await SaveSettingsAsync();
        var json = template.Replace("GROUP", Guid.CreateVersion7().ToString(), StringComparison.Ordinal)
            .Replace("ID", Guid.CreateVersion7().ToString(), StringComparison.Ordinal)
            .Replace("DAY", Day(0), StringComparison.Ordinal);

        var problem = Problem(await AllocateAsync(json), 400);

        Params(problem)["rule"].ShouldBe(RequestBody.UnreadableRule);
        (await StateAsync()).Journal.ShouldBeEmpty();
    }

    // Rows 1 to 8 of the phase's verification, with M the current month: Car with a plan of 500 from M-2, paid 500 in M-2 and 300 in
    // M-1 (700 due); Cushion holding 10 000 that lent 1 500 to the outside in M-1, 400 repaid today (1 100 outstanding).
    private async Task<(Guid Car, Guid Plan, Guid Loan)> PreparedAsync()
    {
        await SaveSettingsAsync();
        var cushion = await CreateBucketAsync("Cushion");
        var car = await CreateBucketAsync("Car");
        var (m2, m1) = (CurrentMonth.AddMonths(-2), CurrentMonth.AddMonths(-1));
        await OkAsync<AddDepositFunction>($$"""{"id":"{{Guid.CreateVersion7()}}","amount":{"amount":"10000","currency":"PLN"},"occurredOn":"{{Iso(m2.FirstDay)}}","bucketId":"{{cushion}}"}""");
        var plan = Guid.CreateVersion7();
        await OkAsync<CreatePlanFunction>($$"""{"id":"{{plan}}","bucketId":"{{car}}","amount":{"amount":"500","currency":"PLN"},"validFrom":"{{m2}}","occurredOn":"{{Iso(m2.FirstDay)}}"}""");
        await OkAsync<AddDepositFunction>($$"""{"id":"{{Guid.CreateVersion7()}}","amount":{"amount":"500","currency":"PLN"},"occurredOn":"{{Iso(m2.FirstDay.AddDays(9))}}","bucketId":"{{car}}","planId":"{{plan}}"}""");
        await OkAsync<AddDepositFunction>($$"""{"id":"{{Guid.CreateVersion7()}}","amount":{"amount":"300","currency":"PLN"},"occurredOn":"{{Iso(m1.FirstDay.AddDays(9))}}","bucketId":"{{car}}","planId":"{{plan}}"}""");
        var loan = Guid.CreateVersion7();
        await OkAsync<AddBorrowFunction>($$"""{"id":"{{loan}}","lenderBucketId":"{{cushion}}","principal":{"amount":"1500","currency":"PLN"},"occurredOn":"{{Iso(m1.FirstDay)}}"}""");
        await OkAsync<AddRepaymentFunction>($$"""{"id":"{{Guid.CreateVersion7()}}","loanId":"{{loan}}","amount":{"amount":"400","currency":"PLN"},"occurredOn":"{{Day(0)}}"}""");
        return (car, plan, loan);
    }

    // Beside the prepared scenario: Trip with a plan of 400 from the current month.
    private async Task<(Guid Trip, Guid Plan)> TripAsync()
    {
        var trip = await CreateBucketAsync("Trip");
        var plan = Guid.CreateVersion7();
        await OkAsync<CreatePlanFunction>($$"""{"id":"{{plan}}","bucketId":"{{trip}}","amount":{"amount":"400","currency":"PLN"},"validFrom":"{{CurrentMonth}}","occurredOn":"{{Day(0)}}"}""");
        return (trip, plan);
    }

    private async Task SetPriorityAsync(Guid bucket, int priority)
    {
        await using var scope = await ScopeAsync();
        var function = ActivatorUtilities.CreateInstance<SetBucketPriorityFunction>(scope.ServiceProvider);
        (await function.Run(JsonRequest($$"""{"priority":{{priority}}}"""), bucket.ToString(), Cancellation)).ShouldBeOfType<NoContentResult>();
    }

    private static string JsonOf(IActionResult result) =>
        JsonSerializer.Serialize(result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<AllocationPreviewDto>(), FinTrackJson.Options);

    private static string PlanLine(Guid plan, string requested, string proposed, string cappedBy = "null") =>
        PreviewLine("\"" + plan + "\"", "null", requested, proposed, cappedBy);

    private static string LoanLine(Guid loan, string amount) => PreviewLine("null", "\"" + loan + "\"", amount, amount, "null");

    private static string PreviewLine(string planId, string loanId, string requested, string proposed, string cappedBy) =>
        "{\"planId\":" + planId + ",\"loanId\":" + loanId + ",\"bucketId\":null,\"unallocated\":null,"
        + "\"requested\":{\"amount\":\"" + requested + "\",\"currency\":\"PLN\"},\"proposed\":{\"amount\":\"" + proposed + "\",\"currency\":\"PLN\"},"
        + "\"cappedBy\":" + cappedBy + ",\"loansOfBucketId\":null,\"loans\":null}";

    private static string Allocation(string amount, params string[] lines) => Allocation(amount, lines, from: string.Empty);

    private static string Allocation(string amount, string[] lines, string from) =>
        $$"""{"groupId":"{{Guid.CreateVersion7()}}","amount":{"amount":"{{amount}}","currency":"PLN"},"occurredOn":"{{Day(0)}}","lines":[{{string.Join(",", lines)}}]{{from}}}""";

    private static string AllocationFrom(string amount, string line, string from) => Allocation(amount, [line], from);

    private static string Line(string amount, string target) =>
        $$"""{"id":"{{Guid.CreateVersion7()}}","amount":{"amount":"{{amount}}","currency":"PLN"}{{(target.Length == 0 ? string.Empty : "," + target)}}}""";

    private static string Day(int offset) => Iso(DateOnly.FromDateTime(DateTime.UtcNow.AddDays(offset)));

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // The entry as JSON, without the instant it was recorded (set by the clock).
    private static string Json(JournalEntryDto entry)
    {
        var node = JsonNode.Parse(JsonSerializer.Serialize(entry, FinTrackJson.Options))!.AsObject();
        node.Remove("recordedAt");
        return node.ToJsonString();
    }

    private async Task SaveSettingsAsync(string remainderPolicy = "Ask") =>
        await OkAsync<SaveOwnerSettingsFunction>($$"""{"reportingCurrency":"PLN","timeZone":"Etc/UTC","locale":"pl-PL","remainderPolicy":"{{remainderPolicy}}"}""");

    private async Task<Guid> CreateBucketAsync(string name)
    {
        var id = Guid.CreateVersion7();
        await OkAsync<CreateBucketFunction>($$"""{"id":"{{id}}","name":"{{name}}","currency":"PLN","kind":"Savings"}""");
        return id;
    }

    // Runs a POST function without route values, which must answer 204.
    private async Task OkAsync<TFunction>(string json)
    {
        await using var scope = await ScopeAsync();
        var function = ActivatorUtilities.CreateInstance<TFunction>(scope.ServiceProvider)!;
        var run = typeof(TFunction).GetMethod("Run")!;
        var result = await (Task<IActionResult>)run.Invoke(function, [JsonRequest(json), Cancellation])!;
        result.ShouldBeOfType<NoContentResult>($"{typeof(TFunction).Name}: {(result as ObjectResult)?.Value}");
    }

    private async Task<IActionResult> PreviewAsync(string json)
    {
        await using var scope = await ScopeAsync();
        return await ActivatorUtilities.CreateInstance<PreviewAllocationFunction>(scope.ServiceProvider).Run(JsonRequest(json), Cancellation);
    }

    private async Task<IActionResult> AllocateAsync(string json)
    {
        await using var scope = await ScopeAsync();
        return await ActivatorUtilities.CreateInstance<AllocatePaymentFunction>(scope.ServiceProvider).Run(JsonRequest(json), Cancellation);
    }

    private async Task<IActionResult> JournalAsync()
    {
        await using var scope = await ScopeAsync();
        var request = new DefaultHttpContext().Request;
        request.QueryString = new QueryString("?limit=200");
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

    private static (string Field, string Rule) Rule(IActionResult result)
    {
        var problem = Problem(result, 400);
        problem.Extensions["code"].ShouldBe(ErrorCodes.ValidationFailed);
        return ((string)Params(problem)["field"], (string)Params(problem)["rule"]);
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
