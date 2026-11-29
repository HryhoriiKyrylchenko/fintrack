using System.Net;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Monetary;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Plans;

/// <summary>The plan calls go to the Api's routes (plan 1b step 9 and 13) with the contract's bodies.</summary>
public class PlansClientTests
{
    private const string PlanText = "0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b";
    private const string PauseText = "0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2c";
    private const string EntryText = "0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2d";
    private const string BucketText = "0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2e";
    private static readonly Guid PlanId = Guid.Parse(PlanText);
    private static readonly Guid PauseId = Guid.Parse(PauseText);
    private static readonly Guid EntryId = Guid.Parse(EntryText);
    private static readonly DateOnly Day = new(2026, 11, 29);

    private readonly List<(HttpMethod Method, string Uri, string? Body)> sent = [];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false, Base + "v1/plans")]
    [InlineData(true, Base + "v1/plans?includeEnded=true")]
    public async Task List_AsksForEndedPlansOnlyWhenWanted(bool includeEnded, string expected)
    {
        var answer = "[{\"id\":\"" + PlanText + "\",\"bucketId\":\"" + BucketText + "\",\"amount\":{\"amount\":\"500.00\",\"currency\":\"PLN\"},"
            + "\"validFrom\":\"2026-11\",\"validTo\":null,\"effectiveEnd\":null,\"status\":\"LimitReached\",\"dueNow\":{\"amount\":\"500.00\",\"currency\":\"PLN\"},"
            + "\"shortfall\":{\"amount\":\"0.00\",\"currency\":\"PLN\"},\"prepaid\":{\"amount\":\"0.00\",\"currency\":\"PLN\"},"
            + "\"currentPause\":{\"id\":\"" + PauseText + "\",\"from\":\"2026-11\",\"to\":null,\"mode\":\"Skip\"}}]";

        var result = await Client(sent, answer).ListAsync(includeEnded, Cancellation);

        var plan = result.Value!.ShouldHaveSingleItem();
        plan.Id.ShouldBe(PlanId);
        plan.Status.ShouldBe(PlanStatus.LimitReached);
        plan.ValidFrom.ShouldBe(M(2026, 11));
        plan.CurrentPause!.Mode.ShouldBe(PauseMode.Skip);
        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Get, expected, null));
    }

    [Fact]
    public async Task Get_AsksForOnePlan_AndReadsItsVersionsPausesAndPeriods()
    {
        var answer = "{\"id\":\"" + PlanText + "\",\"bucketId\":\"" + BucketText + "\",\"amount\":{\"amount\":\"500.00\",\"currency\":\"PLN\"},"
            + "\"validFrom\":\"2026-10\",\"validTo\":\"2027-03\",\"effectiveEnd\":\"2027-04\",\"status\":\"Active\",\"dueNow\":{\"amount\":\"0.00\",\"currency\":\"PLN\"},"
            + "\"shortfall\":{\"amount\":\"0.00\",\"currency\":\"PLN\"},\"prepaid\":{\"amount\":\"0.00\",\"currency\":\"PLN\"},\"currentPause\":null,"
            + "\"versions\":[{\"id\":\"" + PlanText + "\",\"from\":\"2026-10\",\"amount\":{\"amount\":\"500.00\",\"currency\":\"PLN\"}}],"
            + "\"pauses\":[{\"id\":\"" + PauseText + "\",\"from\":\"2026-12\",\"to\":\"2027-01\",\"mode\":\"Shift\"}],"
            + "\"periods\":[{\"month\":\"2026-10\",\"accrued\":{\"amount\":\"500.00\",\"currency\":\"PLN\"},\"settled\":{\"amount\":\"500.00\",\"currency\":\"PLN\"},\"state\":\"Paid\","
            + "\"waived\":{\"amount\":\"0.00\",\"currency\":\"PLN\"}}]}";

        var result = await Client(sent, answer).GetAsync(PlanId, Cancellation);

        var detail = result.Value!;
        detail.EffectiveEnd.ShouldBe(M(2027, 4));
        detail.Pauses.ShouldHaveSingleItem().To.ShouldBe(M(2027, 1));
        detail.Periods.ShouldHaveSingleItem().State.ShouldBe(PlanPeriodState.Paid);
        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Get, Base + "v1/plans/" + PlanText, null));
    }

    [Fact]
    public async Task Create_PostsTheRequest()
    {
        var result = await Client(sent).CreateAsync(new CreatePlanRequest(EntryId, Guid.Parse(BucketText), Money.From(500m, Currency.Pln), M(2026, 11), Day, M(2027, 3), "Summer"), Cancellation);

        result.IsSuccess.ShouldBeTrue();
        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Post, Base + "v1/plans",
            "{\"id\":\"" + EntryText + "\",\"bucketId\":\"" + BucketText + "\",\"amount\":{\"amount\":\"500.00\",\"currency\":\"PLN\"},\"validFrom\":\"2026-11\","
            + "\"occurredOn\":\"2026-11-29\",\"validTo\":\"2027-03\",\"note\":\"Summer\",\"tags\":null}"));
    }

    [Fact]
    public async Task ChangeAmount_PostsToTheAmountRoute()
    {
        await Client(sent).ChangeAmountAsync(PlanId, new ChangePlanAmountRequest(EntryId, Money.From(450m, Currency.Pln), M(2026, 12), Day), Cancellation);

        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Post, Base + "v1/plans/" + PlanText + "/amount",
            "{\"id\":\"" + EntryText + "\",\"amount\":{\"amount\":\"450.00\",\"currency\":\"PLN\"},\"from\":\"2026-12\",\"occurredOn\":\"2026-11-29\",\"note\":null,\"tags\":null}"));
    }

    [Fact]
    public async Task SetEnd_PostsToTheEndRoute_AndNoEndIsNull()
    {
        await Client(sent).SetEndAsync(PlanId, new SetPlanEndRequest(EntryId, Day), Cancellation);

        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Post, Base + "v1/plans/" + PlanText + "/end",
            "{\"id\":\"" + EntryText + "\",\"occurredOn\":\"2026-11-29\",\"validTo\":null,\"note\":null,\"tags\":null}"));
    }

    [Fact]
    public async Task Pause_PostsToThePausesRoute_WithTheModeAsItsName()
    {
        await Client(sent).PauseAsync(PlanId, new PausePlanRequest(EntryId, M(2026, 12), PauseMode.Skip, Day, M(2027, 1)), Cancellation);

        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Post, Base + "v1/plans/" + PlanText + "/pauses",
            "{\"id\":\"" + EntryText + "\",\"from\":\"2026-12\",\"mode\":\"Skip\",\"occurredOn\":\"2026-11-29\",\"to\":\"2027-01\",\"note\":null,\"tags\":null}"));
    }

    [Fact]
    public async Task ChangePause_PostsToThePausesRoute_OfThatPause()
    {
        await Client(sent).ChangePauseAsync(PlanId, PauseId, new ChangePlanPauseRequest(EntryId, M(2026, 12), PauseMode.Shift, Day, M(2026, 12)), Cancellation);

        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Post, Base + "v1/plans/" + PlanText + "/pauses/" + PauseText,
            "{\"id\":\"" + EntryText + "\",\"from\":\"2026-12\",\"mode\":\"Shift\",\"occurredOn\":\"2026-11-29\",\"to\":\"2026-12\",\"note\":null,\"tags\":null}"));
    }

    [Fact]
    public async Task Waive_PostsToTheWaiversRoute()
    {
        await Client(sent).WaiveAsync(PlanId, new WaiveShortfallRequest(EntryId, Money.From(125.5m, Currency.Pln), Day, "Agreed"), Cancellation);

        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Post, Base + "v1/plans/" + PlanText + "/waivers",
            "{\"id\":\"" + EntryText + "\",\"amount\":{\"amount\":\"125.50\",\"currency\":\"PLN\"},\"occurredOn\":\"2026-11-29\",\"note\":\"Agreed\",\"tags\":null}"));
    }

    [Fact]
    public async Task AFailure_KeepsTheApisCode_AndItsParameters()
    {
        var problem = "{\"type\":\"urn:fintrack:error:plan.past_period_changed\",\"title\":\"plan.past_period_changed\",\"status\":422,"
            + "\"code\":\"plan.past_period_changed\",\"params\":{\"month\":\"2026-10\"},\"errors\":[]}";

        var result = await Client(sent, problem: problem).ChangeAmountAsync(PlanId, new ChangePlanAmountRequest(EntryId, Money.From(450m, Currency.Pln), M(2026, 10), Day), Cancellation);

        result.IsSuccess.ShouldBeFalse();
        result.ErrorCode.ShouldBe("plan.past_period_changed");
        result.ErrorParams["month"].GetString().ShouldBe("2026-10");
    }

    [Fact]
    public async Task AnUnknownPlan_IsAFailureWithItsCode()
    {
        var problem = "{\"type\":\"urn:fintrack:error:plan.not_found\",\"title\":\"plan.not_found\",\"status\":404,\"code\":\"plan.not_found\",\"params\":{},\"errors\":[]}";

        var result = await Client(sent, problem: problem, status: HttpStatusCode.NotFound).GetAsync(Guid.CreateVersion7(), Cancellation);

        result.Value.ShouldBeNull();
        result.ErrorCode.ShouldBe("plan.not_found");
    }
}
