using FinTrack.Budget.Contracts.V1.Accounts;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Contracts.V1.Loans;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Journal;
using FinTrack.Web.Loans;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Journal;

/// <summary>
/// The Journal rows of plan, limit and repayment-plan entries (plan 1b step 16): the line that carries their values, the "No money
/// moved" mark, the reversal dialog's title without an amount, the plan link of a contribution, the kind switch, and the URL filters.
/// </summary>
public sealed class JournalDefinitionRowTests
{
    private static readonly DateTimeOffset Recorded = new(2026, 11, 15, 9, 30, 0, TimeSpan.Zero);
    private static readonly DateOnly Date = new(2026, 11, 15);

    private static readonly Dictionary<Guid, BucketDto> Buckets = new()
    {
        [Holiday.Id] = Holiday,
        [Car.Id] = Car,
    };

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    private static JournalEntryDto Entry(JournalEntryType type, Guid? bucket = null, Money? amount = null) =>
        new(Guid.CreateVersion7(), type, Date, Recorded, null, [], null, "Manual", null,
            bucket ?? Holiday.Id, amount, null, null, null, null, null, null, null, null);

    private static JournalRow JRow(JournalEntryDto entry, params JournalEntryDto[] others) =>
        new(entry, Buckets, new[] { entry }.Concat(others).DistinctBy(item => item.Id).ToDictionary(item => item.Id), new Dictionary<Guid, AccountDto>());

    private static JournalEntryDto Created(YearMonth? to) =>
        Entry(JournalEntryType.PlanCreated, amount: Pln(500m)) with { PlanId = Guid.CreateVersion7(), FromMonth = M(2026, 11), ToMonth = to };

    private static JournalEntryDto AmountChanged() =>
        Entry(JournalEntryType.PlanAmountChanged, amount: Pln(600m)) with { PlanId = Guid.CreateVersion7(), FromMonth = M(2026, 12) };

    private static JournalEntryDto EndChanged(YearMonth? to) =>
        Entry(JournalEntryType.PlanEndChanged) with { PlanId = Guid.CreateVersion7(), ToMonth = to };

    private static JournalEntryDto Paused(JournalEntryType type, YearMonth? to, PauseMode mode) =>
        Entry(type) with { PlanId = Guid.CreateVersion7(), PauseId = Guid.CreateVersion7(), FromMonth = M(2026, 12), ToMonth = to, PauseMode = mode };

    private static JournalEntryDto Waived() =>
        Entry(JournalEntryType.ShortfallWaived, amount: Pln(200m)) with { PlanId = Guid.CreateVersion7() };

    private static JournalEntryDto Limit(decimal? limit) =>
        Entry(JournalEntryType.LimitChanged) with { Limit = limit is null ? null : Pln(limit.Value) };

    private static JournalEntryDto RepaymentPlan() =>
        Entry(JournalEntryType.RepaymentPlanChanged, amount: Pln(150m)) with { LoanId = Guid.CreateVersion7(), FromMonth = M(2026, 12) };

    public static TheoryData<JournalEntryType> EntryTypes => [.. Enum.GetValues<JournalEntryType>()];

    [Theory]
    [MemberData(nameof(EntryTypes))]
    public void OnlyThePlanLimitAndRepaymentPlanEntries_AreDefinitions(JournalEntryType type)
    {
        var expected = type is JournalEntryType.PlanCreated or JournalEntryType.PlanAmountChanged or JournalEntryType.PlanEndChanged
            or JournalEntryType.PlanPaused or JournalEntryType.PlanPauseChanged or JournalEntryType.ShortfallWaived
            or JournalEntryType.LimitChanged or JournalEntryType.RepaymentPlanChanged;

        JRow(Entry(type)).IsDefinition.ShouldBe(expected);
    }

