using FinTrack.Budget.Application.Allocations;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;
using FluentResults;

namespace FinTrack.Budget.Application.Tests.Allocations;

/// <summary>
/// A <c>PreviewAllocation</c> line to all open loans of a lender (plan 2 C13, step 12): expanded by the outstanding principals, largest
/// first, with the cap at their total, the payment used up, a lender without open loans, each refusal and the duplicates; and the
/// expanded items confirmed through <c>AllocatePayment</c> as one repayment per loan in one group. Today is 15 January 2026 (Warsaw).
/// </summary>
public class LoansOfBucketPreviewTests
{
    private readonly ReadScenario scenario = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OnePayment_IsSharedByTheOutstandingPrincipals_LargestFirst_AsInRowSeven()
    {
        var (cushion, small, large) = LenderWithTwoLoans();

        var preview = (await Preview(new PreviewAllocation(Pln(1000m), [new(Pln(1000m), LoansOfBucketId: cushion.Id)]))).Value;

        var line = preview.Lines.ShouldHaveSingleItem();
        line.LoansOfBucketId.ShouldBe(cushion.Id);
        line.PlanId.ShouldBeNull();
        line.LoanId.ShouldBeNull();
        line.BucketId.ShouldBeNull();
        line.Unallocated.ShouldBeNull();
        (line.Requested, line.Proposed, line.CappedBy).ShouldBe((Pln(1000m), Pln(1000m), (AllocationCap?)null));
        line.Loans.ShouldBe([new AllocationPreviewLoanDto(large.Id, Pln(750m)), new AllocationPreviewLoanDto(small.Id, Pln(250m))]);
        preview.Remainder.ShouldBe(Pln(0m));
    }

    [Fact]
    public async Task AtEqualOutstanding_TheLoansAreInTheOrderTheyWereBorrowed_AndTheExtraMinorUnitGoesToTheFirst()
    {
        var cushion = scenario.Savings("Cushion");
        scenario.Deposit(cushion, 1000m, daysAgo: 50);
        var first = scenario.Borrow(cushion, 100m, daysAgo: 40);
        var second = scenario.Borrow(cushion, 100m, daysAgo: 30);

        var preview = (await Preview(new PreviewAllocation(Pln(0.01m), [new(Pln(0.01m), LoansOfBucketId: cushion.Id)]))).Value;

        preview.Lines.ShouldHaveSingleItem().Loans.ShouldBe([new AllocationPreviewLoanDto(first.Id, Pln(0.01m)), new AllocationPreviewLoanDto(second.Id, Pln(0m))]);
    }

    [Fact]
    public async Task ARepaidLoan_IsWeighedByWhatIsStillOutstanding_AndAClosedOneIsLeftOut()
    {
        var cushion = scenario.Savings("Cushion");
        scenario.Deposit(cushion, 1000m, daysAgo: 50);
        var first = scenario.Borrow(cushion, 400m, daysAgo: 40);
        var second = scenario.Borrow(cushion, 300m, daysAgo: 30);
        var closed = scenario.Borrow(cushion, 50m, daysAgo: 20);
        scenario.Repay(first, 100m);
        scenario.Repay(closed, 50m);

        var preview = (await Preview(new PreviewAllocation(Pln(300m), [new(Pln(300m), LoansOfBucketId: cushion.Id)]))).Value;

        preview.Lines.ShouldHaveSingleItem().Loans.ShouldBe([new AllocationPreviewLoanDto(first.Id, Pln(150m)), new AllocationPreviewLoanDto(second.Id, Pln(150m))]);
    }

    [Fact]
    public async Task AskingAboveTheTotalOutstanding_IsCappedAtIt_EveryLoanIsRepaidInFull_AndTheRestIsTheRemainder()
    {
        var (cushion, small, large) = LenderWithTwoLoans();

        var preview = (await Preview(new PreviewAllocation(Pln(3000m), [new(Pln(3000m), LoansOfBucketId: cushion.Id)]))).Value;

        var line = preview.Lines.ShouldHaveSingleItem();
        (line.Requested, line.Proposed, line.CappedBy).ShouldBe((Pln(3000m), Pln(2000m), (AllocationCap?)AllocationCap.LoanOutstanding));
        line.Loans.ShouldBe([new AllocationPreviewLoanDto(large.Id, Pln(1500m)), new AllocationPreviewLoanDto(small.Id, Pln(500m))]);
        preview.Remainder.ShouldBe(Pln(1000m));
    }

