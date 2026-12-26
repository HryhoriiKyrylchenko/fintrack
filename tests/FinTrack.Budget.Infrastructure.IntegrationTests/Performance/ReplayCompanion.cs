using System.Globalization;
using FinTrack.Accounts.Application;
using FinTrack.Accounts.Application.Accounts;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Accounts.Infrastructure;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Settings;
using FinTrack.Budget.Contracts.V1.Settings;
using FinTrack.Shared.Infrastructure.Fx;
using FinTrack.Shared.Infrastructure.Ledger;
using FinTrack.Shared.Infrastructure.Mongo;
using FinTrack.Shared.Infrastructure.Owners;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FinTrack.Budget.Infrastructure.IntegrationTests.Performance;

/// <summary>
/// What the replay timing needs beyond Budget (plan 2 step 32): a second container on the database of the test's own
/// <see cref="BudgetFixture"/> (so the existing timings keep their composition) with Budget and Accounts registered as the Api registers them,
/// the same fake clock, the real <see cref="FrankfurterFxRateProvider"/> reading rate sets stored beforehand, and a stand-in for the host's
/// mediator that answers the three questions the contexts ask each other. The provider's HTTP client fails on any request and counts it, so
/// a network call cannot pass unnoticed. A test project is not a context, so it may reference both contexts.
/// </summary>
internal sealed class ReplayCompanion : IAsyncDisposable
{
    private const string DefaultConnectionString = "mongodb://localhost:27017/?replicaSet=rs0";

    private readonly ServiceProvider services;
    private readonly FakeClock clock;
    private readonly ForbiddenHandler http = new();

    public ReplayCompanion(BudgetFixture budget)
    {
        ArgumentNullException.ThrowIfNull(budget);

        clock = (FakeClock)budget.Services.GetRequiredService<IClock>();
        var connectionString = Environment.GetEnvironmentVariable("FINTRACK_TEST_MONGO") is { Length: > 0 } configured
            ? configured
            : DefaultConnectionString;

        var collection = new ServiceCollection()
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .AddSingleton<IClock>(clock)
            .AddFinTrackMongo(options =>
            {
                options.ConnectionString = connectionString;
                options.DatabaseName = budget.DatabaseName;
            })
            .AddMongoLedger()
            .AddBudget()
            .AddAccounts()
            .AddScoped<ISender, ReplaySender>();

        collection.AddSingleton(provider => new ReferenceCollection<FxRateSet>(provider.GetRequiredService<IMongoDatabase>(), FxRateSet.CollectionName));
        collection.AddSingleton(provider => new ReferenceCollection<FxRateRange>(provider.GetRequiredService<IMongoDatabase>(), FxRateRange.CollectionName));
        collection.AddSingleton<IFxRateProvider>(provider => new FrankfurterFxRateProvider(
            new HttpClient(http) { BaseAddress = new Uri("https://fx.invalid/v1/") },
            provider.GetRequiredService<ReferenceCollection<FxRateSet>>(),
            provider.GetRequiredService<ReferenceCollection<FxRateRange>>(),
            provider.GetRequiredService<IClock>(),
            provider.GetRequiredService<ILogger<FrankfurterFxRateProvider>>()));

        services = collection.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    /// <summary>How many HTTP requests the FX provider tried to make; must stay zero.</summary>
    public int NetworkCalls => http.Calls;

    public ServiceProvider Services => services;

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await services.GetRequiredService<MongoIndexRunner>().EnsureCreatedAsync(cancellationToken);

        // The unique (base, date) index the Api's index runner creates for ref_fx_rates (its initializer is internal to Shared.Infrastructure).
        await services.GetRequiredService<IMongoDatabase>().GetCollection<BsonDocument>(FxRateSet.CollectionName).Indexes.CreateOneAsync(
            new CreateIndexModel<BsonDocument>(
                new BsonDocument { { "base", 1 }, { "date", 1 } },
                new CreateIndexOptions { Unique = true, Name = "base_date_unique" }),
            cancellationToken: cancellationToken);
    }

