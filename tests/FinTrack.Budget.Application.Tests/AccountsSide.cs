using System.Reflection;
using FinTrack.Accounts.Application;
using FinTrack.Accounts.Application.Accounts;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Budget.Application.Settings;
using FinTrack.Budget.Contracts.V1.Settings;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Persistence;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;
using FluentResults;
using Mediator;

namespace FinTrack.Budget.Application.Tests;

/// <summary>
/// The Accounts context beside Budget in these tests (plan 2 step 17, C22). It holds one owner's accounts and Accounts journal in memory and
/// acts as Accounts' ledger and store, so the real Accounts handlers run against it unchanged: a commit needs the expected version, an ID
/// that exists already is a conflict, an account is stored with the next version and replaced only when the version it was read with still
/// matches, and the journal is read in replay order (as <c>InMemoryAccounts</c> in the Accounts tests does).
/// </summary>
/// <remarks>
/// It is also the mediator for the questions that cross the contexts, answered by the real handlers (<see cref="GetAccounts"/>, Budget's home accounts, step 20, is logged as <c>accounts</c>):
/// <see cref="GetAccountBalancesOn"/> (Budget's reconciliation) by Accounts' handler on this store, logged as <c>balances</c> with the day
/// asked; and <see cref="GetOwnerSettings"/> (Accounts' "today") by Budget's handler on the loader given, when one is. Any other message is a
/// bug in the test and throws. <see cref="Failure"/> makes <see cref="GetAccountBalancesOn"/> fail instead (for example a conflict of
/// Accounts' loader).
/// </remarks>
internal sealed class AccountsSide(CallLog? log = null, Func<BudgetStateLoader>? budget = null) : ILedger, IAccountsStore, ISender
{
    private readonly List<Account> accounts = [];
    private readonly List<AccountsJournalEntry> journal = [];

    public long Version { get; private set; }

    public IReadOnlyList<Account> Accounts => accounts;

    public IReadOnlyList<AccountsJournalEntry> Journal => journal;

    /// <summary>Every commit accepted, in order.</summary>
    public List<LedgerCommit> Commits { get; } = [];

    /// <summary>The day of every <see cref="GetAccountBalancesOn"/> asked, in order.</summary>
    public List<DateOnly> AskedOn { get; } = [];

    /// <summary>When set, the answer to <see cref="GetAccountBalancesOn"/> instead of the balances.</summary>
    public IError? Failure { get; set; }

    /// <summary>Stores an account as the database returns it, without the write path (for the read tests).</summary>
    public Account Store(Account account)
    {
        accounts.Add(account);
        return account;
    }

    /// <summary>Stores an entry as the database returns it, without the write path (for the read tests).</summary>
    public T Store<T>(T entry)
        where T : AccountsJournalEntry
    {
        journal.Add(entry);
        return entry;
    }

    public Task<long> GetVersionAsync(LedgerName ledger, CancellationToken cancellationToken) => Task.FromResult(Version);

    public Task<Result<LedgerCommitted>> CommitAsync(LedgerCommit commit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(commit);
        if (commit.Ledger != AccountsLedger.Name)
        {
            throw new InvalidOperationException($"A commit to the ledger {commit.Ledger} reached the Accounts side.");
        }

        var reusedId = commit.Appends.Any(entry => journal.Exists(stored => stored.Id == entry.Id))
            || commit.Saves.Any(document => document.Version == 0 && accounts.Exists(account => account.Id == document.Id));
        var staleReplace = commit.Saves.Any(document => document.Version > 0 && accounts.Find(account => account.Id == document.Id)?.Version != document.Version);
        if (commit.ExpectedVersion != Version || reusedId || staleReplace)
        {
            return Task.FromResult(Result.Fail<LedgerCommitted>(AppError.Conflict(ErrorCodes.ConcurrencyConflict)));
        }

        journal.AddRange(commit.Appends.Cast<AccountsJournalEntry>());
        foreach (var document in commit.Saves)
        {
            var account = document as Account ?? throw new InvalidOperationException($"Unexpected document {document.GetType().Name}.");
            var position = accounts.FindIndex(stored => stored.Id == account.Id);
            var stamped = NextVersion(account);
            if (position < 0)
            {
                accounts.Add(stamped);
            }
            else
            {
                accounts[position] = stamped;
            }
        }

        Commits.Add(commit);
        Version++;
        return Task.FromResult(Result.Ok(new LedgerCommitted(Version, AlreadyHandled: false)));
    }