    public static TheoryData<JournalEntryDto, string> Lines => new()
    {
        { Created(M(2027, 3)), "Holiday: PLN\u00A0500.00 a month, November 2026 to March 2027" },
        { Created(null), "Holiday: PLN\u00A0500.00 a month, from November 2026, no end" },
        { AmountChanged(), "Holiday: PLN\u00A0600.00 a month from December 2026" },
        { EndChanged(M(2027, 3)), "Holiday: last month March 2027" },
        { EndChanged(null), "Holiday: no end" },
        { Paused(JournalEntryType.PlanPaused, M(2027, 1), PauseMode.Shift), "Holiday: Paused December 2026 to January 2027, the end moves later" },
        { Paused(JournalEntryType.PlanPauseChanged, null, PauseMode.Skip), "Holiday: Paused from December 2026, until changed, the end stays" },
        { Paused(JournalEntryType.PlanPaused, M(2026, 12), PauseMode.Skip), "Holiday: Paused in December 2026, the end stays" },
        { Waived(), "Holiday: PLN\u00A0200.00 of the shortfall written off" },
        { Limit(5000m), "Holiday: limit PLN\u00A05,000.00" },
        { Limit(null), "Holiday: no limit" },
        { RepaymentPlan(), "Loan from Holiday: PLN\u00A0150.00 a month from December 2026" },
    };

    [Theory]
    [MemberData(nameof(Lines))]
    public void ADefinitionLine_CarriesItsValues_ThroughOneTemplate(JournalEntryDto entry, string line)
    {
        var row = JRow(entry);

        row.Describe(L, English).ShouldBe(line);
        row.SignedAmount.ShouldBeNull();
        row.MovedAmount.ShouldBeNull();
        row.FromAmount.ShouldBeNull();
        row.ToAmount.ShouldBeNull();
    }

    [Fact]
    public void ADefinitionWithoutItsValues_StillReads_AsItsBucket()
    {
        JRow(Entry(JournalEntryType.PlanCreated)).Describe(L, English).ShouldBe("Holiday");
        JRow(Entry(JournalEntryType.PlanPaused)).Describe(L, English).ShouldBe("Holiday");
        JRow(Entry(JournalEntryType.ShortfallWaived)).Describe(L, English).ShouldBe("Holiday");
        JRow(Entry(JournalEntryType.RepaymentPlanChanged)).Describe(L, English).ShouldBe("Holiday");
    }

    [Fact]
    public void AReversedDefinition_HasItsLineStruckThrough_AndAnAmountedEntryDoesNot()
    {
        var reversed = JRow(EndChanged(null) with { ReversedBy = Guid.CreateVersion7() });

        reversed.IsReversed.ShouldBeTrue();
        reversed.IsLineStruck.ShouldBeTrue();
        JRow(EndChanged(null)).IsLineStruck.ShouldBeFalse();
        JRow(Entry(JournalEntryType.Deposit, amount: Pln(5m)) with { ReversedBy = Guid.CreateVersion7() }).IsLineStruck.ShouldBeFalse();
    }

    [Theory]
    [InlineData(JournalEntryType.PlanCreated, "the plan")]
    [InlineData(JournalEntryType.PlanEndChanged, "the plan end change")]
    [InlineData(JournalEntryType.PlanPaused, "the plan pause")]
    [InlineData(JournalEntryType.PlanPauseChanged, "the pause change")]
    [InlineData(JournalEntryType.LimitChanged, "the limit change")]
    [InlineData(JournalEntryType.ShortfallWaived, "the write-off")]
    public void TheReversalTitleOfADefinition_NamesTheTypeTheDateAndTheLine_WithoutAnAmount(JournalEntryType type, string article)
    {
        var entry = type switch
        {
            JournalEntryType.PlanCreated => Created(null),
            JournalEntryType.PlanEndChanged => EndChanged(M(2027, 3)),
            JournalEntryType.PlanPaused or JournalEntryType.PlanPauseChanged => Paused(type, null, PauseMode.Skip),
            JournalEntryType.LimitChanged => Limit(null),
            _ => Waived(),
        };
        var row = JRow(entry);

        row.ReversalTitle(L, English).ShouldBe($"Reverse {article} of 11/15/2026: {row.Describe(L, English)}?");
    }

    [Fact]
    public void TheReversalTitleOfALimitRemoval_DoesNotNeedAnAmount() =>
        JRow(Limit(null)).ReversalTitle(L, English).ShouldBe("Reverse the limit change of 11/15/2026: Holiday: no limit?");

