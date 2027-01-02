using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Contracts.V1.Reconciliation;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Forms;
using FinTrack.Web.Entries;
using FinTrack.Web.Reconcile;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Entries;

/// <summary>
/// "Resolve with an adjustment" with home accounts (plan 2 C24, step 22): the address can name a group, the buckets offered are the
/// part's, the Api's bucket is preselected, and an empty choice says what to do.
/// </summary>
public class ReconcileGroupAdjustmentTests
{
    private static readonly DateOnly Day = new(2026, 11, 20);

    private static readonly BucketDto Cushion = Bucket("Cushion", Currency.Pln);
    private static readonly BucketDto Car = Bucket("Car", Currency.Pln);
    private static readonly BucketDto Trip = Bucket("Trip", Currency.Pln);
    private static readonly BucketDto Old = Bucket("Old", Currency.Pln) with { Status = BucketStatus.Archived };
    private static readonly BucketDto Unallocated = Bucket(null, Currency.Pln) with { SystemRole = BucketSystemRole.Unallocated };
    private static readonly IReadOnlyList<BucketDto> Buckets = [Cushion, Car, Trip, Old, Unallocated];

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    private static ProposedAdjustmentDto Proposal(AdjustmentDirection direction = AdjustmentDirection.Decrease, Currency? unallocated = null, Guid? bucketId = null) =>
        new(unallocated, Pln(10m), direction, bucketId);

    private static ReconciliationGroupDto Group(ProposedAdjustmentDto? proposal, params BucketDto[] buckets) =>
        new([.. buckets.Select(bucket => bucket.Id)], [], Pln(10m), Pln(0m), Pln(0m), null, proposal);

    private static ReconciliationDto Row(ProposedAdjustmentDto? restProposal, BucketDto[] rest, params ReconciliationGroupDto[] groups) =>
        new(Currency.Pln, Pln(10m), [], null, "reconciliation.no_accounts", false, restProposal)
        {
            Unbudgeted = Pln(0m),
            Groups = groups,
            Rest = new([.. rest.Select(bucket => bucket.Id)], [], Pln(0m), Pln(0m), null),
        };

    private static ReconcileAdjustment? From(ReconciliationDto row, BucketDto? group = null) =>
        ReconcileAdjustment.From(new ReconcileRequest(Day, Currency.Pln, group?.Id), [row], Buckets);

    private static EntryFormModel Form(ReconcileAdjustment adjustment)
    {
        var form = EntryFormModel.Create(EntryKind.Deposit, Buckets, Currency.Pln, Today, English);
        form.ApplyReconciliation(adjustment, "note");
        return form;
    }

    private static IEnumerable<string> Offered(ReconcileAdjustment adjustment) => Form(adjustment).Targets.Select(target => target.Key);

