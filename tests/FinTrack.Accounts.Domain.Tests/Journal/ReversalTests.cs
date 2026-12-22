using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Accounts.Domain.State;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;

namespace FinTrack.Accounts.Domain.Tests.Journal;

/// <summary>
/// The Accounts journal's own reversal (ARCHITECTURE 14.2, plan 1a D3, plan 2 C22): it cancels one earlier entry, which the state builder
/// then treats as if it never happened; it is not dated in the future and compares its target for a repeat.
/// </summary>
public class ReversalTests
{
    private static readonly OwnerId Owner = OwnerId.From(Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"));
    private static readonly DateOnly Today = new(2026, 1, 15);
    private static readonly Account Bank = Account.Create(AccountId.From(Guid.Parse("01900000-0000-7000-8000-0000000000b1")), Owner, "Main bank", Currency.Pln, AccountKind.Bank, [], AccountPurpose.Savings).Value;

    [Fact]
    public void Create_ReferencesTheReversedEntry_AndHoldsItsInfo()
    {
        var target = NewId();

        var reversal = Reversal.Create(NewId(), Owner, target, Today, Today, new EntryInfo("Typo", ["fix"], EntrySource.Manual), FakeClock.DefaultStart).Value;

        reversal.ReversedEntryId.ShouldBe(target);
        reversal.OccurredOn.ShouldBe(Today);
        (reversal.Note, reversal.GroupId, reversal.Source, reversal.ExternalId, reversal.SchemaVersion).ShouldBe(("Typo", (Guid?)null, EntrySource.Manual, (string?)null, Reversal.CurrentSchemaVersion));
        reversal.Tags.ShouldBe(["fix"]);
    }

    [Fact]
    public void Create_DatedAfterToday_IsDateInFuture() =>
        Reversal.Create(NewId(), Owner, NewId(), Today.AddDays(1), Today, EntryInfo.None, FakeClock.DefaultStart)
            .ShouldFailWith(AccountsErrorCodes.EntryDateInFuture, ErrorKind.BusinessRule);

    [Fact]
    public void HasSameContent_ComparesTheReversedEntry_AndIgnoresOnlyTheRecordedTime()
    {
        var id = NewId();
        var target = NewId();
        var first = Reversal.Create(id, Owner, target, Today, Today, EntryInfo.None, FakeClock.DefaultStart).Value;

        first.HasSameContent(Reversal.Create(id, Owner, target, Today, Today, EntryInfo.None, FakeClock.DefaultStart.AddHours(1)).Value).ShouldBeTrue();
        first.HasSameContent(Reversal.Create(id, Owner, NewId(), Today, Today, EntryInfo.None, FakeClock.DefaultStart).Value).ShouldBeFalse();
        first.HasSameContent(Reversal.Create(id, Owner, target, Today.AddDays(-1), Today, EntryInfo.None, FakeClock.DefaultStart).Value).ShouldBeFalse();
    }

    [Fact]
    public void AReversalAndAnObservation_WithOneId_AreNotTheSameContent()
    {
        var id = NewId();
        var observed = BalanceObserved.Create(id, Owner, Bank, Money.Zero(Currency.Pln), Today, Today, EntryInfo.None, FakeClock.DefaultStart).Value;
        var reversal = Reversal.Create(id, Owner, NewId(), Today, Today, EntryInfo.None, FakeClock.DefaultStart).Value;

        observed.HasSameContent(reversal).ShouldBeFalse();
        reversal.HasSameContent(observed).ShouldBeFalse();
    }

    [Fact]
    public void ReversedEntryIds_ListsWhatIsCancelled()
    {
        var observed = BalanceObserved.Create(NewId(), Owner, Bank, Money.From(5m, Currency.Pln), Today, Today, EntryInfo.None, FakeClock.DefaultStart).Value;
        var reversal = Reversal.Create(NewId(), Owner, observed.EntryId, Today, Today, EntryInfo.None, FakeClock.DefaultStart).Value;

        AccountsState.ReversedEntryIds([observed, reversal]).ShouldBe([observed.Id]);
    }

    [Fact]
    public void AReversedObservation_AndTheReversal_AreNotAmongTheObservations()
    {
        var kept = BalanceObserved.Create(NewId(), Owner, Bank, Money.From(5m, Currency.Pln), Today.AddDays(-2), Today, EntryInfo.None, FakeClock.DefaultStart).Value;
        var reversed = BalanceObserved.Create(NewId(), Owner, Bank, Money.From(9m, Currency.Pln), Today.AddDays(-1), Today, EntryInfo.None, FakeClock.DefaultStart).Value;
        var reversal = Reversal.Create(NewId(), Owner, reversed.EntryId, Today, Today, EntryInfo.None, FakeClock.DefaultStart.AddMinutes(1)).Value;

        AccountsState.Replay([reversal, reversed, kept]).Observations.ShouldBe([kept]);
    }

    private static JournalEntryId NewId() => JournalEntryId.From(Guid.CreateVersion7());
}
