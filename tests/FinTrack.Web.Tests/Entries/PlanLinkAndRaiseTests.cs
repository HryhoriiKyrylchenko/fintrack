using System.Globalization;
using System.Text.Json;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Json;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Entries;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Entries;

/// <summary>
/// A plan in the deposit and transfer forms and the limit raise (plan 1b step 15, B9, B12, B21): only the receiving bucket's plans are
/// offered, none is chosen by default, a plan of another bucket is dropped, and a raise carries three distinct IDs made once per form.
/// </summary>
public class PlanLinkAndRaiseTests
{
    private static readonly BucketDto Cushion = Bucket("Cushion", Currency.Pln);
    private static readonly BucketDto Unallocated = Bucket(null, Currency.Pln) with { SystemRole = BucketSystemRole.Unallocated };
    private static readonly IReadOnlyList<BucketDto> Buckets = [Cushion, Holiday, Car, Unallocated];

    private static readonly PlanDto HolidayPlan = Plan(Holiday, 500m, dueNow: 500m);
    private static readonly PlanDto HolidayTopUp = Plan(Holiday, 100m);
    private static readonly PlanDto CarPlan = Plan(Car, 300m);

    private static readonly IReadOnlyList<PlanDto> AllPlans = [HolidayPlan, CarPlan, HolidayTopUp];

    [Fact]
    public void ADepositOffersThePlansOfItsBucket_InTheApisOrder_AndNoOtherPlans()
    {
        var form = Form(EntryKind.Deposit);
        form.TargetKey = Holiday.Id.ToString();

        form.OfferedPlans.Select(plan => plan.Id).ShouldBe([HolidayPlan.Id, HolidayTopUp.Id]);
    }

    [Fact]
    public void ATransferOffersThePlansOfItsDestination_NotOfItsSource()
    {
        var form = Form(EntryKind.Transfer);
        form.FromKey = Holiday.Id.ToString();
        form.ToKey = Car.Id.ToString();

        form.OfferedPlans.ShouldBe([CarPlan]);
    }

    [Fact]
    public void NoPlanIsOffered_ForUnallocated_ForABucketWithoutPlans_OrForOtherKinds()
    {
        var form = Form(EntryKind.Deposit);

        form.OfferedPlans.ShouldBeEmpty();

        form.TargetKey = "unallocated:PLN";
        form.OfferedPlans.ShouldBeEmpty();

        form.TargetKey = Cushion.Id.ToString();
        form.OfferedPlans.ShouldBeEmpty();

        form.TargetKey = Holiday.Id.ToString();
        form.Kind = EntryKind.Spend;
        form.OfferedPlans.ShouldBeEmpty();
    }

    [Fact]
    public void NoPlanIsChosenByDefault_EvenForABucketWithOne_AndTheRequestCarriesNone()
    {
        var form = Form(EntryKind.Deposit);
        form.TargetKey = Car.Id.ToString();
        form.AmountText = "40";

        form.OfferedPlans.ShouldHaveSingleItem();
        form.PlanKey.ShouldBeNull();
        form.Plan.ShouldBeNull();
        form.ToDraft()!.Plan.ShouldBeNull();
        ((AddDepositRequest)form.ToDraft()!.ToRequest().Body).PlanId.ShouldBeNull();
    }

    [Fact]
    public void ADepositWithAPlan_SendsItsId_AndATransferToo()
    {
        var deposit = Form(EntryKind.Deposit);
        deposit.TargetKey = Holiday.Id.ToString();
        deposit.PlanKey = HolidayTopUp.Id.ToString();
        deposit.AmountText = "100";

        var depositRequest = (AddDepositRequest)deposit.ToDraft()!.ToRequest().Body;
        depositRequest.PlanId.ShouldBe(HolidayTopUp.Id);
        depositRequest.RaiseLimit.ShouldBeNull();
        depositRequest.GroupId.ShouldBeNull();

        var transfer = Form(EntryKind.Transfer);
        transfer.FromKey = Car.Id.ToString();
        transfer.ToKey = Holiday.Id.ToString();
        transfer.PlanKey = HolidayPlan.Id.ToString();
        transfer.AmountText = "20";
        transfer.TransferInput = TransferInput.ReceivedAmount;
        transfer.ReceivedText = "90";

        var request = transfer.ToDraft()!.ToRequest();
        request.Path.ShouldBe("v1/journal/transfers");
        ((AddTransferRequest)request.Body).PlanId.ShouldBe(HolidayPlan.Id);
    }

    [Fact]
    public void AChosenPlan_IsDroppedWhenTheBucketChanges_InADepositAndInATransfer()
    {
        var deposit = Form(EntryKind.Deposit);
        deposit.TargetKey = Holiday.Id.ToString();
        deposit.PlanKey = HolidayPlan.Id.ToString();
        deposit.Plan.ShouldBe(HolidayPlan);

        deposit.TargetKey = Car.Id.ToString();
        deposit.PlanKey.ShouldBeNull();

        var transfer = Form(EntryKind.Transfer);
        transfer.ToKey = Holiday.Id.ToString();
        transfer.PlanKey = HolidayPlan.Id.ToString();

        transfer.ToKey = Cushion.Id.ToString();
        transfer.PlanKey.ShouldBeNull();
    }

