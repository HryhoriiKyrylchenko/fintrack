using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Entries;
using FinTrack.Web.Forms;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using static FinTrack.Web.Tests.Allocations.AllocationTestSupport;

namespace FinTrack.Web.Tests.Forms;

/// <summary>The messages after a save (plan 2c E20): what was saved, and how long the message stays.</summary>
public class SavedMessageTests
{
    private static readonly Dictionary<Guid, BucketDto> Names = AllBuckets.ToDictionary(bucket => bucket.Id);

    private static EntryDraft Draft(EntryKind kind, Action<EntryFormModel> fill)
    {
        var form = EntryFormModel.Create(kind, AllBuckets, Currency.Pln, Today, Polish, AllLoans, AllPlans);
        fill(form);
        return form.ToDraft().ShouldNotBeNull();
    }

    private static string Text(EntryDraft draft) => Plain(SavedMessage.Of(draft, Names, L, Polish));

    // The amounts are written with the Polish no-break spaces; the tests read them as plain spaces.
    private static string Plain(string text) => text.Replace('\u00A0', ' ').Replace('\u202F', ' ');

    [Theory]
    [InlineData(EntryKind.OpeningBalance, "Opening balance saved: 500,00 PLN in Car")]
    [InlineData(EntryKind.Deposit, "Deposit saved: 500,00 PLN to Car")]
    [InlineData(EntryKind.Spend, "Spend saved: 500,00 PLN from Car")]
    public void AnEntryOfOneBucket_NamesTheAmountAndTheBucket(EntryKind kind, string expected)
    {
        var draft = Draft(kind, form =>
        {
            form.TargetKey = Car.Id.ToString();
            form.AmountText = "500";
        });

        Text(draft).ShouldBe(expected);
    }

    [Fact]
    public void ADepositWithARaise_NamesTheNewLimit()
    {
        var draft = Draft(EntryKind.Deposit, form =>
        {
            form.TargetKey = Car.Id.ToString();
            form.AmountText = "500";
            form.AcceptRaise(Pln(2000m));
        });

        Text(draft).ShouldBe("Deposit saved: 500,00 PLN to Car. Limit raised to 2 000,00 PLN");
    }

    [Fact]
    public void ATransfer_NamesBothBuckets()
    {
        var draft = Draft(EntryKind.Transfer, form =>
        {
            form.FromKey = Car.Id.ToString();
            form.ToKey = Cushion.Id.ToString();
            form.AmountText = "500";
        });

        Text(draft).ShouldBe("Transfer saved: 500,00 PLN from Car to Cushion");
    }

    [Fact]
    public void Unallocated_IsNamedByItsCurrency()
    {
        var draft = Draft(EntryKind.Spend, form =>
        {
            form.TargetKey = "unallocated:PLN";
            form.AmountText = "1";
        });

        Text(draft).ShouldBe("Spend saved: 1,00 PLN from Unallocated (PLN)");
    }

    [Fact]
    public void ALoan_NamesTheLender()
    {
        var draft = Draft(EntryKind.Borrow, form =>
        {
            form.LenderKey = Cushion.Id.ToString();
            form.DestinationKey = EntryFormModel.OutsideKey;
            form.AmountText = "500";
        });

        Text(draft).ShouldBe("Loan saved: 500,00 PLN from Cushion");
    }

    [Fact]
    public void ARepayment_NamesTheLenderItGoesBackTo()
    {
        var draft = Draft(EntryKind.Repay, form =>
        {
            form.LoanKey = CarLoan.Id.ToString();
            form.SourceKey = EntryFormModel.OutsideKey;
            form.AmountText = "100";
        });

        Text(draft).ShouldBe($"Repayment saved: 100,00 PLN to {Names[CarLoan.LenderBucketId].Name}");
    }

    [Theory]
    [InlineData(AdjustmentDirection.Increase, "Adjustment saved: +500,00 PLN in Car")]
    [InlineData(AdjustmentDirection.Decrease, "Adjustment saved: \u2212500,00 PLN in Car")]
    public void AnAdjustment_HasItsSign(AdjustmentDirection direction, string expected)
    {
        var draft = Draft(EntryKind.Adjust, form =>
        {
            form.TargetKey = Car.Id.ToString();
            form.Direction = direction;
            form.AmountText = "500";
            form.Note = "Counted again";
        });

        Text(draft).ShouldBe(expected);
    }

    [Fact]
    public void YenHaveNoDecimals()
    {
        var draft = Draft(EntryKind.Deposit, form =>
        {
            form.TargetKey = Car.Id.ToString();
            form.AmountText = "1";
        }) with { Amount = Money.From(12345m, Currency.Jpy) };

        Text(draft).ShouldBe("Deposit saved: 12 345 JPY to Car");
    }

    [Fact]
    public void ANameWithQuotesOrMarkupOrBraces_IsTakenAsItIs()
    {
        const string Markup = "<b>\"Car\"</b> {0}";
        var draft = Draft(EntryKind.Spend, form =>
        {
            form.TargetKey = Car.Id.ToString();
            form.AmountText = "1";
        });

        Text(draft with { Target = draft.Target! with { Name = Markup } }).ShouldBe("Spend saved: 1,00 PLN from " + Markup);
    }

    [Theory]
    [InlineData(1, "Allocation saved: 500,00 PLN in 1 line")]
    [InlineData(3, "Allocation saved: 500,00 PLN in 3 lines")]
    public void AnAllocation_NamesTheAmountAndItsLines(int lines, string expected) =>
        Plain(SavedMessage.OfAllocation(Pln(500m), lines, L, Polish)).ShouldBe(expected);

    [Theory]
    [InlineData(1, "Balances saved: 1 account on 15.01.2026")]
    [InlineData(2, "Balances saved: 2 accounts on 15.01.2026")]
    public void Balances_NameTheAccountsAndTheDay(int accounts, string expected) =>
        SavedMessage.OfBalances(accounts, new DateOnly(2026, 1, 15), L, Polish).ShouldBe(expected);

    [Fact]
    public void WithoutAButton_TheMessageClosesAfterFiveSeconds()
    {
        var options = new SnackbarOptions(Severity.Success, new SnackbarConfiguration());

        SavedMessage.Configure(options, new Recorder(), null);

        options.VisibleStateDuration.ShouldBe(5_000);
        options.RequireInteraction.ShouldBe(false);
        options.DuplicatesBehavior.ShouldBe(SnackbarDuplicatesBehavior.Allow);
        options.Action.ShouldBeNull();
    }

    [Fact]
    public async Task WithAButton_TheMessageClosesAfterTenSeconds_AndTheButtonOpensItsPage()
    {
        var options = new SnackbarOptions(Severity.Success, new SnackbarConfiguration());
        var navigation = new Recorder();

        SavedMessage.Configure(options, navigation, new SavedButton("Reconcile", "reconcile?asOf=2027-01-02"));
        await options.OnClick!(null!);

        options.VisibleStateDuration.ShouldBe(10_000);
        options.RequireInteraction.ShouldBe(false);
        options.Action.ShouldBe("Reconcile");
        navigation.Visited.ShouldBe(["reconcile?asOf=2027-01-02"]);
    }

    private sealed class Recorder : NavigationManager
    {
        public Recorder() => Initialize("https://app.invalid/", "https://app.invalid/");

        public List<string> Visited { get; } = [];

        protected override void NavigateToCore(string uri, NavigationOptions options) => Visited.Add(uri);
    }
}