    [Fact]
    public void ADefinitionsReversalDialog_SaysNoMoneyMoves_AndAnAmountedEntrysDoesNot()
    {
        var definition = JRow(Limit(100m));
        var spend = JRow(Entry(JournalEntryType.Spend, amount: Pln(1m)));

        definition.NewReversalForm(Date).TextKey.ShouldBe("Journal.ReverseDefinitionText");
        spend.NewReversalForm(Date).TextKey.ShouldBe("Journal.ReverseText");
        L[definition.NewReversalForm(Date).TextKey].Value.ShouldContain("No money moves");
        definition.NewReversalForm(Date).IsDefinition.ShouldBeTrue();
        spend.NewReversalForm(Date).IsDefinition.ShouldBeFalse();
        definition.NewReversalForm(Date).ToRequest().ReversedEntryId.ShouldBe(definition.Entry.Id);
    }

    [Theory]
    [MemberData(nameof(EntryTypes))]
    public void EveryTypesReversalLine_NamesWhatItCancels(JournalEntryType type)
    {
        if (type == JournalEntryType.Reversal)
        {
            return;
        }

        var cancelled = Entry(type, amount: Pln(5m)) with { OccurredOn = new DateOnly(2026, 11, 10) };
        var reversal = Entry(JournalEntryType.Reversal, bucket: null) with { BucketId = null, ReversedEntryId = cancelled.Id };

        var line = JRow(reversal, cancelled with { ReversedBy = reversal.Id }).Describe(L, English);

        line.ShouldStartWith("Cancels " + L["Journal.TheType." + type].Value + " of 11/10/2026 ");
        line.ShouldNotContain("Journal.");
    }

    [Fact]
    public void ARepaymentPlanChangeReversal_NamesTheLender()
    {
        var change = RepaymentPlan() with { OccurredOn = new DateOnly(2026, 11, 10) };
        var reversal = Entry(JournalEntryType.Reversal) with { BucketId = null, ReversedEntryId = change.Id };

        JRow(reversal, change).Describe(L, English).ShouldBe("Cancels the repayment plan change of 11/10/2026 for the loan from Holiday");
    }

    [Fact]
    public void ADepositOrTransferTowardsAPlan_LinksToThePlan_OtherEntriesDoNot()
    {
        var plan = Guid.CreateVersion7();

        JRow(Entry(JournalEntryType.Deposit, amount: Pln(5m)) with { PlanId = plan }).PlanHref.ShouldBe($"plans/{plan:D}");
        JRow(Entry(JournalEntryType.Transfer) with { PlanId = plan, FromAmount = Pln(5m), ToAmount = Pln(5m) }).PlanHref.ShouldBe($"plans/{plan:D}");
        JRow(Entry(JournalEntryType.Deposit, amount: Pln(5m))).PlanHref.ShouldBeNull();
        JRow(Created(null)).PlanHref.ShouldBeNull();
    }

    [Fact]
    public void TheKindSwitch_HidesDefinitionRows_AndKeepsTheOrder()
    {
        var deposit = JRow(Entry(JournalEntryType.Deposit, amount: Pln(5m)));
        var limit = JRow(Limit(10m));
        var spend = JRow(Entry(JournalEntryType.Spend, amount: Pln(1m)));
        IReadOnlyList<JournalRow> rows = [deposit, limit, spend];

        JournalRow.Visible(rows, showDefinitions: true).ShouldBe([deposit, limit, spend]);
        JournalRow.Visible(rows, showDefinitions: false).ShouldBe([deposit, spend]);
    }

    [Fact]
    public void WhenEveryLoadedRowIsHidden_TheListIsHiddenCompletely_NotEmpty()
    {
        IReadOnlyList<JournalRow> onlyDefinitions = [JRow(Limit(10m)), JRow(Created(null))];

        JournalRow.AllHidden(onlyDefinitions, showDefinitions: false).ShouldBeTrue();
        JournalRow.AllHidden(onlyDefinitions, showDefinitions: true).ShouldBeFalse();
        JournalRow.AllHidden([], showDefinitions: false).ShouldBeFalse();
        JournalRow.AllHidden([.. onlyDefinitions, JRow(Entry(JournalEntryType.Deposit, amount: Pln(5m)))], showDefinitions: false).ShouldBeFalse();
    }

