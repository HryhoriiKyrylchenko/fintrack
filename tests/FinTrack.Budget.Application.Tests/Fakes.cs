using System.Reflection;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Application.Tests.Journal;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Settings;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Persistence;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;
using FluentResults;

namespace FinTrack.Budget.Application.Tests;

/// <summary>The order in which a handler touched its dependencies.</summary>
internal sealed class CallLog
{
    public List<string> Calls { get; } = [];
}

/// <summary>An in-memory ledger: a version, the commits it received, and an optional conflict.</summary>
internal sealed class FakeLedger(CallLog log) : ILedger
{
    public long Version { get; set; }

    public bool Conflict { get; set; }

    public List<LedgerCommit> Commits { get; } = [];

    public Task<long> GetVersionAsync(LedgerName ledger, CancellationToken cancellationToken)
    {
        log.Calls.Add("version");
        return Task.FromResult(Version);
    }

    public Task<Result<LedgerCommitted>> CommitAsync(LedgerCommit commit, CancellationToken cancellationToken)
    {
        log.Calls.Add("commit");

        if (Conflict || commit.ExpectedVersion != Version)
        {
            return Task.FromResult(Result.Fail<LedgerCommitted>(AppError.Conflict(ErrorCodes.ConcurrencyConflict)));
        }

        Commits.Add(commit);
        Version++;
        return Task.FromResult(Result.Ok(new LedgerCommitted(Version, AlreadyHandled: false)));
    }
}

/// <summary>An in-memory Budget store.</summary>
internal sealed class FakeBudgetStore(CallLog log) : IBudgetStore
{
    public OwnerSettings? Settings { get; set; }

    public List<Bucket> Buckets { get; } = [];

    public Task<OwnerSettings?> GetSettingsAsync(CancellationToken cancellationToken)
    {
        log.Calls.Add("settings");
        return Task.FromResult(Settings);
    }

    public Task<IReadOnlyList<Bucket>> GetBucketsAsync(CancellationToken cancellationToken)
    {
        log.Calls.Add("buckets");
        return AnswerAsync<IReadOnlyList<Bucket>>("buckets", [.. Buckets]);
    }

    public List<JournalEntry> Journal { get; } = [];

    /// <summary>Runs after the journal, or a page of it, is read: a test can make a commit "land" between the reads.</summary>
    public Action? AfterJournalRead { get; set; }

    /// <summary>
    /// Reads that a test holds open, by their name in the log: such a read is logged when it starts and answers when its task completes, or
    /// fails with it. Every other read answers at once.
    /// </summary>
    public Dictionary<string, Task> Held { get; } = [];

    private async Task<TAnswer> AnswerAsync<TAnswer>(string call, TAnswer answer)
    {
        if (Held.TryGetValue(call, out var held))
        {
            await held.ConfigureAwait(false);
        }

        return answer;
    }

    public Task<IReadOnlyList<JournalEntry>> GetJournalAsync(CancellationToken cancellationToken)
    {
        log.Calls.Add("journal");
        IReadOnlyList<JournalEntry> journal = [.. Journal];
        AfterJournalRead?.Invoke();
        return Task.FromResult(journal);
    }

    public Task<IReadOnlyList<JournalEntry>> GetJournalPageAsync(JournalFilter filter, ReplayPosition? after, int limit, CancellationToken cancellationToken)
    {
        log.Calls.Add("journal page");
        var page = InMemoryJournal.Page(Journal, filter, after, limit);
        AfterJournalRead?.Invoke();
        return AnswerAsync("journal page", page);
    }

    public Task<IReadOnlyList<JournalEntry>> GetEntriesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        log.Calls.Add("entries");
        return AnswerAsync("entries", InMemoryJournal.Entries(Journal, ids));
    }

    public Task<IReadOnlyList<Reversal>> GetReversalsOfAsync(IReadOnlyCollection<Guid> entryIds, CancellationToken cancellationToken)
    {
        log.Calls.Add("reversals");
        return AnswerAsync("reversals", InMemoryJournal.ReversalsOf(Journal, entryIds));
    }
}

internal sealed class FakeOwnerContext : IOwnerContext
{
    public static readonly OwnerId Owner = OwnerId.From(Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"));

    public OwnerId OwnerId => Owner;
}

/// <summary>Builds buckets as the database returns them (through the private constructor, as the mapping does).</summary>
internal static class StoredBuckets
{
    public static Bucket Of(Guid id, string name, Currency currency, long version, DateTimeOffset createdAt, BucketStatus status) =>
        Of(id, name, currency, createdAt, status, BucketKind.Savings, null, BucketSystemRole.None, version);

    public static Bucket Of(
        Guid id,
        string? name,
        Currency currency,
        DateTimeOffset createdAt,
        BucketStatus status,
        BucketKind kind,
        InvestmentProfile? profile,
        BucketSystemRole role,
        long version = 1,
        IReadOnlyList<Guid>? homeAccountIds = null,
        Shared.Kernel.Time.YearMonth? targetMonth = null,
        int? priority = null)
    {
        var constructor = typeof(Bucket).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        return (Bucket)constructor.Invoke(
            [id, FakeOwnerContext.Owner, Bucket.CurrentSchemaVersion, version, createdAt, createdAt, name, currency, kind, profile, status, role, homeAccountIds, targetMonth, priority]);
    }
}

/// <summary>Builds settings as the database returns them (through the private constructor, as the mapping does).</summary>
internal static class StoredSettings
{
    public static readonly Guid Id = Guid.Parse("0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b");