    public AsyncServiceScope ScopeFor(OwnerId owner)
    {
        var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ScopedOwnerContext>().Set(owner);
        return scope;
    }

    /// <summary>
    /// Stores one rate set for every calendar day from <paramref name="first"/> through <paramref name="last"/> (weekends included, so every
    /// month end is a set of its own), EUR to PLN around 4.2 with a small invented drift. Every set was fetched at the clock's current instant.
    /// </summary>
    public async Task StoreRatesAsync(DateOnly first, DateOnly last, CancellationToken cancellationToken)
    {
        var rates = services.GetRequiredService<ReferenceCollection<FxRateSet>>();
        var fetchedAt = clock.UtcNow;
        var sets = new List<FxRateSet>();
        var random = new Random(20261226);
        var rate = 4.2000m;
        for (var day = first; day <= last; day = day.AddDays(1))
        {
            rate = Math.Round(Math.Clamp(rate + (random.Next(-30, 31) / 10_000m), 3.9m, 4.6m), 4);
            sets.Add(new FxRateSet(
                Guid.CreateVersion7(fetchedAt),
                FxRateSet.CurrentSchemaVersion,
                Currency.Eur,
                day,
                new Dictionary<string, decimal> { ["PLN"] = rate },
                fetchedAt));
        }

        static FilterDefinition<FxRateSet> KeyOf(FxRateSet set) =>
            new BsonDocument { { "base", set.Base.Code }, { "date", set.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) } };

