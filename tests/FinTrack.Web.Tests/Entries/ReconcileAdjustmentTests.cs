using System.Globalization;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Contracts.V1.Reconciliation;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Entries;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Entries;

/// <summary>
/// "Resolve with an adjustment" (plan 2 step 5): the address holds only a day and a currency, the proposal is the Api's answer, and the form
/// fixes its amount, direction and date, limits the buckets to the savings buckets of the currency, and starts with the note.
/// </summary>
public class ReconcileAdjustmentTests
{
    private static readonly DateOnly Day = new(2026, 11, 20);

    private static readonly BucketDto Cushion = Bucket("Cushion", Currency.Pln);
    private static readonly BucketDto Car = Bucket("Car", Currency.Pln);
    private static readonly BucketDto Holiday = Bucket("Holiday", Currency.Eur);
    private static readonly BucketDto Stocks = Bucket("Stocks", Currency.Pln) with { Kind = BucketKind.Investment, Profile = InvestmentProfile.RealValueAssets };
    private static readonly BucketDto Old = Bucket("Old", Currency.Pln) with { Status = BucketStatus.Archived };
    private static readonly BucketDto UnallocatedPln = Bucket(null, Currency.Pln) with { SystemRole = BucketSystemRole.Unallocated };

    private static readonly IReadOnlyList<BucketDto> Buckets = [Cushion, Car, Holiday, Stocks, Old, UnallocatedPln];

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    private static ReconciliationDto Row(ProposedAdjustmentDto? proposal, Currency? currency = null) =>
        new(currency ?? Currency.Pln, Pln(900m), [], proposal is null ? null : Pln(100m), null, false, proposal)
        {
            Unbudgeted = Money.Zero(currency ?? Currency.Pln),
            Rest = new([Cushion.Id, Car.Id, Old.Id, UnallocatedPln.Id], [], Pln(900m), proposal is null ? null : Pln(100m), null),
        };

    private static ReconcileAdjustment Proposal(decimal amount = 120.50m, AdjustmentDirection direction = AdjustmentDirection.Increase, Currency? unallocated = null) =>
        ReconcileAdjustment.From(new ReconcileRequest(Day, Currency.Pln), [Row(new ProposedAdjustmentDto(unallocated, Pln(amount), direction))], Buckets)!;

    private static EntryFormModel Form(ReconcileAdjustment adjustment, CultureInfo? culture = null)
    {
        var form = EntryFormModel.Create(EntryKind.Deposit, Buckets, Currency.Pln, Today, culture ?? English);
        form.ApplyReconciliation(adjustment, adjustment.NoteText(L, culture ?? English));
        return form;
    }

    [Fact]
    public void TheAddress_IsReadOnlyForAnAdjustmentWithAValidDayAndCurrency()
    {
        var request = ReconcileRequest.FromQuery("adjust", "2026-11-20", "PLN", Today, null)!;

        request.AsOf.ShouldBe(Day);
        request.Currency.ShouldBe(Currency.Pln);
        ReconcileRequest.FromQuery("Adjust", "2026-11-29", "EUR", Today, null).ShouldNotBeNull();
    }

    [Theory]
    [InlineData("deposit", "2026-11-20", "PLN")]
    [InlineData(null, "2026-11-20", "PLN")]
    [InlineData("adjust", null, "PLN")]
    [InlineData("adjust", "20.11.2026", "PLN")]
    [InlineData("adjust", "2026-11-30", "PLN")]
    [InlineData("adjust", "2026-11-20", null)]
    [InlineData("adjust", "2026-11-20", "XXX")]
    [InlineData("adjust", "2026-11-20", "")]
    public void AnAddressThatIsNotAReconciliation_GivesTheOrdinaryForm(string? kind, string? reconcile, string? currency) =>
        ReconcileRequest.FromQuery(kind, reconcile, currency, Today, null).ShouldBeNull();

    [Fact]
    public void TheProposal_IsTheApisRowOfTheCurrency()
    {
        var eur = new ProposedAdjustmentDto(null, Money.From(7m, Currency.Eur), AdjustmentDirection.Decrease);
        var rows = new[] { Row(new ProposedAdjustmentDto(Currency.Pln, Pln(120.50m), AdjustmentDirection.Increase)), Row(eur, Currency.Eur) };

        var pln = ReconcileAdjustment.From(new ReconcileRequest(Day, Currency.Pln), rows, Buckets)!;
        var euros = ReconcileAdjustment.From(new ReconcileRequest(Day, Currency.Eur), rows, Buckets)!;

        (pln.Amount, pln.Direction, pln.Currency, pln.AsOf).ShouldBe((Pln(120.50m), AdjustmentDirection.Increase, Currency.Pln, Day));
        (euros.Amount, euros.Direction, euros.PreselectedKey).ShouldBe((Money.From(7m, Currency.Eur), AdjustmentDirection.Decrease, null));
    }

    [Fact]
    public void WithoutAProposalAnyMore_ThereIsNoAdjustment_AndTheBackLinkNamesTheDay()
    {
        var request = new ReconcileRequest(Day, Currency.Pln);

        ReconcileAdjustment.From(request, [Row(null)], Buckets).ShouldBeNull();
        ReconcileAdjustment.From(request, [], Buckets).ShouldBeNull();
        ReconcileAdjustment.From(request, [Row(new ProposedAdjustmentDto(null, Money.From(7m, Currency.Eur), AdjustmentDirection.Decrease), Currency.Eur)], Buckets).ShouldBeNull();
        Proposal().BackHref.ShouldBe("reconcile?asOf=2026-11-20");
    }