    [Fact]
    public void AChosenPlan_StaysWhenTheSameBucketIsChosenAgain_AndIsDroppedWhenTheKindStopsOfferingIt()
    {
        var form = Form(EntryKind.Deposit);
        form.TargetKey = Holiday.Id.ToString();
        form.PlanKey = HolidayPlan.Id.ToString();

        form.TargetKey = Holiday.Id.ToString();
        form.PlanKey.ShouldBe(HolidayPlan.Id.ToString());

        form.Kind = EntryKind.Spend;
        form.PlanKey.ShouldBeNull();
    }

    [Fact]
    public void APlanOfAnotherBucket_IsNeverSent_EvenIfItsKeyIsSet()
    {
        var form = Form(EntryKind.Deposit);
        form.TargetKey = Holiday.Id.ToString();
        form.AmountText = "10";
        form.PlanKey = CarPlan.Id.ToString();

        form.Plan.ShouldBeNull();
        ((AddDepositRequest)form.ToDraft()!.ToRequest().Body).PlanId.ShouldBeNull();
    }

    [Fact]
    public void Preselect_PutsTheBucketIntoTheDepositAndTheTransfer_SoSwitchingTheKindKeepsThePlan()
    {
        var form = Form(EntryKind.Deposit);

        form.Preselect(Holiday.Id.ToString(), HolidayTopUp.Id.ToString());

        form.TargetKey.ShouldBe(Holiday.Id.ToString());
        form.ToKey.ShouldBe(Holiday.Id.ToString());
        form.Plan.ShouldBe(HolidayTopUp);
        form.AmountText.ShouldBeNull();

        form.Kind = EntryKind.Transfer;
        form.Plan.ShouldBe(HolidayTopUp);
    }

    [Fact]
    public void Preselect_IgnoresABucketThatIsNotOffered_AndAPlanThatTheBucketDoesNotHave()
    {
        var form = Form(EntryKind.Deposit);

        form.Preselect(Guid.NewGuid().ToString(), HolidayPlan.Id.ToString());
        form.TargetKey.ShouldBeNull();
        form.PlanKey.ShouldBeNull();

        form.Preselect(Holiday.Id.ToString(), CarPlan.Id.ToString());
        form.TargetKey.ShouldBe(Holiday.Id.ToString());
        form.PlanKey.ShouldBeNull();

        form.Preselect(null, null);
        form.TargetKey.ShouldBe(Holiday.Id.ToString());
    }

    [Fact]
    public void ReplacingThePlans_DropsAChosenPlanThatIsGone_AndKeepsOneThatRemains()
    {
        var form = Form(EntryKind.Deposit);
        form.Preselect(Holiday.Id.ToString(), HolidayPlan.Id.ToString());

        form.ReplacePlans([HolidayPlan, CarPlan]);
        form.PlanKey.ShouldBe(HolidayPlan.Id.ToString());

        form.ReplacePlans([CarPlan]);
        form.PlanKey.ShouldBeNull();
        form.OfferedPlans.ShouldBeEmpty();
    }

    [Fact]
    public void WithoutAnAcceptedRaise_NoRaiseAndNoGroupIdAreSent()
    {
        var form = Form(EntryKind.Deposit);
        form.TargetKey = Holiday.Id.ToString();
        form.AmountText = "100";

        var json = JsonSerializer.Serialize(form.ToDraft()!.ToRequest().Body, FinTrackJson.Options);

        form.ToDraft()!.Raise.ShouldBeNull();
        json.ShouldContain("\"raiseLimit\":null");
        json.ShouldContain("\"groupId\":null");
    }

    [Fact]
    public void AnAcceptedRaise_IsSentWithItsTwoIds_DistinctFromTheDepositsAndFromEachOther()
    {
        var form = Form(EntryKind.Deposit);
        form.TargetKey = Holiday.Id.ToString();
        form.AmountText = "100";
        form.AcceptRaise(Money.From(1500m, Currency.Pln));

        var request = (AddDepositRequest)form.ToDraft()!.ToRequest().Body;

        request.RaiseLimit!.Limit.ShouldBe(Money.From(1500m, Currency.Pln));
        request.RaiseLimit.Id.ShouldBe(form.RaiseId);
        request.GroupId.ShouldBe(form.RaiseGroupId);
        new[] { request.Id, request.RaiseLimit.Id, request.GroupId!.Value }.Distinct().Count().ShouldBe(3);
        new[] { request.Id, request.RaiseLimit.Id, request.GroupId.Value }.ShouldAllBe(id => id.Version == 7);
    }

