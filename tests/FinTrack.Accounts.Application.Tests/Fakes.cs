using System.Reflection;
using FinTrack.Accounts.Domain;
using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Budget.Contracts.V1.Settings;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Persistence;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;
using FluentResults;
using Mediator;

namespace FinTrack.Accounts.Application.Tests;

/// <summary>The order in which a handler touched its dependencies.</summary>
internal sealed class CallLog
{
    public List<string> Calls { get; } = [];
}

/// <summary>An in-memory ledger: a version, the commits it received, and an optional conflict.</summary>
internal sealed class FakeLedger(CallLog log) : ILedger
{
    public long Version { get; set; }

    public List<LedgerCommit> Commits { get; } = [];

    public Task<long> GetVersionAsync(LedgerName ledger, CancellationToken cancellationToken)
    {
        log.Calls.Add("version");
        return Task.FromResult(Version);
    }

    public Task<Result<LedgerCommitted>> CommitAsync(LedgerCommit commit, CancellationToken cancellationToken)
    {
        log.Calls.Add("commit");

        if (commit.ExpectedVersion != Version)
        {
            return Task.FromResult(Result.Fail<LedgerCommitted>(AppError.Conflict(ErrorCodes.ConcurrencyConflict)));
        }

        Commits.Add(commit);
        Version++;
        return Task.FromResult(Result.Ok(new LedgerCommitted(Version, AlreadyHandled: false)));
    }
}

/// <summary>An in-memory Accounts store.</summary>
internal sealed class FakeAccountsStore(CallLog log) : IAccountsStore
{
    public List<Account> Accounts { get; } = [];

    public List<AccountsJournalEntry> Journal { get; } = [];

    /// <summary>Runs after the journal is read: a test can make a commit "land" between the reads.</summary>
    public Action? AfterJournalRead { get; set; }

    public Task<IReadOnlyList<Account>> GetAccountsAsync(CancellationToken cancellationToken)
    {
        log.Calls.Add("accounts");
        return Task.FromResult<IReadOnlyList<Account>>([.. Accounts]);
    }

    public Task<IReadOnlyList<AccountsJournalEntry>> GetJournalAsync(CancellationToken cancellationToken)
    {
        log.Calls.Add("journal");
        IReadOnlyList<AccountsJournalEntry> journal = [.. Journal];
        AfterJournalRead?.Invoke();
        return Task.FromResult(journal);
    }
}

internal sealed class FakeOwnerContext(OwnerId? owner = null) : IOwnerContext
{
    public static readonly OwnerId Owner = OwnerId.From(Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"));

    public OwnerId OwnerId { get; } = owner ?? Owner;
}

/// <summary>
/// Answers Budget's <see cref="GetOwnerSettings"/> only (plan 2 step 16, decided point 3): the settings set here, or Budget's
/// <c>settings.not_found</c> when there are none, or a given failure; every other message is a bug in the test and throws. Each question
/// is logged as <c>settings</c>.
/// </summary>
internal sealed class FakeOwnerSettingsSender(CallLog? log = null) : ISender
{
    /// <summary>Warsaw, so "today" at <see cref="FakeClock.DefaultStart"/> is 2026-01-15.</summary>
    public static readonly OwnerSettingsDto Warsaw = new(Currency.Pln, "Europe/Warsaw", "pl-PL");

    public OwnerSettingsDto? Settings { get; set; } = Warsaw;

    /// <summary>When set, the answer instead of the settings (for example a conflict of Budget's loader).</summary>
    public IError? Failure { get; set; }

    public ValueTask<TResponse> Send<TResponse>(IQuery<TResponse> query, CancellationToken cancellationToken = default)
    {
        if (query is not GetOwnerSettings)
        {
            throw new InvalidOperationException($"The fake sender answers GetOwnerSettings only, not {query?.GetType().Name}.");
        }

        log?.Calls.Add("settings");
        object answer = Failure is { } failure ? Result.Fail<OwnerSettingsDto>(failure)
            : Settings is { } settings ? Result.Ok(settings)
            : Result.Fail<OwnerSettingsDto>(AppError.NotFound(AccountsErrorCodes.SettingsNotFound));
        return ValueTask.FromResult((TResponse)answer);
    }

    public ValueTask<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default) => throw Unexpected(request);

    public ValueTask<TResponse> Send<TResponse>(ICommand<TResponse> command, CancellationToken cancellationToken = default) => throw Unexpected(command);

    public ValueTask<object?> Send(object message, CancellationToken cancellationToken = default) => throw Unexpected(message);

    public IAsyncEnumerable<TResponse> CreateStream<TResponse>(IStreamQuery<TResponse> query, CancellationToken cancellationToken = default) => throw Unexpected(query);

    public IAsyncEnumerable<TResponse> CreateStream<TResponse>(IStreamRequest<TResponse> request, CancellationToken cancellationToken = default) => throw Unexpected(request);

    public IAsyncEnumerable<TResponse> CreateStream<TResponse>(IStreamCommand<TResponse> command, CancellationToken cancellationToken = default) => throw Unexpected(command);

    public IAsyncEnumerable<object?> CreateStream(object message, CancellationToken cancellationToken = default) => throw Unexpected(message);

    private static InvalidOperationException Unexpected(object? message) =>
        new($"The fake sender answers GetOwnerSettings only, not {message?.GetType().Name}.");
}

/// <summary>Builds accounts as the database returns them (through the private constructor, as the mapping does).</summary>
internal static class StoredAccounts
{
    public static Account Of(Guid id, string name, Currency currency, AccountKind kind = AccountKind.Bank, AccountStatus status = AccountStatus.Active, long version = 1, AccountPurpose purpose = AccountPurpose.Savings, DateTimeOffset? createdAt = null)
    {
        var constructor = typeof(Account).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        return (Account)constructor.Invoke(
            [id, FakeOwnerContext.Owner, Account.CurrentSchemaVersion, version, createdAt ?? FakeClock.DefaultStart, FakeClock.DefaultStart, name, currency, kind, status, purpose]);
    }
}