    [Fact]
    public void TheNoteStartsAsReconciliationOnTheDay_InTheOwnersLocale()
    {
        Proposal().NoteText(L, English).ShouldBe("Reconciliation on 11/20/2026");
        Proposal().NoteText(L, Polish).ShouldBe("Reconciliation on 20.11.2026");
        Form(Proposal()).Note.ShouldBe("Reconciliation on 11/20/2026");
    }

    [Fact]
    public void TheAmountDirectionAndDate_AreFixed_WhateverIsAssignedToTheForm()
    {
        var form = Form(Proposal(120.50m, AdjustmentDirection.Decrease, Currency.Pln));
        form.AmountText = "1";
        form.Direction = AdjustmentDirection.Increase;
        form.OccurredOn = Today;
        form.Kind = EntryKind.Spend;

        var draft = form.ToDraft()!;

        form.Kind.ShouldBe(EntryKind.Adjust);
        draft.Kind.ShouldBe(EntryKind.Adjust);
        draft.Amount.ShouldBe(Pln(120.50m));
        draft.Direction.ShouldBe(AdjustmentDirection.Decrease);
        draft.OccurredOn.ShouldBe(Day);
    }

    [Fact]
    public void TheBucketsOffered_AreTheActiveSavingsBucketsOfTheCurrencyAndItsUnallocated()
    {
        var form = Form(Proposal());

        form.Targets.Select(target => target.Key).ShouldBe([Cushion.Id.ToString(), Car.Id.ToString(), "unallocated:PLN"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACurrencyThatOnlyAccountsHold_CanStillBeSettledInItsUnallocated(bool named)
    {
        var sek = Money.From(40m, Currency.Sek);
        var row = new ReconciliationDto(Currency.Sek, sek, [], sek, null, false,
            new ProposedAdjustmentDto(named ? Currency.Sek : null, sek, AdjustmentDirection.Increase))
        {
            Unbudgeted = Money.Zero(Currency.Sek),
            Rest = new([], [], sek, sek, null),
        };
        var form = Form(ReconcileAdjustment.From(new ReconcileRequest(Day, Currency.Sek), [row], Buckets)!);

        form.Targets.Select(target => target.Key).ShouldBe(["unallocated:SEK"]);
        if (!named)
        {
            form.TargetKey = "unallocated:SEK";
        }

        var body = form.ToDraft().ShouldNotBeNull().ToRequest().Body.ShouldBeOfType<AddAdjustmentRequest>();
        body.Unallocated.ShouldBe(Currency.Sek);
        body.Amount.ShouldBe(sek);
    }

    [Fact]
    public void TheOrdinaryForm_IsUnchanged()
    {
        var form = EntryFormModel.Create(EntryKind.Adjust, Buckets, Currency.Pln, Today, English);

        form.Reconciliation.ShouldBeNull();
        form.Targets.Select(target => target.Key).ShouldContain(Holiday.Id.ToString());
        form.Targets.Select(target => target.Key).ShouldContain(Stocks.Id.ToString());
        form.OccurredOn.ShouldBe(Today);
        form.Direction.ShouldBe(AdjustmentDirection.Increase);

        form.Kind = EntryKind.Deposit;
        form.Kind.ShouldBe(EntryKind.Deposit);
        form.OccurredOn = Day;
        form.Direction = AdjustmentDirection.Decrease;
        form.OccurredOn.ShouldBe(Day);
        form.Direction.ShouldBe(AdjustmentDirection.Decrease);
    }

    [Fact]
    public void UnallocatedIsPreselected_WhenTheApiNamesIt()
    {
        var adjustment = Proposal(unallocated: Currency.Pln);
        var form = Form(adjustment);

        form.TargetKey.ShouldBe("unallocated:PLN");
        adjustment.HintKey.ShouldBeNull();
        var request = form.ToDraft()!.ToRequest();
        request.Path.ShouldBe("v1/journal/adjustments");
        var body = request.Body.ShouldBeOfType<AddAdjustmentRequest>();
        body.Amount.ShouldBe(Pln(120.50m));
        body.Direction.ShouldBe(AdjustmentDirection.Increase);
        body.OccurredOn.ShouldBe(Day);
        body.Note.ShouldBe("Reconciliation on 11/20/2026");
        body.BucketId.ShouldBeNull();
        body.Unallocated.ShouldBe(Currency.Pln);
    }

    [Fact]
    public void WithoutAPreselection_NoBucketIsChosen_TheHintAsksForOne_AndTheFormWaitsForIt()
    {
        var adjustment = Proposal(80m, AdjustmentDirection.Decrease);
        var form = Form(adjustment);

        form.TargetKey.ShouldBeNull();
        adjustment.HintKey.ShouldBe("Reconcile.ChooseBucket");
        form.ToDraft().ShouldBeNull();
        form.Validate()[EntryField.Target].Code.ShouldBe("input.target_required");

        form.TargetKey = Cushion.Id.ToString();
        var body = form.ToDraft()!.ToRequest().Body.ShouldBeOfType<AddAdjustmentRequest>();
        body.BucketId.ShouldBe(Cushion.Id);
        body.Direction.ShouldBe(AdjustmentDirection.Decrease);
        body.Amount.ShouldBe(Pln(80m));
    }

    [Fact]
    public void TheNoteIsRequired_AndTheOwnerMayChangeIt()
    {
        var form = Form(Proposal(unallocated: Currency.Pln));

        form.Note = "Bank fees found";
        form.ToDraft()!.Note.ShouldBe("Bank fees found");

        form.Note = "";
        form.ToDraft().ShouldBeNull();
        form.Validate()[EntryField.Note].Code.ShouldBe("input.reason_required");
    }
}