        await rates.InsertMissingAsync(sets, KeyOf, cancellationToken);
    }

    /// <summary>
    /// Four accounts with home-account groups, then one observation of every balance on the 15th of every month of the history (about one
    /// commit a month, written through the real Accounts handlers): Bank A is home of Cushion and Rent, Bank B and the wallet (a spending account)
    /// of Food, Bank B also of Travel and Car, the euro account of both euro buckets. Amounts are invented and drift away from the buckets, so
    /// the reconciliation has differences to propose adjustments for. The clock is moved month by month and put back at the end.
    /// </summary>
    public async Task<AccountsHistory> GenerateAccountsAsync(OwnerId owner, IReadOnlyDictionary<string, Guid> bucketIds, YearMonth first, int months, CancellationToken cancellationToken)
    {
        var restore = clock.UtcNow;
        var random = new Random(20261227);
        var commands = 0;

        var bankA = Guid.CreateVersion7();
        var bankB = Guid.CreateVersion7();
        var wallet = Guid.CreateVersion7();
        var euro = Guid.CreateVersion7();

        clock.Set(new DateTimeOffset(first.Year, first.Month, 1, 8, 0, 0, TimeSpan.Zero));
        await SendAsync<CreateAccountHandler, CreateAccount>(owner, new CreateAccount(bankA, "Bank A", Currency.Pln, AccountKind.Bank), cancellationToken);
        await SendAsync<CreateAccountHandler, CreateAccount>(owner, new CreateAccount(bankB, "Bank B", Currency.Pln, AccountKind.Bank), cancellationToken);
        await SendAsync<CreateAccountHandler, CreateAccount>(owner, new CreateAccount(wallet, "Wallet", Currency.Pln, AccountKind.Cash, AccountPurpose.Spending), cancellationToken);
        await SendAsync<CreateAccountHandler, CreateAccount>(owner, new CreateAccount(euro, "Euro account", Currency.Eur, AccountKind.Bank), cancellationToken);
        commands += 4;

        foreach (var (bucket, accounts) in new (string, Guid[])[]
        {
            ("Cushion", [bankA]),
            ("Rent", [bankA]),
            ("Food", [bankB, wallet]),
            ("Travel", [bankB]),
            ("Car", [bankB]),
            ("EurSavings", [euro]),
            ("EurTravel", [euro]),
        })
        {
            await SendAsync<SetBucketHomeAccountsHandler, SetBucketHomeAccounts>(owner, new SetBucketHomeAccounts(bucketIds[bucket], accounts), cancellationToken);
            commands++;
        }

        for (var month = 0; month < months; month++)
        {
            var current = first.AddMonths(month);
            clock.Set(new DateTimeOffset(current.Year, current.Month, 15, 9, 0, 0, TimeSpan.Zero));
            var day = new DateOnly(current.Year, current.Month, 15);
            AccountBalanceLine Line(Guid account, Currency currency, decimal baseAmount, decimal perMonth, int noise) =>
                new(Guid.CreateVersion7(), account, Money.From(baseAmount + (perMonth * month) + random.Next(-noise, noise + 1), currency));

            await SendAsync<RecordAccountBalancesHandler, RecordAccountBalances>(
                owner,
                new RecordAccountBalances(
                    Guid.CreateVersion7(),
                    day,
                    null,
                    [],
                    [
                        Line(bankA, Currency.Pln, 21_000m, 700m, 300),
                        Line(bankB, Currency.Pln, 4_000m, 150m, 400),
                        Line(wallet, Currency.Pln, 300m, 0m, 100),
                        Line(euro, Currency.Eur, 6_000m, 120m, 150),
                    ]),
                cancellationToken);
            commands++;
        }

        clock.Set(restore);
        return new AccountsHistory(commands);
    }

    /// <summary>The entries of the Accounts ledger as the loader reads them: count per type and the number of accounts.</summary>
    public async Task<(int Accounts, int Entries, string PerType)> CountAccountsAsync(OwnerId owner, CancellationToken cancellationToken)
    {
        await using var scope = ScopeFor(owner);
        var snapshot = (await scope.ServiceProvider.GetRequiredService<AccountsStateLoader>().LoadAsync(cancellationToken)).Value;
        var perType = string.Join(", ", snapshot.Journal.GroupBy(entry => entry.GetType().Name).OrderBy(group => group.Key).Select(group => $"{group.Key} {group.Count()}"));
        return (snapshot.Accounts.Count, snapshot.Journal.Count, perType);
    }

    public async ValueTask DisposeAsync()
    {
        await services.DisposeAsync();
        http.Dispose();
    }

    private async Task SendAsync<THandler, TCommand>(OwnerId owner, TCommand command, CancellationToken cancellationToken)
        where THandler : ICommandHandler<TCommand, FluentResults.Result>
        where TCommand : ICommand<FluentResults.Result>
    {
        clock.Advance(TimeSpan.FromSeconds(1));
        await using var scope = ScopeFor(owner);
        var result = await ActivatorUtilities.CreateInstance<THandler>(scope.ServiceProvider).Handle(command, cancellationToken);
        result.IsSuccess.ShouldBeTrue($"{typeof(TCommand).Name} was refused: {string.Join("; ", result.Errors.Select(error => error is FinTrack.Shared.Kernel.Results.AppError app ? app.Code : error.Message))}");
    }

    internal sealed record AccountsHistory(int Commands);

    /// <summary>Every request fails: the rates must all be stored beforehand.</summary>
    private sealed class ForbiddenHandler : HttpMessageHandler
    {
        private int calls;

        public int Calls => Volatile.Read(ref calls);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref calls);
            throw new InvalidOperationException($"The replay timing made a network call: {request.RequestUri}");
        }
    }

    /// <summary>The stand-in for the host's mediator: the questions Budget and Accounts ask each other, answered by the real handlers.</summary>
    private sealed class ReplaySender(IServiceProvider provider) : ISender
    {
        public async ValueTask<TResponse> Send<TResponse>(IQuery<TResponse> query, CancellationToken cancellationToken = default)
        {
            object answer = query switch
            {
                GetOwnerSettings settings => await ActivatorUtilities.CreateInstance<GetOwnerSettingsHandler>(provider).Handle(settings, cancellationToken),
                GetAccountBalancesOn balances => await ActivatorUtilities.CreateInstance<GetAccountBalancesOnHandler>(provider).Handle(balances, cancellationToken),
                GetAccounts accounts => await ActivatorUtilities.CreateInstance<GetAccountsHandler>(provider).Handle(accounts, cancellationToken),
                _ => throw Unexpected(query),
            };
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
            new($"The replay sender answers GetOwnerSettings, GetAccountBalancesOn and GetAccounts only, not {message?.GetType().Name}.");
    }
}
