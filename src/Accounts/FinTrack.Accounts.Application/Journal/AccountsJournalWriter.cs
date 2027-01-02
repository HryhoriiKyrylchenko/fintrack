using FinTrack.Accounts.Application.Settings;
using FinTrack.Accounts.Domain;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Persistence;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using Mediator;

namespace FinTrack.Accounts.Application.Journal;

/// <summary>
/// Writes the entries of the Accounts journal, one or several together (plan 1b B15). The order, and what a repeat is, are those of
/// <see cref="JournalWritePath{TEntry, TState}"/>; this front adds "today" from the owner's settings (<see cref="OwnerToday"/>,
/// <c>settings.not_found</c>).
/// </summary>
/// <remarks>
/// Balances move no money and the Accounts journal has no definition entries, so none of Budget's replay invariants (1, 4, 6) applies and
/// this front has no replay checks; the one rule an observation's value has (zero or above) is its own (<see cref="BalanceObserved.Create"/>).
/// </remarks>
public sealed class AccountsJournalWriter(AccountsStateLoader loader, ILedger ledger, IOwnerContext owner, IClock clock, ISender sender)
{
    private readonly JournalWritePath<AccountsJournalEntry, AccountsSnapshot> path = new(
        ledger,
        AccountsLedger.Name,
        AccountsErrorCodes.EntryIdReused,
        loader.LoadAsync,
        (_, token) => TodayAsync(sender, clock, token));

    /// <summary>Writes the one entry that <paramref name="draft"/> makes, after every check.</summary>
    public ValueTask<Result> WriteAsync(Guid entryId, Func<AccountsWriteContext, Result<AccountsDraft>> draft, CancellationToken cancellationToken) =>
        WriteAsync([entryId], groupId: null, draft, cancellationToken);

    /// <summary>Writes the entries that <paramref name="draft"/> makes, in one commit, after every check.</summary>
    /// <param name="entryIds">The command's entry IDs, one per entry, distinct, in the order the draft builds the entries.</param>
    /// <param name="groupId">The command's group ID; required for several entries (the validators require it), <c>null</c> or a group for one.</param>
    /// <param name="draft">Resolves the accounts and builds the entries, each with <see cref="AccountsWriteContext.GroupId"/>.</param>
    /// <param name="cancellationToken">Cancels the reads and the commit.</param>
    /// <exception cref="ArgumentException">No entry ID, a repeated entry ID, or several entries without a group (bugs: the validators keep them out).</exception>
    /// <exception cref="InvalidOperationException">The draft's entries do not have the given IDs, in order, and group (a bug).</exception>
    public async ValueTask<Result> WriteAsync(
        IReadOnlyList<Guid> entryIds,
        Guid? groupId,
        Func<AccountsWriteContext, Result<AccountsDraft>> draft,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return await path.WriteAsync(entryIds, groupId, input => Draft(input, draft), cancellationToken).ConfigureAwait(false);
    }

    // RecordedAt is read after the answer of GetOwnerSettings, which another context gives.
    private static async Task<Result<JournalWriteMoment>> TodayAsync(ISender sender, IClock clock, CancellationToken cancellationToken)
    {
        var today = await OwnerToday.ReadAsync(sender, clock, cancellationToken).ConfigureAwait(false);
        return today.IsFailed
            ? today.ToResult<JournalWriteMoment>()
            : Result.Ok(new JournalWriteMoment(today.Value, clock.UtcNow));
    }

    private Result<JournalWriteDraft<AccountsJournalEntry>> Draft(JournalWriteInput<AccountsSnapshot> input, Func<AccountsWriteContext, Result<AccountsDraft>> draft)
    {
        var drafted = draft(new AccountsWriteContext(input.State, owner.OwnerId, input.EntryIds, input.GroupId, input.Today, input.Now));
        return drafted.IsFailed
            ? drafted.ToResult<JournalWriteDraft<AccountsJournalEntry>>()
            : Result.Ok(new JournalWriteDraft<AccountsJournalEntry>(drafted.Value.Entries, drafted.Value.Rules, CheckReplay: null));
    }
}

/// <summary>What a command's draft gets: the state, the owner, the entries' IDs and group, today and now.</summary>
public sealed class AccountsWriteContext
{
    internal AccountsWriteContext(AccountsSnapshot state, OwnerId owner, IReadOnlyList<JournalEntryId> entryIds, Guid? groupId, DateOnly today, DateTimeOffset now)
    {
        State = state;
        Owner = owner;
        EntryIds = entryIds;
        GroupId = groupId;
        Today = today;
        Now = now;
    }

    /// <summary>The state the command is checked against.</summary>
    public AccountsSnapshot State { get; }

    /// <summary>The owner.</summary>
    public OwnerId Owner { get; }

    /// <summary>The new entries' IDs, in the order the draft builds the entries.</summary>
    public IReadOnlyList<JournalEntryId> EntryIds { get; }

    /// <summary>The new entry's ID, for a command that writes one entry.</summary>
    /// <exception cref="InvalidOperationException">The command writes several entries (use <see cref="EntryIds"/>).</exception>
    public JournalEntryId EntryId => EntryIds.Count == 1
        ? EntryIds[0]
        : throw new InvalidOperationException("This command writes several entries; use EntryIds.");

    /// <summary>The command's group, set on each of its entries; <c>null</c> for an entry written alone.</summary>
    public Guid? GroupId { get; }

    /// <summary>Today in the owner's time zone.</summary>
    public DateOnly Today { get; }

    /// <summary>Now, from the clock: the entries' <c>RecordedAt</c>.</summary>
    public DateTimeOffset Now { get; }
}

/// <summary>A command's draft: the entries it would write (or why each cannot be built) and its rules about the accounts and entries.</summary>
/// <param name="Entries">One per entry ID of the command, in order: the built entry, or the entry's own rule failures.</param>
/// <param name="Rules">The command's rules (an archived account, a reversal's target).</param>
public sealed record AccountsDraft(IReadOnlyList<Result<AccountsJournalEntry>> Entries, Result Rules)
{
    /// <summary>The draft of a command that writes one entry.</summary>
    public AccountsDraft(Result<AccountsJournalEntry> entry, Result rules)
        : this([entry], rules)
    {
    }
}