    [Fact]
    public void TheKindSwitch_AlsoHidesAReversalOfALoadedDefinition_ButNotOfAnEntryThatIsNotLoadedOrNotADefinition()
    {
        var limit = Limit(10m);
        var deposit = Entry(JournalEntryType.Deposit, amount: Pln(5m));
        var ofLimit = Entry(JournalEntryType.Reversal) with { BucketId = null, ReversedEntryId = limit.Id };
        var ofDeposit = Entry(JournalEntryType.Reversal) with { BucketId = null, ReversedEntryId = deposit.Id };
        var ofUnknown = Entry(JournalEntryType.Reversal) with { BucketId = null, ReversedEntryId = Guid.CreateVersion7() };
        var all = new[] { limit, deposit, ofLimit, ofDeposit, ofUnknown };
        var rows = all.Select(entry => JRow(entry, all)).ToList();

        rows[2].CancelsLoadedNoMoneyEntry.ShouldBeTrue();
        JournalRow.Visible(rows, showDefinitions: false).ShouldBe([rows[1], rows[3], rows[4]]);
        JournalRow.Visible(rows, showDefinitions: true).Count.ShouldBe(5);
    }

    [Fact]
    public void WhenOnlyDefinitionsAndTheirReversalsAreLoaded_EverythingIsHidden()
    {
        var limit = Limit(10m);
        var ofLimit = Entry(JournalEntryType.Reversal) with { BucketId = null, ReversedEntryId = limit.Id };
        var rows = new[] { limit, ofLimit }.Select(entry => JRow(entry, limit, ofLimit)).ToList();

        JournalRow.AllHidden(rows, showDefinitions: false).ShouldBeTrue();
        JournalRow.AllHidden(rows, showDefinitions: true).ShouldBeFalse();
    }

    [Fact]
    public void DefinitionEntries_CanBeReversed_UnlessTheirBucketIsArchived()
    {
        var archived = Bucket("Old", Currency.Pln) with { Status = BucketStatus.Archived };
        var row = new JournalRow(Limit(10m) with { BucketId = archived.Id }, new Dictionary<Guid, BucketDto> { [archived.Id] = archived }, new Dictionary<Guid, JournalEntryDto>(), new Dictionary<Guid, AccountDto>());

        JRow(Limit(10m)).CanReverse.ShouldBeTrue();
        row.CanReverse.ShouldBeFalse();
    }

    // The filter in the address and in the request.

    private static readonly Guid BucketId = Guid.Parse("0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b");
    private static readonly Guid PlanId = Guid.Parse("0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2c");
    private static readonly Guid LoanId = Guid.Parse("0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2d");

    [Fact]
    public void TheAddressFilter_IsReadFromTheQuery()
    {
        var filter = JournalFilter.FromQuery(BucketId.ToString("D"), PlanId.ToString("D"), LoanId.ToString("D"));

        filter.BucketId.ShouldBe(BucketId);
        filter.PlanId.ShouldBe(PlanId);
        filter.LoanId.ShouldBe(LoanId);
        filter.From.ShouldBeNull();
    }

    [Fact]
    public void AnAddressValueThatIsNotAnId_IsLeftOut()
    {
        var filter = JournalFilter.FromQuery(BucketId.ToString("D"), "", "not-an-id");

        filter.BucketId.ShouldBe(BucketId);
        filter.PlanId.ShouldBeNull();
        filter.LoanId.ShouldBeNull();
        JournalFilter.FromQuery(null, null, "").IsActive.ShouldBeFalse();
    }

    [Fact]
    public void ABucketTheOwnerDoesNotHave_IsDroppedFromTheFilter_OneTheyHaveStays()
    {
        var known = new Dictionary<Guid, BucketDto> { [BucketId] = Holiday with { Id = BucketId } };
        var filter = new JournalFilter(BucketId, Date, null, LoanId, PlanId);

        filter.KnownBucketOnly(known).ShouldBe(filter);
        filter.KnownBucketOnly(new Dictionary<Guid, BucketDto>()).ShouldBe(filter with { BucketId = null });
    }