    [Fact]
    public async Task WhenThePaymentIsUsedUp_TheSplitStaysProportional_AndALaterLineGetsNothing()
    {
        var (cushion, small, large) = LenderWithTwoLoans();
        var trip = scenario.Savings("Trip");

        var preview = (await Preview(new PreviewAllocation(Pln(1000m),
        [
            new(Pln(700m), BucketId: trip.Id),
            new(Pln(600m), LoansOfBucketId: cushion.Id),
            new(Pln(10m), Unallocated: Currency.Pln),
        ]))).Value;

        preview.Lines[0].Loans.ShouldBeNull();
        preview.Lines[0].LoansOfBucketId.ShouldBeNull();
        (preview.Lines[1].Proposed, preview.Lines[1].CappedBy).ShouldBe((Pln(300m), (AllocationCap?)AllocationCap.PaymentUsedUp));
        preview.Lines[1].Loans.ShouldBe([new AllocationPreviewLoanDto(large.Id, Pln(225m)), new AllocationPreviewLoanDto(small.Id, Pln(75m))]);
        (preview.Lines[2].Proposed, preview.Lines[2].CappedBy).ShouldBe((Pln(0m), (AllocationCap?)AllocationCap.PaymentUsedUp));
        preview.Remainder.ShouldBe(Pln(0m));
    }

    [Fact]
    public async Task ALenderWithoutAnOpenLoan_IsNotRefused_TheLineIsCappedToZero_AndTheItemsAreEmpty()
    {
        var cushion = scenario.Savings("Cushion");
        var other = scenario.Savings("Other");
        scenario.Deposit(other, 100m, daysAgo: 20);
        var closed = scenario.Borrow(other, 40m, daysAgo: 10);
        scenario.Repay(closed, 40m);
        var shares = scenario.Investment("Shares", Currency.Pln);
        var unallocated = scenario.Unallocated(Currency.Pln);

        foreach (var lender in new[] { cushion, other, shares, unallocated })
        {
            var preview = (await Preview(new PreviewAllocation(Pln(100m), [new(Pln(100m), LoansOfBucketId: lender.Id)]))).Value;

            var line = preview.Lines.ShouldHaveSingleItem();
            (line.Proposed, line.CappedBy).ShouldBe((Pln(0m), (AllocationCap?)AllocationCap.LoanOutstanding));
            line.Loans.ShouldNotBeNull().ShouldBeEmpty();
            line.LoansOfBucketId.ShouldBe(lender.Id);
            preview.Remainder.ShouldBe(Pln(100m));
        }
    }

