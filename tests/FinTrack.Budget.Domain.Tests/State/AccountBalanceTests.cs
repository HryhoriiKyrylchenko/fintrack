using CsCheck;
using FinTrack.Budget.Domain.Accounts;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Tests.Common;

namespace FinTrack.Budget.Domain.Tests.State;

/// <summary>
/// An account's balance on a day (ARCHITECTURE 4.8, plan 2 C2): its latest effective <c>BalanceObserved</c> dated on or before the day,
/// the later in replay order of several on one day; reversed observations are left out; none before the first. Observations move no
/// money. The properties compare <see cref="BudgetState.AccountBalanceOn"/> with an independent walk over the generated observations.
/// </summary>
public class AccountBalanceTests
{
    private static readonly OwnerId Owner = OwnerId.From(Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"));
    private static readonly DateOnly Today = new(2026, 1, 15);

    private static readonly Account Bank = Account.Create(AccountId.From(Guid.Parse("01900000-0000-7000-8000-0000000000b1")), Owner, "Main bank", Currency.Pln, AccountKind.Bank, []).Value;
    private static readonly Account Cash = Account.Create(AccountId.From(Guid.Parse("01900000-0000-7000-8000-0000000000b2")), Owner, "Cash box", Currency.Eur, AccountKind.Cash, []).Value;
    private static readonly Bucket Cushion = Bucket.Create(BucketId.From(Guid.Parse("01900000-0000-7000-8000-0000000000c1")), Owner, "Cushion", Currency.Pln, BucketKind.Savings, null, []).Value;

    // One generated observation: which account, the balance in minor units (zero included), the day counted back from today, a few
    // recorded instants (so equal dates and equal instants both occur), and whether a reversal cancels it.
    private static readonly Gen<(int Account, long Units, int DaysBack, int Instant, bool Reversed, Guid Id)> Observations =
        Gen.Select(Gen.Int[0, 1], Gen.Long[0, 500_000], Gen.Int[0, 40], Gen.Int[0, 3], Gen.Bool, Gen.Guid);

    [Fact]
    public void WithoutObservations_ThereIsNoBalance() =>
        Replay().AccountBalanceOn(Bank.AccountId, Today).ShouldBeNull();

    [Fact]
    public void TheLatestObservation_OnOrBeforeTheDay_IsTheBalance()
    {
        var early = Observe(Bank, 100m, Today.AddDays(-10), 1);
        var late = Observe(Bank, 250m, Today.AddDays(-3), 2);

        var state = Replay(late, early);

        state.AccountBalanceOn(Bank.AccountId, Today.AddDays(-11)).ShouldBeNull();
        state.AccountBalanceOn(Bank.AccountId, Today.AddDays(-10)).ShouldBe(new ObservedBalance(Bank.AccountId, Pln(100m), Today.AddDays(-10)));
        state.AccountBalanceOn(Bank.AccountId, Today.AddDays(-4)).ShouldBe(new ObservedBalance(Bank.AccountId, Pln(100m), Today.AddDays(-10)));
        state.AccountBalanceOn(Bank.AccountId, Today).ShouldBe(new ObservedBalance(Bank.AccountId, Pln(250m), Today.AddDays(-3)));
    }

    [Fact]
    public void ABackdatedObservation_RecordedLater_DoesNotReplaceANewerOne()
    {
        var newer = Observe(Bank, 250m, Today.AddDays(-3), 1);
        var backdated = Observe(Bank, 100m, Today.AddDays(-10), 2);

        Replay(newer, backdated).AccountBalanceOn(Bank.AccountId, Today)!.Balance.ShouldBe(Pln(250m));
    }

    [Fact]
    public void OfTwoObservationsOnOneDay_TheLaterInReplayOrder_Counts()
    {
        var first = Observe(Bank, 100m, Today.AddDays(-1), 1);
        var second = Observe(Bank, 0m, Today.AddDays(-1), 2);

        Replay(second, first).AccountBalanceOn(Bank.AccountId, Today)!.Balance.ShouldBe(Money.Zero(Currency.Pln));
    }

    [Fact]
    public void AReversedObservation_IsLeftOut_AndTheEarlierOneCountsAgain()
    {
        var early = Observe(Bank, 100m, Today.AddDays(-10), 1);
        var late = Observe(Bank, 0m, Today.AddDays(-3), 2);

        var state = Replay(early, late, Reverse(late, 3));

        state.AccountBalanceOn(Bank.AccountId, Today).ShouldBe(new ObservedBalance(Bank.AccountId, Pln(100m), Today.AddDays(-10)));
    }

    [Fact]
    public void EachAccount_HasItsOwnBalance()
    {
        var bank = Observe(Bank, 100m, Today.AddDays(-2), 1);
        var cash = Observe(Cash, 40m, Today.AddDays(-1), 2);

        var state = Replay(bank, cash);

        state.AccountBalanceOn(Bank.AccountId, Today)!.Balance.ShouldBe(Pln(100m));
        state.AccountBalanceOn(Cash.AccountId, Today)!.Balance.ShouldBe(Money.From(40m, Currency.Eur));
        state.AccountBalanceOn(AccountId.From(Guid.CreateVersion7()), Today).ShouldBeNull();
    }

    [Fact]
    public void AnObservation_MovesNoMoney()
    {
        var opening = OpeningBalance.Create(JournalEntryId.From(Guid.CreateVersion7()), Owner, Cushion.BucketId, Pln(80m), Today.AddDays(-5), Today, EntryInfo.None, FakeClock.DefaultStart).Value;

        var without = Replay(opening);
        var with = Replay(opening, Observe(Bank, 1000m, Today.AddDays(-4), 1));

        with.Balances.ShouldBe(without.Balances);
        with.FirstOverdraft.ShouldBeNull();
    }

    [Fact]
    public void TheBalanceOnADay_IsTheLatestEffectiveObservationDatedOnOrBeforeIt_TheLaterOfOneDay() =>
        Gen.Select(Observations.Array[0, 30], Gen.Int[-2, 45]).Sample((generated, queryDaysBack) =>
        {
            var (journal, observations) = Build(generated);
            var state = BudgetState.Replay([Cushion], journal, Today);
            var day = Today.AddDays(-queryDaysBack);

            foreach (var account in new[] { Bank, Cash })
            {
                var expected = Expected(observations, account, day);
                if (state.AccountBalanceOn(account.AccountId, day) != expected)
                {
                    return false;
                }
            }

            return true;
        });

    [Fact]
    public void TheBalance_DoesNotDependOnTheOrderTheJournalIsGivenIn() =>
        Observations.Array[0, 30].Sample(generated =>
        {
            var (journal, _) = Build(generated);
            var forward = BudgetState.Replay([Cushion], journal, Today);
            var backward = BudgetState.Replay([Cushion], Enumerable.Reverse(journal), Today);

            return new[] { Bank, Cash }.All(account => forward.AccountBalanceOn(account.AccountId, Today) == backward.AccountBalanceOn(account.AccountId, Today));
        });

    [Fact]
    public void BeforeTheFirstEffectiveObservation_ThereIsNoBalance() =>
        Observations.Array[1, 30].Sample(generated =>
        {
            var (journal, observations) = Build(generated);
            var state = BudgetState.Replay([Cushion], journal, Today);

            foreach (var account in new[] { Bank, Cash })
            {
                var effective = observations.Where(item => item.Observed.AccountId == account.AccountId && !item.Reversed).ToList();
                var first = effective.Count == 0 ? Today.AddDays(1) : effective.Min(item => item.Observed.OccurredOn);
                if (state.AccountBalanceOn(account.AccountId, first.AddDays(-1)) is not null)
                {
                    return false;
                }
            }

            return true;
        });

    // The journal of the generated observations (each with its reversal when it is reversed, recorded a day of instants later), and the
    // observations with their position in the order they were generated.
    private static (List<JournalEntry> Journal, List<(BalanceObserved Observed, bool Reversed)> Observations) Build(
        (int Account, long Units, int DaysBack, int Instant, bool Reversed, Guid Id)[] generated)
    {
        var journal = new List<JournalEntry>();
        var observations = new List<(BalanceObserved, bool)>();
        foreach (var (accountIndex, units, daysBack, instant, reversed, id) in generated)
        {
            var account = accountIndex == 0 ? Bank : Cash;
            var observed = BalanceObserved.Create(
                JournalEntryId.From(id), Owner, account, Money.From(units / 100m, account.Currency), Today.AddDays(-daysBack), Today, EntryInfo.None,
                FakeClock.DefaultStart.AddMinutes(instant)).Value;
            journal.Add(observed);
            observations.Add((observed, reversed));
            if (reversed)
            {
                journal.Add(Reversal.Create(JournalEntryId.From(Guid.CreateVersion7()), Owner, observed.EntryId, Today, Today, EntryInfo.None, FakeClock.DefaultStart.AddDays(1)).Value);
            }
        }

        return (journal, observations);
    }

    // The independent walk: of the effective observations of the account dated on or before the day, the one with the latest date, then
    // the latest recorded instant, then the greatest ID by its standard (big-endian) bytes, which is the replay order of ARCHITECTURE 4.2.
    private static ObservedBalance? Expected(List<(BalanceObserved Observed, bool Reversed)> observations, Account account, DateOnly day)
    {
        BalanceObserved? latest = null;
        foreach (var (observed, reversed) in observations)
        {
            if (reversed || observed.AccountId != account.AccountId || observed.OccurredOn > day)
            {
                continue;
            }

            if (latest is null || Later(observed, latest))
            {
                latest = observed;
            }
        }

        return latest is null ? null : new ObservedBalance(latest.AccountId, latest.Balance, latest.OccurredOn);
    }

    private static bool Later(BalanceObserved candidate, BalanceObserved current)
    {
        if (candidate.OccurredOn != current.OccurredOn)
        {
            return candidate.OccurredOn > current.OccurredOn;
        }

        if (candidate.RecordedAt != current.RecordedAt)
        {
            return candidate.RecordedAt > current.RecordedAt;
        }

        var candidateBytes = candidate.Id.ToByteArray(bigEndian: true);
        var currentBytes = current.Id.ToByteArray(bigEndian: true);
        for (var index = 0; index < candidateBytes.Length; index++)
        {
            if (candidateBytes[index] != currentBytes[index])
            {
                return candidateBytes[index] > currentBytes[index];
            }
        }

        return false;
    }

    private static BudgetState Replay(params JournalEntry[] journal) => BudgetState.Replay([Cushion], journal, Today);

    private static BalanceObserved Observe(Account account, decimal balance, DateOnly on, int minute) =>
        BalanceObserved.Create(JournalEntryId.From(Guid.CreateVersion7()), Owner, account, Money.From(balance, account.Currency), on, Today, EntryInfo.None,
            FakeClock.DefaultStart.AddMinutes(minute)).Value;

    private static Reversal Reverse(JournalEntry entry, int minute) =>
        Reversal.Create(JournalEntryId.From(Guid.CreateVersion7()), Owner, entry.EntryId, Today, Today, EntryInfo.None, FakeClock.DefaultStart.AddMinutes(minute)).Value;

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
