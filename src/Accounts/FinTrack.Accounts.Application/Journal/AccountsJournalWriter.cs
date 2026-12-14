using FinTrack.Accounts.Application.Settings;
using FinTrack.Accounts.Domain;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Persistence;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using Mediator;

namespace FinTrack.Accounts.Application.Journal;

/// <summary>
/// The one write path of the Accounts journal, for one entry or several written together (plan 1b B15), in the order of Budget's
/// <c>JournalWriter</c>: client IDs (UUIDv7, the group's too); state (one consistent read, version first); "today" from the owner's
/// settings (<see cref="OwnerToday"/>, <c>settings.not_found</c>); the command's draft (targets resolved, the entries built, its rules about
/// the accounts); a repeat (D4, B15), recognised before any rule because it was valid when written; the command's rules; the entries' own
/// rules; then one commit under the version read.
/// </summary>
/// <remarks>
/// <para>
/// Balances move no money and the Accounts journal has no definition entries, so none of Budget's replay invariants (1, 4, 6) applies; the
/// one rule an observation's value has (zero or above) is its own (<see cref="BalanceObserved.Create"/>).
/// </para>
/// <para>
/// A repeat: when any of the command's entry IDs exists, or its group ID is already stored, the command writes nothing if every entry
/// exists with the same content (group included) and the stored group holds exactly these entries; otherwise it fails with
/// <see cref="AccountsErrorCodes.EntryIdReused"/>.
/// </para>
/// </remarks>
public sealed class AccountsJournalWriter(AccountsStateLoader loader, ILedger ledger, IOwnerContext owner, IClock clock, ISender sender)
{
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
        ArgumentNullException.ThrowIfNull(entryIds);
        ArgumentNullException.ThrowIfNull(draft);
        CheckShape(entryIds, groupId);

        var ids = entryIds.Select(StronglyTypedId.FromClient<JournalEntryId>).ToList();
        if (ids.Exists(id => id.IsFailed) || (groupId is { } group && !UuidV7.IsValid(group)))
        {
            return Result.Fail(AppError.Validation(ErrorCodes.IdInvalid));
        }

        var loaded = await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult();
        }

        var today = await OwnerToday.ReadAsync(sender, clock, cancellationToken).ConfigureAwait(false);
        if (today.IsFailed)
        {
            return today.ToResult();
        }

        var state = loaded.Value;
        var context = new AccountsWriteContext(state, owner.OwnerId, [.. ids.Select(id => id.Value)], groupId, today.Value, clock.UtcNow);
        var drafted = draft(context);
        if (drafted.IsFailed)
        {
            return drafted.ToResult();
        }

        var entries = drafted.Value.Entries;
        CheckDraft(entries, entryIds, groupId);

        if (IsRepeatCandidate(state, entryIds, groupId))
        {
            return IsRepeat(state, entries, entryIds, groupId)
                ? Result.Ok()
                : Result.Fail(AppError.Conflict(AccountsErrorCodes.EntryIdReused));
        }

        var checks = drafted.Value.Rules.Bind(() => Result.Merge([.. entries.Select(entry => entry.ToResult())]));
        if (checks.IsFailed)
        {
            return checks;
        }

        IReadOnlyList<AccountsJournalEntry> written = [.. entries.Select(entry => entry.Value)];
        var commit = new LedgerCommit(AccountsLedger.Name, state.Version, appends: written);
        return (await ledger.CommitAsync(commit, cancellationToken).ConfigureAwait(false)).ToResult();
    }

    private static void CheckShape(IReadOnlyList<Guid> entryIds, Guid? groupId)
    {
        if (entryIds.Count == 0)
        {
            throw new ArgumentException("A command writes at least one entry.", nameof(entryIds));
        }

        if (entryIds.Distinct().Count() != entryIds.Count)
        {
            throw new ArgumentException("Every entry of a command has its own ID; the validators reject a repeated one.", nameof(entryIds));
        }

        if (entryIds.Count > 1 && groupId is null)
        {
            throw new ArgumentException("A command that writes several entries carries a group ID; the validators require one.", nameof(groupId));
        }
    }

    // Every built entry has the ID at its position and the command's group: anything else is a bug in the command's draft.
    private static void CheckDraft(IReadOnlyList<Result<AccountsJournalEntry>> entries, IReadOnlyList<Guid> entryIds, Guid? groupId)
    {
        var matches = entries.Count == entryIds.Count
            && entries.Select((entry, index) => entry.IsFailed || (entry.Value.Id == entryIds[index] && entry.Value.GroupId == groupId)).All(match => match);
        if (!matches)
        {
            throw new InvalidOperationException("The draft's entries must have the command's entry IDs, in order, and its group.");
        }
    }

    private static bool IsRepeatCandidate(AccountsSnapshot state, IReadOnlyList<Guid> entryIds, Guid? groupId) =>
        entryIds.Any(id => state.FindEntry(id) is not null) || (groupId is { } group && state.FindGroup(group).Count > 0);

    // The same command again: every entry stored with the same content (its group included), and nothing else in the group.
    private static bool IsRepeat(AccountsSnapshot state, IReadOnlyList<Result<AccountsJournalEntry>> entries, IReadOnlyList<Guid> entryIds, Guid? groupId) =>
        entries.Select((entry, index) => entry.IsSuccess && state.FindEntry(entryIds[index]) is { } stored && stored.HasSameContent(entry.Value)).All(same => same)
        && (groupId is not { } group || state.FindGroup(group).Count == entryIds.Count);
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