    [Fact]
    public void TheAddress_MayNameAGroupByABucket()
    {
        var id = Guid.CreateVersion7();

        ReconcileRequest.FromQuery("adjust", "2026-11-20", "PLN", Today, id.ToString("D"))!.GroupBucketId.ShouldBe(id);
        ReconcileRequest.FromQuery("adjust", "2026-11-20", "PLN", Today, null)!.GroupBucketId.ShouldBeNull();
        ReconcileLinks.Resolve(Day, Currency.Pln, id).ShouldBe(new FormLink($"entries/new?kind=adjust&reconcile=2026-11-20&currency=PLN&group={id:D}"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("cushion")]
    public void AnUnreadableGroup_GivesTheOrdinaryForm(string group) =>
        ReconcileRequest.FromQuery("adjust", "2026-11-20", "PLN", Today, group).ShouldBeNull();

    [Fact]
    public void TheGroupThatHoldsTheBucket_IsOfferedAlone_WithoutArchivedBuckets()
    {
        var row = Row(Proposal(), [Trip], Group(null, Unallocated), Group(Proposal(), Cushion, Car, Old));

        var adjustment = From(row, Car)!;

        Offered(adjustment).ShouldBe([Cushion.Id.ToString(), Car.Id.ToString()]);
        adjustment.PreselectedKey.ShouldBeNull();
        adjustment.HintKey.ShouldBe("Reconcile.ChooseBucket");
        adjustment.NoBucketKey.ShouldBeNull();
        Form(adjustment).TargetKey.ShouldBeNull();
    }

    [Fact]
    public void AGroupThatIsGone_OrHasNoProposal_LeavesNothingToSettle()
    {
        var row = Row(Proposal(), [Trip], Group(null, Cushion));

        From(row, Car).ShouldBeNull();
        From(row, Cushion).ShouldBeNull();
    }

    [Fact]
    public void AGroupsOnlyBucket_IsPreselected()
    {
        var adjustment = From(Row(null, [], Group(Proposal(bucketId: Car.Id), Car)), Car)!;

        adjustment.PreselectedKey.ShouldBe(Car.Id.ToString());
        adjustment.HintKey.ShouldBeNull();
        Form(adjustment).ToDraft()!.ToRequest().Body.ShouldBeOfType<AddAdjustmentRequest>().BucketId.ShouldBe(Car.Id);
    }

    [Fact]
    public void AGroupWithUnallocated_OffersAndPreselectsIt()
    {
        var adjustment = From(Row(null, [Trip], Group(Proposal(unallocated: Currency.Pln), Cushion, Unallocated)), Cushion)!;

        Offered(adjustment).ShouldBe([Cushion.Id.ToString(), "unallocated:PLN"]);
        adjustment.PreselectedKey.ShouldBe("unallocated:PLN");
    }

    [Fact]
    public void TheRest_OffersItsOwnBucketsAndUnallocated_WhileThatIsInNoGroup()
    {
        var free = From(Row(Proposal(AdjustmentDirection.Increase), [Trip], Group(null, Cushion, Car)))!;
        var grouped = From(Row(Proposal(AdjustmentDirection.Increase), [Trip], Group(null, Cushion, Unallocated)))!;

        Offered(free).ShouldBe([Trip.Id.ToString(), "unallocated:PLN"]);
        Offered(grouped).ShouldBe([Trip.Id.ToString()]);
        grouped.HintKey.ShouldBe("Reconcile.ChooseBucket.Increase");
    }

    [Fact]
    public void TheFormSaysWhichGroupItSettles_ByItsBuckets()
    {
        var row = Row(null, [Trip], Group(Proposal(), Cushion, Unallocated, Old));

        From(row, Cushion)!.PartName(L).ShouldBe("Cushion, Unallocated (PLN), Old");
    }

    [Fact]
    public void ABucketTheListDoesNotHave_IsStillCounted_InTheGroupsName()
    {
        var row = Row(null, [Trip], Group(Proposal(), Cushion, Bucket("Later", Currency.Pln)));

        From(row, Cushion)!.PartName(L).ShouldBe("Cushion, Unknown bucket");
    }

    [Fact]
    public void TheRestBesideGroups_IsNamedNotLinked_AndACurrencyWithoutGroupsNamesNoPart()
    {
        From(Row(Proposal(), [Trip], Group(null, Cushion)))!.PartName(L).ShouldBe("Not linked");
        From(Row(Proposal(), [Cushion, Car, Trip]))!.PartName(L).ShouldBeNull();
    }

    [Fact]
    public void TheRestOffersAnUnallocated_ThatDoesNotExistYet()
    {
        var adjustment = ReconcileAdjustment.From(
            new ReconcileRequest(Day, Currency.Pln),
            [Row(Proposal(AdjustmentDirection.Increase, unallocated: Currency.Pln), [Trip], Group(null, Cushion))],
            [Cushion, Trip])!;

        adjustment.Offers("unallocated:PLN").ShouldBeTrue();
        adjustment.PreselectedKey.ShouldBe("unallocated:PLN");
        adjustment.NoBucketKey.ShouldBeNull();
    }

    [Fact]
    public void ABucketTheApiNames_ThatIsNotOffered_IsNotPreselected()
    {
        var adjustment = From(Row(null, [], Group(Proposal(bucketId: Old.Id), Cushion, Old)), Cushion)!;

        adjustment.PreselectedKey.ShouldBeNull();
        adjustment.HintKey.ShouldBe("Reconcile.ChooseBucket");
        Form(adjustment).TargetKey.ShouldBeNull();
    }

    [Theory]
    [InlineData(AdjustmentDirection.Increase)]
    [InlineData(AdjustmentDirection.Decrease)]
    public void WhenEveryBucketIsLinked_TheOwnerIsToldToLinkTheAccount(AdjustmentDirection direction)
    {
        var adjustment = From(Row(Proposal(direction), [], Group(null, Cushion, Car, Trip, Unallocated)))!;

        Offered(adjustment).ShouldBeEmpty();
        adjustment.NoBucketKey.ShouldBe("Reconcile.Adjust.NoBucket.Linked");
    }

    [Theory]
    [InlineData(AdjustmentDirection.Increase, "Reconcile.Adjust.NoBucket.Archived")]
    [InlineData(AdjustmentDirection.Decrease, "Reconcile.Adjust.NoBucket.ArchivedDecrease")]
    public void AGroupOfOnlyArchivedBuckets_SaysWhatCanBeDone(AdjustmentDirection direction, string key)
    {
        var adjustment = From(Row(null, [], Group(Proposal(direction), Old)), Old)!;

        Offered(adjustment).ShouldBeEmpty();
        adjustment.NoBucketKey.ShouldBe(key);
        L[key].ResourceNotFound.ShouldBeFalse();
    }
}