    [Fact]
    public async Task EveryRefusal_HasItsCode()
    {
        var (cushion, _, _) = LenderWithTwoLoans();
        var old = scenario.Savings("Old", status: BucketStatus.Archived);
        var euro = scenario.Savings("Euro", Currency.Eur);

        async Task<AppError> Fails(PreviewAllocation query, string code, ErrorKind kind) => (await Preview(query)).ShouldFailWith(code, kind);

        await Fails(new(Pln(10m), [new(Pln(5m), LoansOfBucketId: Guid.CreateVersion7())]), BudgetErrorCodes.BucketNotFound, ErrorKind.NotFound);
        await Fails(new(Pln(10m), [new(Pln(5m), LoansOfBucketId: old.Id)]), BudgetErrorCodes.BucketArchived, ErrorKind.BusinessRule);
        await Fails(new(Pln(10m), [new(Pln(5m), LoansOfBucketId: euro.Id)]), BudgetErrorCodes.BucketCurrencyMismatch, ErrorKind.BusinessRule);
        await Fails(new(Pln(10m), [new(Pln(5m), LoansOfBucketId: cushion.Id)], FromBucketId: cushion.Id), BudgetErrorCodes.RepaymentFromLender, ErrorKind.BusinessRule);
        await Fails(new(Money.From(10m, Currency.Eur), [new(Pln(5m), LoansOfBucketId: cushion.Id)]), BudgetErrorCodes.BucketCurrencyMismatch, ErrorKind.BusinessRule);

        scenario.Ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task ALenderLine_AndALoanLineOfThatLender_OrTwoLenderLines_AreDuplicates()
    {
        var (cushion, small, large) = LenderWithTwoLoans();

        async Task Duplicate(params PreviewAllocationLine[] lines) =>
            (await Preview(new PreviewAllocation(Pln(100m), lines))).ShouldFailWith(BudgetErrorCodes.AllocationDuplicateLine, ErrorKind.Validation);

        await Duplicate(new(Pln(10m), LoansOfBucketId: cushion.Id), new(Pln(10m), LoanId: small.Id));
        await Duplicate(new(Pln(10m), LoanId: large.Id), new(Pln(10m), LoansOfBucketId: cushion.Id));
        await Duplicate(new(Pln(10m), LoansOfBucketId: cushion.Id), new(Pln(10m), LoansOfBucketId: cushion.Id));
    }

    [Fact]
    public async Task TwoLenders_AndALenderLineWithAnotherLendersLoanLine_AreNotDuplicates()
    {
        var (cushion, _, _) = LenderWithTwoLoans();
        var other = scenario.Savings("Other");
        scenario.Deposit(other, 100m, daysAgo: 20);
        var otherLoan = scenario.Borrow(other, 100m, daysAgo: 5);

        var preview = (await Preview(new PreviewAllocation(Pln(300m), [new(Pln(100m), LoansOfBucketId: cushion.Id), new(Pln(50m), LoansOfBucketId: other.Id)]))).Value;
        preview.Lines.Select(line => line.Proposed).ShouldBe([Pln(100m), Pln(50m)]);

        var mixed = (await Preview(new PreviewAllocation(Pln(300m), [new(Pln(100m), LoansOfBucketId: cushion.Id), new(Pln(50m), LoanId: otherLoan.Id)]))).Value;
        mixed.Lines.Select(line => line.Proposed).ShouldBe([Pln(100m), Pln(50m)]);
    }

    [Fact]
    public async Task ALenderLine_AndALoanLineOfAClosedLoanOfThatLender_IsLoanClosed_NotADuplicate()
    {
        var (cushion, _, _) = LenderWithTwoLoans();
        var closed = scenario.Borrow(cushion, 10m, daysAgo: 20);
        scenario.Repay(closed, 10m);

        (await Preview(new PreviewAllocation(Pln(100m), [new(Pln(10m), LoansOfBucketId: cushion.Id), new(Pln(1m), LoanId: closed.Id)])))
            .ShouldFailWith(BudgetErrorCodes.LoanClosed, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task ALenderLineWithoutOpenLoans_StillCollidesWithAnotherLineToTheSameLender()
    {
        var cushion = scenario.Savings("Cushion");

        (await Preview(new PreviewAllocation(Pln(10m), [new(Pln(5m), LoansOfBucketId: cushion.Id), new(Pln(5m), LoansOfBucketId: cushion.Id)])))
            .ShouldFailWith(BudgetErrorCodes.AllocationDuplicateLine, ErrorKind.Validation);
    }

    [Fact]
    public async Task TheExpandedItems_ConfirmedThroughAllocatePayment_WriteOneRepaymentPerLoan_InOneGroup()
    {
        var (cushion, small, large) = LenderWithTwoLoans();
        var preview = (await Preview(new PreviewAllocation(Pln(1000m), [new(Pln(1000m), LoansOfBucketId: cushion.Id)]))).Value;
        var items = preview.Lines.ShouldHaveSingleItem().Loans.ShouldNotBeNull();
        var command = new AllocatePayment(
            Guid.CreateVersion7(),
            Pln(1000m),
            ReadScenario.Today,
            [.. items.Where(item => item.Proposed.Amount > 0m).Select(item => new AllocationLine(Guid.CreateVersion7(), item.Proposed, null, item.LoanId, null, null))],
            null,
            null,
            null,
            []);

        var written = await new AllocatePaymentHandler(new JournalWriter(scenario.Loader, scenario.Ledger, new FakeOwnerContext(), scenario.Clock)).Handle(command, Cancellation);

        written.IsSuccess.ShouldBeTrue();
        var commit = scenario.Ledger.Commits.ShouldHaveSingleItem();
        var repayments = commit.Appends.Cast<JournalEntry>().Select(entry => entry.ShouldBeOfType<Repayment>()).ToList();
        repayments.Select(repayment => (repayment.LoanId.Value, repayment.Amount)).ShouldBe([(large.Id, Pln(750m)), (small.Id, Pln(250m))]);
        repayments.Select(repayment => repayment.GroupId).Distinct().ShouldBe([command.GroupId]);
        scenario.Store.Journal.AddRange(commit.Appends.Cast<JournalEntry>());
        var state = BudgetState.Replay(scenario.Store.Buckets, scenario.Store.Journal, ReadScenario.Today);
        state.FindLoan(large.LoanId)!.Outstanding.ShouldBe(Pln(750m));
        state.FindLoan(small.LoanId)!.Outstanding.ShouldBe(Pln(250m));
        state.BalanceOf(cushion.BucketId).Available.ShouldBe(Pln(10_000m - 2000m + 1000m));
    }

    // Row 7: a lender with 10 000 and two open loans, 500 borrowed first and 1 500 after.
    private (Bucket Lender, Borrow Small, Borrow Large) LenderWithTwoLoans()
    {
        var cushion = scenario.Savings("Cushion");
        scenario.Deposit(cushion, 10_000m, daysAgo: 70);
        var small = scenario.Borrow(cushion, 500m, daysAgo: 50);
        var large = scenario.Borrow(cushion, 1500m, daysAgo: 40);
        return (cushion, small, large);
    }

    private Task<Result<AllocationPreviewDto>> Preview(PreviewAllocation query) =>
        new PreviewAllocationHandler(scenario.Loader, scenario.Clock).Handle(query, Cancellation).AsTask();

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