    public static OwnerSettings Of(Currency currency, string timeZone, string locale, long version = 2, RemainderPolicy remainderPolicy = RemainderPolicy.Ask)
    {
        var constructor = typeof(OwnerSettings).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        return (OwnerSettings)constructor.Invoke(
            [Id, FakeOwnerContext.Owner, OwnerSettings.CurrentSchemaVersion, version, FakeClock.DefaultStart, FakeClock.DefaultStart, currency, timeZone, locale, remainderPolicy]);
    }
}

/// <summary>
/// Exchange rates from a fixed table: a pair that is not in it fails with <c>fx.rate_unavailable</c>, as
/// the real provider does when nothing is stored. Records every request. Safe for CsCheck's threads.
/// </summary>
internal sealed class FakeFxRateProvider : IFxRateProvider
{
    private readonly Dictionary<(Currency From, Currency To), FxRate> rates = [];
    private readonly List<(Currency From, Currency To)> requests = [];
    private readonly List<RatesOnCall> ratesOnCalls = [];
    private readonly Dictionary<DateOnly, (DateOnly RateDate, Dictionary<Currency, decimal> Units)> ratesOn = [];

    public IReadOnlyList<(Currency From, Currency To)> Requests
    {
        get
        {
            lock (requests)
            {
                return [.. requests];
            }
        }
    }

    public FakeFxRateProvider With(Currency from, Currency to, decimal rate, DateOnly date)
    {
        rates[(from, to)] = new FxRate(from, to, rate, date);
        return this;
    }

    public Task<Result<FxRate>> GetRateAsync(Currency from, Currency to, CancellationToken cancellationToken)
    {
        lock (requests)
        {
            requests.Add((from, to));
        }

        return Task.FromResult(rates.TryGetValue((from, to), out var rate)
            ? Result.Ok(rate)
            : Result.Fail<FxRate>(AppError.Unavailable(ErrorCodes.FxRateUnavailable)));
    }

    /// <summary>Every <c>GetRatesOnAsync</c> call, in order: the distinct dates and the distinct currencies asked in each. A second call can never hide.</summary>
    public IReadOnlyList<RatesOnCall> RatesOnCalls
    {
        get
        {
            lock (requests)
            {
                return [.. ratesOnCalls];
            }
        }
    }

    /// <summary>
    /// The rates on <paramref name="date"/>: published for <paramref name="rateDate"/>, as units of each currency per one unit of a common
    /// reference currency (the way the source quotes them; the reference itself is 1). A date that is not set up is a gap, as is one
    /// whose set lacks an asked currency (all or nothing per date).
    /// </summary>
    public FakeFxRateProvider WithRatesOn(DateOnly date, DateOnly rateDate, params (Currency Currency, decimal UnitsPerReference)[] units)
    {
        ratesOn[date] = (rateDate, units.ToDictionary(pair => pair.Currency, pair => pair.UnitsPerReference));
        return this;
    }

    /// <summary>Makes <paramref name="date"/> a gap again (the default for a date nobody set up).</summary>
    public FakeFxRateProvider WithGapOn(DateOnly date)
    {
        ratesOn.Remove(date);
        return this;
    }

    // As the real provider answers (IFxRateProvider.GetRatesOnAsync): one entry per distinct date; fewer than two distinct currencies is
    // the identity on the date itself, with no lookup; otherwise the date's set, or a gap. Every call is recorded, also an identity one.
    public Task<IReadOnlyDictionary<DateOnly, Result<FxRatesOn>>> GetRatesOnAsync(
        IReadOnlyCollection<DateOnly> dates,
        IReadOnlyCollection<Currency> currencies,
        CancellationToken cancellationToken)
    {
        var distinctDates = dates.Distinct().ToList();
        var distinctCurrencies = currencies.Distinct().ToList();
        lock (requests)
        {
            ratesOnCalls.Add(new RatesOnCall(distinctDates, distinctCurrencies));
        }

        var answer = new Dictionary<DateOnly, Result<FxRatesOn>>();
        foreach (var date in distinctDates)
        {
            if (distinctCurrencies.Count < 2)
            {
                answer[date] = Result.Ok(new FxRatesOn(date, date, distinctCurrencies.ToDictionary(currency => currency, _ => 1m)));
            }
            else if (ratesOn.TryGetValue(date, out var set) && distinctCurrencies.All(set.Units.ContainsKey))
            {
                answer[date] = Result.Ok(new FxRatesOn(date, set.RateDate, distinctCurrencies.ToDictionary(currency => currency, currency => set.Units[currency])));
            }
            else
            {
                answer[date] = Result.Fail<FxRatesOn>(AppError.Unavailable(ErrorCodes.FxRateUnavailable));
            }
        }

        return Task.FromResult<IReadOnlyDictionary<DateOnly, Result<FxRatesOn>>>(answer);
    }
}

/// <summary>One call of <c>GetRatesOnAsync</c>: the distinct dates and the distinct currencies it asked for.</summary>
internal sealed record RatesOnCall(IReadOnlyList<DateOnly> Dates, IReadOnlyList<Currency> Currencies);
