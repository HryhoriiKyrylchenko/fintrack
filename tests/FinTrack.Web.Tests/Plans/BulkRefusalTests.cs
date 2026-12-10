using FinTrack.Web.Plans;
using FinTrack.Web.Resources;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Plans;

/// <summary>When a bulk pause or resume may be sent again after an answer that was not an acceptance (plan 2 step 11).</summary>
public class BulkRefusalTests
{
    private static BulkRefusal Refusal(string code) => new(new ErrorInfo(code, new Dictionary<string, string>()));

    [Theory]
    [InlineData("client.api_unreachable", true)]
    [InlineData("client.unexpected_response", true)]
    [InlineData("server.error", true)]
    [InlineData("concurrency.conflict", true)]
    [InlineData("plan.past_period_changed", false)]
    [InlineData("plan.pause_overlaps", false)]
    [InlineData("entry.date_in_future", false)]
    [InlineData("entry.id_reused", false)]
    public void ASendAgain_IsOfferedOnlyWhereItCanSucceedWithTheSameIds(string code, bool canSendAgain) =>
        Refusal(code).CanSendAgain.ShouldBe(canSendAgain);

    [Theory]
    [InlineData("client.api_unreachable")]
    [InlineData("client.unexpected_response")]
    [InlineData("server.error")]
    public void AFailureOfTheConnection_HasNoHeading_BecauseNothingIsKnownAboutTheWrite(string code)
    {
        var refusal = Refusal(code);

        refusal.IsTransportFailure.ShouldBeTrue();
        refusal.Heading([], L, English).ShouldBeNull();
    }

    [Fact]
    public void AConcurrencyConflict_SaysNothingWasWritten_AndCanBeSentAgain()
    {
        var refusal = Refusal("concurrency.conflict");

        refusal.IsTransportFailure.ShouldBeFalse();
        refusal.Heading([], L, English).ShouldBe("Nothing was written.");
    }

    [Theory]
    [InlineData("plan.past_period_changed", false)]
    [InlineData("entry.id_reused", false)]
    [InlineData("concurrency.conflict", true)]
    [InlineData("server.error", true)]
    public async Task ConfirmStaysOff_AfterARealRefusal_UntilAnEditClearsIt(string code, bool confirmStays)
    {
        var plan = Row(Plan(Holiday, currentPause: Pause(M(2026, 10), null)), Holiday);
        var form = BulkResumeForm.Create([plan], Today, English);
        form.CanConfirm.ShouldBeTrue();
        var problem = "{\"status\":422,\"code\":\"" + code + "\",\"params\":{}}";

        await form.SubmitAsync(Client([], problem: problem), TestContext.Current.CancellationToken);

        form.CanConfirm.ShouldBe(confirmStays);
        form.SetTicked(plan.Plan.Id, true);
        form.CanConfirm.ShouldBeTrue();
    }
}
