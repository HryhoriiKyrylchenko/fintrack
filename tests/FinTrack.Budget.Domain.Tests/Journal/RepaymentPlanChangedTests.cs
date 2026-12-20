using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;

namespace FinTrack.Budget.Domain.Tests.Journal;

/// <summary><c>RepaymentPlanChanged</c> (ARCHITECTURE 4.2, 4.4, plan 1b B13): the values, every rule, and the content a repeat compares.</summary>
public class RepaymentPlanChangedTests
{
    private static readonly OwnerId Owner = OwnerId.From(Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"));
    private static readonly LoanId Car = LoanId.From(Guid.Parse("01900000-0000-7000-8000-000000000001"));
    private static readonly LoanId Roof = LoanId.From(Guid.Parse("01900000-0000-7000-8000-000000000002"));
    private static readonly JournalEntryId EntryId = JournalEntryId.From(Guid.Parse("01900000-0000-7000-8000-0000000000aa"));
    private static readonly DateOnly Today = new(2026, 1, 15);
    private static readonly YearMonth February = new(2026, 2);
    private static readonly EntryInfo Info = new("Back by summer", ["car"], EntrySource.Manual);

    [Fact]
    public void AVersion_HoldsTheValues_AndIsADefinitionEntry()
    {
        var changed = RepaymentPlanChanged.Create(EntryId, Owner, Car, Pln(250m), February, Today.AddDays(-3), Today, Info, FakeClock.DefaultStart).Value;

        changed.Id.ShouldBe(EntryId.Value);
        changed.OwnerId.ShouldBe(Owner);
        changed.LoanId.ShouldBe(Car);
        changed.Amount.ShouldBe(Pln(250.00m));
        changed.From.ShouldBe(February);
        changed.OccurredOn.ShouldBe(Today.AddDays(-3));
        changed.RecordedAt.ShouldBe(FakeClock.DefaultStart);
        changed.Note.ShouldBe("Back by summer");
        changed.Tags.ShouldBe(["car"]);
        changed.GroupId.ShouldBeNull();
        changed.SchemaVersion.ShouldBe(RepaymentPlanChanged.CurrentSchemaVersion);
        changed.ShouldBeAssignableTo<IDefinitionEntry>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void AnAmountThatIsNotAboveZero_Fails(int amount) =>
        RepaymentPlanChanged.Create(EntryId, Owner, Car, Pln(amount), February, Today, Today, Info, FakeClock.DefaultStart)
            .ShouldFailWith(ErrorCodes.MoneyAmountNotPositive, ErrorKind.Validation);

    [Fact]
    public void AVersionInTheFuture_Fails_AndEveryBrokenRuleIsReported()
    {
        RepaymentPlanChanged.Create(EntryId, Owner, Car, Pln(1m), February, Today.AddDays(1), Today, Info, FakeClock.DefaultStart)
            .ShouldFailWith(BudgetErrorCodes.EntryDateInFuture, ErrorKind.BusinessRule);

        RepaymentPlanChanged.Create(EntryId, Owner, Car, Pln(0m), February, Today.AddDays(1), Today, Info, FakeClock.DefaultStart)
            .Errors.Cast<AppError>().Select(error => error.Code).ShouldBe([ErrorCodes.MoneyAmountNotPositive, BudgetErrorCodes.EntryDateInFuture]);
    }

    [Fact]
    public void AVersionMayStartInAnyMonth_TheLoansRulesAreTheCallers() =>
        RepaymentPlanChanged.Create(EntryId, Owner, Car, Pln(1m), new YearMonth(2020, 1), Today, Today, Info, FakeClock.DefaultStart).IsSuccess.ShouldBeTrue();

    [Fact]
    public void SameContent_ComparesTheLoanTheAmountAndTheMonth_ButNotWhenItWasRecorded()
    {
        var changed = Create(Car, Pln(100m), February);

        changed.HasSameContent(RepaymentPlanChanged.Create(EntryId, Owner, Car, Pln(100m), February, Today, Today, Info, FakeClock.DefaultStart.AddHours(1)).Value)
            .ShouldBeTrue();
        changed.HasSameContent(Create(Roof, Pln(100m), February)).ShouldBeFalse();
        changed.HasSameContent(Create(Car, Pln(100.01m), February)).ShouldBeFalse();
        changed.HasSameContent(Create(Car, Pln(100m), February.Next())).ShouldBeFalse();
        changed.HasSameContent(RepaymentPlanChanged.Create(EntryId, Owner, Car, Pln(100m), February, Today.AddDays(-1), Today, Info, FakeClock.DefaultStart).Value)
            .ShouldBeFalse();
    }

    private static RepaymentPlanChanged Create(LoanId loan, Money amount, YearMonth from) =>
        RepaymentPlanChanged.Create(EntryId, Owner, loan, amount, from, Today, Today, Info, FakeClock.DefaultStart).Value;

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
