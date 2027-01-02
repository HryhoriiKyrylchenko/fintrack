using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Accounts.Domain.State;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Results;
using FluentResults;

namespace FinTrack.Accounts.Application;

/// <summary>
/// The one place that reads the Accounts state for a command or a query (ARCHITECTURE 2.3, 14.1, rule 7): the ledger version first, then
/// the documents. A command commits against <see cref="AccountsSnapshot.Version"/>, so a write that lands after the read makes the commit
/// fail instead of passing on stale data.
/// </summary>
/// <remarks>
/// Accounts and journal are separate reads, so a commit can land between them: the journal could then hold an observation of an account
/// the list did not have yet. To return one consistent state, the loader reads the version again after the documents. Every commit raises
/// the version in the same transaction as its documents, so an unchanged version means no commit landed in between. When it changed, the
/// loader reads again, at most <see cref="MaxAttempts"/> times, and then fails with <c>concurrency.conflict</c> (a command is retried by
/// the pipeline; a query answers 409).
/// </remarks>
public sealed class AccountsStateLoader(ILedger ledger, IAccountsStore store)
{
    /// <summary>How many times the loader reads before it reports a conflict.</summary>
    public const int MaxAttempts = 3;

    /// <summary>Reads the version, then the owner's documents, then the version again; one consistent state or a conflict.</summary>
    public async Task<Result<AccountsSnapshot>> LoadAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var version = await ledger.GetVersionAsync(AccountsLedger.Name, cancellationToken).ConfigureAwait(false);
            var accounts = await store.GetAccountsAsync(cancellationToken).ConfigureAwait(false);
            var journal = await store.GetJournalAsync(cancellationToken).ConfigureAwait(false);

            if (await ledger.GetVersionAsync(AccountsLedger.Name, cancellationToken).ConfigureAwait(false) == version)
            {
                return Result.Ok(new AccountsSnapshot(version, accounts, journal));
            }
        }

        return Result.Fail<AccountsSnapshot>(AppError.Conflict(ErrorCodes.ConcurrencyConflict));
    }
}

/// <summary>The Accounts state for one owner, as read by <see cref="AccountsStateLoader"/>: all documents from one point in time.</summary>
/// <param name="Version">The ledger version the documents belong to; the expected version of a commit.</param>
/// <param name="Accounts">All of the owner's accounts, archived ones included.</param>
/// <param name="Journal">The owner's Accounts journal, in replay order.</param>
public sealed record AccountsSnapshot(long Version, IReadOnlyList<Account> Accounts, IReadOnlyList<AccountsJournalEntry> Journal) : IJournalWriteState<AccountsJournalEntry>
{
    private AccountsState? state;

    /// <summary>The state from replaying <see cref="Journal"/> (every reversal applied, whatever its date); replayed on first use and kept.</summary>
    public AccountsState State => state ??= AccountsState.Replay(Journal);

    /// <summary>The owner's account with <paramref name="id"/>, or <c>null</c>.</summary>
    public Account? FindAccount(Guid id) => Accounts.FirstOrDefault(account => account.Id == id);

    /// <summary>The owner's entry with <paramref name="id"/>, or <c>null</c>.</summary>
    public AccountsJournalEntry? FindEntry(Guid id) => Journal.FirstOrDefault(entry => entry.Id == id);

    /// <summary>The owner's entries with <paramref name="groupId"/> (written by one command, plan 1b B15), possibly none.</summary>
    public IReadOnlyList<AccountsJournalEntry> FindGroup(Guid groupId) => [.. Journal.Where(entry => entry.GroupId == groupId)];

    /// <inheritdoc />
    public int GroupSize(Guid groupId) => FindGroup(groupId).Count;
}