    [Fact]
    public void TheLoanChip_NamesARealLoan_AsTheLoansScreenDoes()
    {
        var loan = new LoanDto(LoanId, Holiday.Id, null, Pln(800m), new DateOnly(2026, 8, 20), Pln(0m), Pln(800m), LoanStatus.Open, null, null);

        JournalFilterChips.LoanChip(new LoanRow(loan, Buckets), L, English).ShouldBe("Loan: Holiday \u2192 Outside the app: PLN\u00A0800.00, 8/20/2026");
    }

    [Theory]
    [InlineData(JournalEntryType.PlanAmountChanged, "the plan amount change", "Holiday: PLN\u00A0600.00 a month from December 2026")]
    [InlineData(JournalEntryType.RepaymentPlanChanged, "the repayment plan change", "Loan from Holiday: PLN\u00A0150.00 a month from December 2026")]
    public void TheReversalTitleOfAnAmountedDefinition_NamesItsLine_NotAMovedAmount(JournalEntryType type, string article, string line)
    {
        var entry = type == JournalEntryType.PlanAmountChanged ? AmountChanged() : RepaymentPlan();

        JRow(entry).ReversalTitle(L, English).ShouldBe($"Reverse {article} of 11/15/2026: {line}?");
    }

    [Fact]
    public void ThePlanLink_NamesTheEntryItBelongsTo()
    {
        var deposit = Entry(JournalEntryType.Deposit, amount: Pln(5m)) with { PlanId = PlanId };

        JRow(deposit).PlanLinkLabel(L, English).ShouldBe("Open the plan this entry counts towards: 11/15/2026, Holiday");
    }

    [Fact]
    public void ThePlanAndTheLoan_MakeTheFilterActive()
    {
        (JournalFilter.None with { PlanId = PlanId }).IsActive.ShouldBeTrue();
        (JournalFilter.None with { LoanId = LoanId }).IsActive.ShouldBeTrue();
    }

    [Fact]
    public void TheAddressOfAFilter_HoldsItsThreeIds_AndNothingWithoutThem()
    {
        JournalFilter.None.Href.ShouldBe("journal");
        (JournalFilter.None with { From = Date }).Href.ShouldBe("journal");
        new JournalFilter(BucketId, null, null, LoanId, PlanId).Href
            .ShouldBe($"journal?bucketId={BucketId:D}&planId={PlanId:D}&loanId={LoanId:D}");
        (JournalFilter.None with { PlanId = PlanId }).Href.ShouldBe($"journal?planId={PlanId:D}");
    }

    [Fact]
    public void TwoFilters_AreTheSameInTheAddress_WhateverTheirPeriods()
    {
        var one = new JournalFilter(BucketId, Date, null, null, PlanId);

        one.HasSameLinksAs(one with { From = null, To = Date }).ShouldBeTrue();
        one.HasSameLinksAs(one with { PlanId = null }).ShouldBeFalse();
        one.HasSameLinksAs(one with { BucketId = null }).ShouldBeFalse();
        one.HasSameLinksAs(one with { LoanId = LoanId }).ShouldBeFalse();
    }

    [Fact]
    public void APageOfAPlan_AsksForThePlan_AlongsideTheOtherFilters()
    {
        JournalClient.PagePath(JournalFilter.None with { PlanId = PlanId }, null)
            .ShouldBe($"v1/journal?planId={PlanId:D}&limit=25");
        JournalClient.PagePath(new JournalFilter(BucketId, new DateOnly(2026, 1, 1), Date, LoanId, PlanId), "AQ")
            .ShouldBe($"v1/journal?bucketId={BucketId:D}&loanId={LoanId:D}&planId={PlanId:D}&from=2026-01-01&to=2026-11-15&limit=25&cursor=AQ");
    }

    [Fact]
    public void TheFilterChips_NameThePlanAndTheLoan_OrAGenericOneWhenTheyCouldNotBeRead()
    {
        var plan = Plan(Holiday, amount: 500m, validFrom: M(2026, 11));

        JournalFilterChips.PlanChip(Row(plan), L, English).ShouldBe("Plan: Holiday: PLN\u00A0500.00 a month from November 2026");
        JournalFilterChips.PlanChip(null, L, English).ShouldBe("Plan: Selected plan");
        JournalFilterChips.LoanChip(null, L, English).ShouldBe("Loan: Selected loan");
    }
}