    [Fact]
    public void ARepeatedConfirm_SendsTheSameThreeIds()
    {
        var form = Form(EntryKind.Deposit);
        form.TargetKey = Holiday.Id.ToString();
        form.AmountText = "100";
        form.AcceptRaise(Money.From(1500m, Currency.Pln));

        var first = (AddDepositRequest)form.ToDraft()!.ToRequest().Body;
        form.AcceptRaise(Money.From(1500m, Currency.Pln));
        var second = (AddDepositRequest)form.ToDraft()!.ToRequest().Body;

        (second.Id, second.RaiseLimit!.Id, second.GroupId).ShouldBe((first.Id, first.RaiseLimit!.Id, first.GroupId));
    }

    [Fact]
    public void ADeclinedRaise_IsNotSent_AndTheDepositKeepsItsOwnId()
    {
        var form = Form(EntryKind.Deposit);
        form.TargetKey = Holiday.Id.ToString();
        form.AmountText = "100";
        var id = form.Id;
        form.AcceptRaise(Money.From(1500m, Currency.Pln));

        form.DeclineRaise();

        var request = (AddDepositRequest)form.ToDraft()!.ToRequest().Body;
        request.RaiseLimit.ShouldBeNull();
        request.GroupId.ShouldBeNull();
        request.Id.ShouldBe(id);
    }

    [Theory]
    [InlineData("Entries.PlansUnavailable", "Plans could not be read, so this entry cannot be linked to a plan now.")]
    [InlineData("Saved.Deposit.Raised", "Deposit saved: {0} to {1}. Limit raised to {2}")]
    public void TheNewPageTexts_AreInTheResources(string key, string text) => L[key].Value.ShouldBe(text);

    [Fact]
    public void TheLimitIntro_NamesEveryWayMoneyIsAddedBeyondTheLimit()
    {
        var intro = L["Buckets.Limit.Intro"].Value;

        intro.ShouldContain("deposits, transfers in, loans into it");
    }

    [Fact]
    public void ARaiseRefusedAgain_IsDropped_SoTheDraftNeverShowsTheStaleFigure_AndAReofferReplacesIt()
    {
        var form = Form(EntryKind.Deposit);
        form.TargetKey = Holiday.Id.ToString();
        form.AmountText = "100";
        form.AcceptRaise(Money.From(1500m, Currency.Pln));
        form.ToDraft()!.Raise!.Limit.ShouldBe(Money.From(1500m, Currency.Pln));
        var ids = (form.Id, form.RaiseId, form.RaiseGroupId);

        var rebuilt = form.DropRaiseAndRebuild();

        rebuilt!.Raise.ShouldBeNull();
        form.RaiseTo.ShouldBeNull();

        form.AcceptRaise(Money.From(1600m, Currency.Pln));
        var reoffered = form.ToDraft()!;
        reoffered.Raise!.Limit.ShouldBe(Money.From(1600m, Currency.Pln));
        (reoffered.Id, reoffered.Raise.Id, reoffered.Raise.GroupId).ShouldBe(ids);
    }

    [Fact]
    public void StartAnother_RenewsAllThreeIds_AndForgetsTheRaise_ButKeepsTheBucketAndPlan()
    {
        var form = Form(EntryKind.Deposit);
        form.Preselect(Holiday.Id.ToString(), HolidayPlan.Id.ToString());
        form.AmountText = "100";
        form.AcceptRaise(Money.From(1500m, Currency.Pln));
        var before = (form.Id, form.RaiseId, form.RaiseGroupId);

        form.StartAnother();

        form.Id.ShouldNotBe(before.Id);
        form.RaiseId.ShouldNotBe(before.RaiseId);
        form.RaiseGroupId.ShouldNotBe(before.RaiseGroupId);
        new[] { form.Id, form.RaiseId, form.RaiseGroupId }.Distinct().Count().ShouldBe(3);
        form.RaiseTo.ShouldBeNull();
        form.TargetKey.ShouldBe(Holiday.Id.ToString());
        form.PlanKey.ShouldBe(HolidayPlan.Id.ToString());
    }

    [Fact]
    public void ARaise_IsNeverSent_ForUnallocated_OrForAnotherKindOfEntry()
    {
        var unallocated = Form(EntryKind.Deposit);
        unallocated.TargetKey = "unallocated:PLN";
        unallocated.AmountText = "100";
        unallocated.AcceptRaise(Money.From(1500m, Currency.Pln));
        unallocated.ToDraft()!.Raise.ShouldBeNull();

        var spend = Form(EntryKind.Spend);
        spend.TargetKey = Holiday.Id.ToString();
        spend.AmountText = "100";
        spend.AcceptRaise(Money.From(1500m, Currency.Pln));
        spend.ToDraft()!.Raise.ShouldBeNull();
    }

    private static EntryFormModel Form(EntryKind kind) => EntryFormModel.Create(kind, Buckets, Currency.Pln, Today, CultureInfo.GetCultureInfo("en-US"), plans: AllPlans);
}
