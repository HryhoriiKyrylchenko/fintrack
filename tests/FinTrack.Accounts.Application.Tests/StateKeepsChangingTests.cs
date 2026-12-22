using FinTrack.Accounts.Application.Accounts;
using FinTrack.Accounts.Application.Journal;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;
using FluentResults;
using Mediator;

namespace FinTrack.Accounts.Application.Tests;

/// <summary>
/// When other commits keep landing while the state is read, <see cref="AccountsStateLoader"/> gives up with <c>concurrency.conflict</c>
/// (ARCHITECTURE 2.3). Every Accounts handler must pass that on as it is (a command is then retried by the pipeline, a query answers 409)
/// and write nothing, instead of reading a state that does not exist.
/// </summary>
public class StateKeepsChangingTests
{
    private readonly CallLog log = new();
    private readonly FakeLedger ledger;
    private readonly FakeAccountsStore store;
    private readonly FakeClock clock = new();

    public StateKeepsChangingTests()
    {
        ledger = new FakeLedger(log);
        store = new FakeAccountsStore(log);

        // A commit lands after every read of the journal, so no two version readings ever agree.
        store.AfterJournalRead = () => ledger.Version++;
    }

    public static TheoryData<string> Handlers =>
    [
        "GetAccounts", "GetAccountBalanceHistory", "GetAccountBalancesOn",
        "CreateAccount", "RenameAccount", "SetAccountPurpose", "ArchiveAccount", "UnarchiveAccount", "RecordAccountBalances", "ReverseBalanceObservation",
    ];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Handlers))]
    public async Task Handler_ReportsTheConflict_AndWritesNothing(string handler)
    {
        var result = await RunAsync(handler);

        result.ShouldFailWith(ErrorCodes.ConcurrencyConflict, ErrorKind.Conflict);
        ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public void EveryHandlerOfTheApplication_IsCovered()
    {
        var handlers = typeof(AssemblyMarker).Assembly.GetTypes()
            .Where(type => type.GetInterfaces().Any(contract => contract.IsGenericType
                && (contract.GetGenericTypeDefinition() == typeof(ICommandHandler<,>) || contract.GetGenericTypeDefinition() == typeof(IQueryHandler<,>))))
            .Select(type => type.Name[..^"Handler".Length])
            .Order(StringComparer.Ordinal);

        handlers.ShouldBe(Handlers.Select(row => row.Data).Order(StringComparer.Ordinal));
    }

    private async Task<IResultBase> RunAsync(string handler)
    {
        var loader = new AccountsStateLoader(ledger, store);
        var owner = new FakeOwnerContext();
        var settings = new FakeOwnerSettingsSender();
        var writer = new AccountsJournalWriter(loader, ledger, owner, clock, settings);
        var today = new DateOnly(2026, 1, 15);

        return handler switch
        {
            "GetAccounts" => await new GetAccountsHandler(loader, settings, clock).Handle(new GetAccounts(), Cancellation),
            "GetAccountBalanceHistory" => await new GetAccountBalanceHistoryHandler(loader).Handle(new GetAccountBalanceHistory(Guid.CreateVersion7()), Cancellation),
            "GetAccountBalancesOn" => await new GetAccountBalancesOnHandler(loader).Handle(new GetAccountBalancesOn(today), Cancellation),
            "CreateAccount" => await new CreateAccountHandler(loader, ledger, owner).Handle(
                new CreateAccount(Guid.CreateVersion7(), "Main bank", Currency.Pln, AccountKind.Bank), Cancellation),
            "RenameAccount" => await new RenameAccountHandler(loader, ledger).Handle(new RenameAccount(Guid.CreateVersion7(), "Wallet"), Cancellation),
            "SetAccountPurpose" => await new SetAccountPurposeHandler(loader, ledger).Handle(new SetAccountPurpose(Guid.CreateVersion7(), AccountPurpose.Spending), Cancellation),
            "ArchiveAccount" => await new ArchiveAccountHandler(loader, ledger, settings, clock).Handle(new ArchiveAccount(Guid.CreateVersion7()), Cancellation),
            "UnarchiveAccount" => await new UnarchiveAccountHandler(loader, ledger).Handle(new UnarchiveAccount(Guid.CreateVersion7()), Cancellation),
            "RecordAccountBalances" => await new RecordAccountBalancesHandler(writer).Handle(
                new RecordAccountBalances(null, today, null, [], [new(Guid.CreateVersion7(), Guid.CreateVersion7(), Money.From(10m, Currency.Pln))]), Cancellation),
            "ReverseBalanceObservation" => await new ReverseBalanceObservationHandler(writer).Handle(
                new ReverseBalanceObservation(Guid.CreateVersion7(), Guid.CreateVersion7(), today, null, []), Cancellation),
            _ => throw new ArgumentOutOfRangeException(nameof(handler), handler, null),
        };
    }
}
