using System.Globalization;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Entries;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Entries;

/// <summary>
/// "Raise the limit to X?" (plan 1b step 15, B12, B21): X is the bucket's <c>NetContributed</c> plus the deposit, both from the Api, and
/// is offered only when a limit is in force and X is above it; otherwise the refusal stands alone.
/// </summary>
public class LimitRaiseOfferTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    [Fact]
    public void TheOffer_IsWhatTheBucketHoldsPlusTheDeposit_AboveTheCurrentLimit()
    {
        var summary = Summary(Holiday, netContributed: 4950m, limit: 5000m);

        var offer = LimitRaiseOffer.For(Deposit(Holiday, "100"), summary);

        offer.ShouldNotBeNull();
        offer.RaiseTo.ShouldBe(Money.From(5050m, Currency.Pln));
        offer.Limit.ShouldBe(Money.From(5000m, Currency.Pln));
    }

    [Fact]
    public void NoOffer_WhenTheSumIsAtTheLimit_OrBelowIt()
    {
        LimitRaiseOffer.For(Deposit(Holiday, "100"), Summary(Holiday, 4900m, 5000m)).ShouldBeNull();

        // A backdated deposit: today's figure can be lower than on the deposit's date, and a "raise" would lower the limit.
        LimitRaiseOffer.For(Deposit(Holiday, "100"), Summary(Holiday, 3000m, 5000m)).ShouldBeNull();
    }

    [Fact]
    public void TheOffer_IsMadeForOneCentAboveTheLimit()
    {
        var offer = LimitRaiseOffer.For(Deposit(Holiday, "0.01"), Summary(Holiday, 5000m, 5000m));

        offer!.RaiseTo.ShouldBe(Money.From(5000.01m, Currency.Pln));
    }

    [Fact]
    public void NoOffer_WithoutALimitInForce()
    {
        LimitRaiseOffer.For(Deposit(Holiday, "100"), Summary(Holiday, 4950m, null)).ShouldBeNull();
    }

    [Fact]
    public void NoOffer_WithoutTheBucketsFigures_OrForAnotherBucketsFigures()
    {
        var draft = Deposit(Holiday, "100");

        LimitRaiseOffer.For(draft, null).ShouldBeNull();
        LimitRaiseOffer.For(draft, Summary(Car, 4950m, 5000m)).ShouldBeNull();
    }

    [Fact]
    public void NoOffer_ForUnallocated_OrForAnotherKindOfEntry()
    {
        var unallocated = EntryFormModel.Create(EntryKind.Deposit, [Holiday], Currency.Pln, Today, English);
        unallocated.TargetKey = "unallocated:PLN";
        unallocated.AmountText = "100";
        LimitRaiseOffer.For(unallocated.ToDraft()!, Summary(Holiday, 4950m, 5000m)).ShouldBeNull();

        var spend = EntryFormModel.Create(EntryKind.Spend, [Holiday], Currency.Pln, Today, English);
        spend.TargetKey = Holiday.Id.ToString();
        spend.AmountText = "100";
        LimitRaiseOffer.For(spend.ToDraft()!, Summary(Holiday, 4950m, 5000m)).ShouldBeNull();
    }

    private static EntryDraft Deposit(BucketDto bucket, string amount)
    {
        var form = EntryFormModel.Create(EntryKind.Deposit, [bucket], Currency.Pln, Today, English);
        form.TargetKey = bucket.Id.ToString();
        form.AmountText = amount;
        return form.ToDraft()!;
    }

    private static BucketSummaryDto Summary(BucketDto bucket, decimal netContributed, decimal? limit) =>
        new(bucket.Id, bucket.Name, bucket.Currency, bucket.Kind, null, bucket.SystemRole,
            Money.From(netContributed, bucket.Currency), Money.From(netContributed, bucket.Currency), Money.Zero(bucket.Currency), 0,
            limit is { } value ? Money.From(value, bucket.Currency) : null, limit is { } cap && netContributed >= cap)
        {
            DueByPlans = Money.Zero(bucket.Currency),
            Shortfall = Money.Zero(bucket.Currency),
        };
}
