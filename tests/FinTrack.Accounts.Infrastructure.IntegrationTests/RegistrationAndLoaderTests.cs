using FinTrack.Accounts.Application;
using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Tests.Common;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace FinTrack.Accounts.Infrastructure.IntegrationTests;

/// <summary>
/// <see cref="AccountsServiceCollectionExtensions.AddAccounts"/> registers every validator of the Accounts application (a validator not
/// registered silently does not run), and <see cref="AccountsStateLoader"/> against MongoDB reads again when a real commit lands between
/// its reads (ARCHITECTURE 2.3, rule 7).
/// </summary>
public sealed class RegistrationAndLoaderTests(AccountsFixture fixture)
{
    private static readonly DateOnly Day = new(2026, 1, 15);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public void EveryValidatorOfTheAccountsApplication_IsRegistered()
    {
        using var scope = fixture.Services.CreateScope();
        var validators = typeof(AccountsStateLoader).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && type.GetInterfaces().Any(contract => contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IValidator<>)))
            .ToList();

        validators.Count.ShouldBe(5);
        foreach (var validator in validators)
        {
            var message = validator.GetInterfaces().Single(contract => contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IValidator<>)).GetGenericArguments()[0];
            var registered = scope.ServiceProvider.GetServices(typeof(IValidator<>).MakeGenericType(message));
            registered.ShouldContain(instance => instance!.GetType() == validator, $"{validator.Name} is not registered");
        }
    }

    [Fact]
    public async Task ACommitBetweenTheReads_IsDetected_AndTheStateIsReadAgain()
    {
        var owner = AccountsFixture.NewOwner();
        var account = Account.Create(AccountId.From(Guid.CreateVersion7()), owner, "Main bank", Currency.Pln, AccountKind.Bank, [], AccountPurpose.Savings).Value;
        var observed = BalanceObserved.Create(JournalEntryId.From(Guid.CreateVersion7()), owner, account, Money.From(40m, Currency.Pln), Day, Day, EntryInfo.None, FakeClock.DefaultStart).Value;

        await using var scope = fixture.ScopeFor(owner);
        var ledger = scope.ServiceProvider.GetRequiredService<ILedger>();
        var store = new CommitAfterJournalRead(scope.ServiceProvider.GetRequiredService<IAccountsStore>(), async () =>
            (await ledger.CommitAsync(new LedgerCommit(AccountsLedger.Name, 0, saves: [account], appends: [observed]), Cancellation)).IsSuccess.ShouldBeTrue());

        var snapshot = (await new AccountsStateLoader(ledger, store).LoadAsync(Cancellation)).Value;

        // The first read saw neither; the version changed after it, so the loader read again and saw both.
        store.JournalReads.ShouldBe(2);
        snapshot.Version.ShouldBe(1);
        snapshot.Accounts.ShouldHaveSingleItem().Id.ShouldBe(account.Id);
        snapshot.State.AccountBalanceOn(account.AccountId, Day)!.Balance.ShouldBe(Money.From(40m, Currency.Pln));
    }

    // The real store, with one commit by "another request" right after its first journal read.
    private sealed class CommitAfterJournalRead(IAccountsStore inner, Func<Task> commit) : IAccountsStore
    {
        public int JournalReads { get; private set; }

        public Task<IReadOnlyList<Account>> GetAccountsAsync(CancellationToken cancellationToken) => inner.GetAccountsAsync(cancellationToken);

        public async Task<IReadOnlyList<AccountsJournalEntry>> GetJournalAsync(CancellationToken cancellationToken)
        {
            var journal = await inner.GetJournalAsync(cancellationToken);
            if (++JournalReads == 1)
            {
                await commit();
            }

            return journal;
        }
    }
}
