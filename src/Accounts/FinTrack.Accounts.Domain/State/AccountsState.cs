using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Accounts.Domain.State;

/// <summary>
/// The Accounts state for one owner, derived only by replaying the Accounts journal (ARCHITECTURE 2.3, 14.1, invariant 10). The one state
/// builder of the context: handlers and queries read balances from here, so a stored projection can later replace the replay without
/// touching them. Pure: no clock, no I/O.
/// </summary>
/// <remarks>
/// <para>
/// Account balances (14.2, plan 2 C2) are replayed from <see cref="BalanceObserved"/> entries and kept in replay order (<see cref="ReplayOrder"/>);
/// <see cref="AccountBalanceOn"/> reads them. An observation moves no money.
/// </para>
/// <para>
/// Reversals (plan 1a D3) are resolved before the replay: every reversed entry and every reversal are left out, so a reversed observation
/// counts as if it was never recorded, whatever the reversal's own date ("as known today", plan 2 C6).
/// </para>
/// </remarks>
public sealed class AccountsState
{
    private readonly IReadOnlyList<BalanceObserved> observations;

    private AccountsState(IReadOnlyList<BalanceObserved> observations) => this.observations = observations;

    /// <summary>The effective observations (not reversed), in replay order.</summary>
    public IReadOnlyList<BalanceObserved> Observations => observations;

    /// <summary>The state after every entry of <paramref name="journal"/>, in replay order (the order they are given in does not matter).</summary>
    /// <param name="journal">The owner's Accounts journal, in any order.</param>
    /// <exception cref="InvalidOperationException">An entry's type is not known here (a bug).</exception>
    public static AccountsState Replay(IEnumerable<AccountsJournalEntry> journal)
    {
        ArgumentNullException.ThrowIfNull(journal);

        var entries = journal.ToList();
        var reversed = ReversedEntryIds(entries);
        var effective = ReplayOrder.Sort(entries.Where(entry => entry is not Reversal && !reversed.Contains(entry.Id)));

        var observed = new List<BalanceObserved>(effective.Count);
        foreach (var entry in effective)
        {
            observed.Add(entry switch
            {
                BalanceObserved observation => observation,
                _ => throw new InvalidOperationException($"The Accounts state does not know entry type {entry.GetType().Name}."),
            });
        }

        return new AccountsState(observed);
    }

    /// <summary>The IDs of the entries that a reversal in <paramref name="journal"/> cancels.</summary>
    public static IReadOnlySet<Guid> ReversedEntryIds(IEnumerable<AccountsJournalEntry> journal)
    {
        ArgumentNullException.ThrowIfNull(journal);
        return journal.OfType<Reversal>().Select(reversal => reversal.ReversedEntryId.Value).ToHashSet();
    }

    /// <summary>
    /// The balance of <paramref name="accountId"/> on <paramref name="day"/> (ARCHITECTURE 14.2, plan 2 C2): its latest effective
    /// <see cref="BalanceObserved"/> dated on or before the day, the later in replay order of several dated that day; <c>null</c> when it has
    /// none by then. Observations are kept in replay order, so the last one dated on or before the day is it.
    /// </summary>
    public ObservedBalance? AccountBalanceOn(AccountId accountId, DateOnly day) =>
        observations.LastOrDefault(observed => observed.AccountId == accountId && observed.OccurredOn <= day) is { } latest
            ? new ObservedBalance(latest.AccountId, latest.Balance, latest.OccurredOn)
            : null;
}

/// <summary>An account's balance as last observed (plan 2 C2): what it held, in its currency, and the day it was read.</summary>
/// <param name="AccountId">The account.</param>
/// <param name="Balance">The observed balance, zero or above, in the account's currency.</param>
/// <param name="ObservedOn">The day of the observation (its <c>OccurredOn</c>).</param>
public sealed record ObservedBalance(AccountId AccountId, Money Balance, DateOnly ObservedOn);