    public Task<IReadOnlyList<Account>> GetAccountsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Account>>([.. accounts]);

    public Task<IReadOnlyList<AccountsJournalEntry>> GetJournalAsync(CancellationToken cancellationToken) => Task.FromResult(ReplayOrder.Sort(journal));

    public async ValueTask<TResponse> Send<TResponse>(IQuery<TResponse> query, CancellationToken cancellationToken = default)
    {
        object answer;
        switch (query)
        {
            case GetAccountBalancesOn balances:
                log?.Calls.Add("balances");
                AskedOn.Add(balances.AsOf);
                answer = Failure is { } failure
                    ? Result.Fail<IReadOnlyList<AccountBalanceOnDto>>(failure)
                    : await new GetAccountBalancesOnHandler(new AccountsStateLoader(this, this)).Handle(balances, cancellationToken).ConfigureAwait(false);
                break;
            case GetAccounts accountsQuery:
                log?.Calls.Add("accounts");
                answer = Failure is { } listFailure
                    ? Result.Fail<IReadOnlyList<AccountDto>>(listFailure)
                    : await new GetAccountsHandler(new AccountsStateLoader(this, this), this, new FakeClock()).Handle(accountsQuery, cancellationToken).ConfigureAwait(false);
                break;
            case GetOwnerSettings settings when budget is not null:
                answer = await new GetOwnerSettingsHandler(budget()).Handle(settings, cancellationToken).ConfigureAwait(false);
                break;
            default:
                throw Unexpected(query);
        }

        return (TResponse)answer;
    }

    public ValueTask<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default) => throw Unexpected(request);

    public ValueTask<TResponse> Send<TResponse>(ICommand<TResponse> command, CancellationToken cancellationToken = default) => throw Unexpected(command);

    public ValueTask<object?> Send(object message, CancellationToken cancellationToken = default) => throw Unexpected(message);

    public IAsyncEnumerable<TResponse> CreateStream<TResponse>(IStreamQuery<TResponse> query, CancellationToken cancellationToken = default) => throw Unexpected(query);

    public IAsyncEnumerable<TResponse> CreateStream<TResponse>(IStreamRequest<TResponse> request, CancellationToken cancellationToken = default) => throw Unexpected(request);

    public IAsyncEnumerable<TResponse> CreateStream<TResponse>(IStreamCommand<TResponse> command, CancellationToken cancellationToken = default) => throw Unexpected(command);

    public IAsyncEnumerable<object?> CreateStream(object message, CancellationToken cancellationToken = default) => throw Unexpected(message);

    private static InvalidOperationException Unexpected(object? message) =>
        new($"The Accounts side answers GetAccountBalancesOn, GetAccounts and GetOwnerSettings only, not {message?.GetType().Name}.");

    // The real store writes version + 1 and the read returns it; the domain objects themselves never change, so the copy is made through
    // the private constructor, as the database mapping does.
    private static T NextVersion<T>(T document)
        where T : class, IMutableDocument
    {
        var constructor = typeof(T).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        var arguments = constructor.GetParameters()
            .Select(parameter => parameter.Name == "version"
                ? document.Version + 1
                : typeof(T).GetProperties().Single(property => string.Equals(property.Name, parameter.Name, StringComparison.OrdinalIgnoreCase)).GetValue(document))
            .ToArray();
        return (T)constructor.Invoke(arguments);
    }
}

/// <summary>Builds Accounts' accounts as the database returns them (through the private constructor, as the mapping does).</summary>
internal static class StoredAccounts
{
    public static Account Of(
        Guid id,
        string name,
        Currency currency,
        FinTrack.Accounts.Domain.Accounts.AccountKind kind = FinTrack.Accounts.Domain.Accounts.AccountKind.Bank,
        FinTrack.Accounts.Domain.Accounts.AccountStatus status = FinTrack.Accounts.Domain.Accounts.AccountStatus.Active,
        long version = 1,
        FinTrack.Accounts.Domain.Accounts.AccountPurpose purpose = FinTrack.Accounts.Domain.Accounts.AccountPurpose.Savings)
    {
        var constructor = typeof(Account).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        return (Account)constructor.Invoke(
            [id, FakeOwnerContext.Owner, Account.CurrentSchemaVersion, version, FakeClock.DefaultStart, FakeClock.DefaultStart, name, currency, kind, status, purpose]);
    }
}
