using FinTrack.Accounts.Application;
using FinTrack.Accounts.Application.Accounts;
using FinTrack.Accounts.Application.Journal;
using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Shared.Infrastructure.Ledger;
using FinTrack.Shared.Infrastructure.Mongo;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FinTrack.Accounts.Infrastructure;

/// <summary>Registers the Accounts context.</summary>
public static class AccountsServiceCollectionExtensions
{
    /// <summary>
    /// Registers Accounts: the storage mapping, its ledger <c>accounts</c> and collections, its index, the store, and the Application
    /// services (state loader, journal writer, validators). Handlers are registered by the mediator's source generator in the host, which
    /// also provides the <c>ISender</c> the handlers ask Budget's <c>GetOwnerSettings</c> through. Needs the shared MongoDB setup and ledger
    /// (<c>AddFinTrackMongo</c>, <c>AddMongoLedger</c>) and an <c>IClock</c>.
    /// </summary>
    /// <remarks>
    /// The Application services are registered here because Application may not reference the dependency-injection package (architecture
    /// guard); Infrastructure references Application anyway.
    /// </remarks>
    public static IServiceCollection AddAccounts(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        AccountsMongoMapping.Register();

        services.AddLedgerDocuments(new LedgerDocuments(AccountsLedger.Name)
            .Mutable<Account>(AccountsCollections.Accounts)
            .AppendOnly<AccountsJournalEntry>(AccountsCollections.Journal));
        services.AddMongoIndexInitializer<AccountsIndexInitializer>();

        services.TryAddScoped<IAccountsStore, MongoAccountsStore>();
        services.TryAddScoped<AccountsStateLoader>();
        services.TryAddScoped<AccountsJournalWriter>();

        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<CreateAccount>, CreateAccountValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<RenameAccount>, RenameAccountValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<SetAccountPurpose>, SetAccountPurposeValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<RecordAccountBalances>, RecordAccountBalancesValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<ReverseBalanceObservation>, ReverseBalanceObservationValidator>());

        return services;
    }
}
