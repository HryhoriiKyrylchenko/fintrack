using System.Globalization;
using System.Text.Json;
using FinTrack.Shared.Infrastructure.Mongo;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;

namespace FinTrack.Shared.Infrastructure.Fx;

/// <summary>
/// <see cref="IFxRateProvider"/> on the Frankfurter API (central-bank reference rates, free, no key)
/// with the rates stored in <c>ref_fx_rates</c> (ARCHITECTURE 3, plan 1a D8) and the fetched ranges in
/// <c>ref_fx_rate_ranges</c> (plan 2 C5).
/// </summary>
/// <remarks>
/// <para>Current rates (<see cref="GetRateAsync"/>), for a pair of currencies:</para>
/// <list type="number">
/// <item><description>the same currency is rate 1, without a call;</description></item>
/// <item><description>if the set with the newest rate date was fetched today (UTC; rates have no owner, so no owner's
/// time zone) and settles both currencies (a rate, or asked for and not published), it is used;</description></item>
/// <item><description>otherwise Frankfurter is asked for every registered currency against EUR, within the HTTP client's
/// time limit (5 s), and a valid answer is stored by its rate date and used;</description></item>
/// <item><description>when that fails (no connection, time-out, an error status, an answer that is not exactly the
/// expected shape), the stored set with the newest rate date is used;</description></item>
/// <item><description>when nothing is stored, or the set used has no rate for one of the two currencies, the result is
/// <c>Unavailable</c> <see cref="ErrorCodes.FxRateUnavailable"/>. An older set's rate is never used instead.</description></item>
/// </list>
/// <para>
/// Frankfurter silently leaves out a currency it has no rate for. That is not a bad answer (plan 2 C28): the day is
/// stored without it, its code is recorded in <see cref="FxRateSet.NotPublished"/>, and only that currency is missing.
/// So a currency that is no longer published does not cause a request on every call. A quoted currency that is
/// present but not a number above zero, or a day without any quoted currency, still refuses the whole answer.
/// </para>
/// <para>
/// On weekends and before the day's publication Frankfurter answers with an earlier rate date; that
/// answer still counts as fetched today.
/// </para>
/// <para>Rates on past days (<see cref="GetRatesOnAsync"/>), never invented (ARCHITECTURE 13.4):</para>
/// <list type="number">
/// <item><description>the recorded ranges around the asked dates are read first, then the stored sets (plus the set with the
/// newest rate date when a date is today or later): in that order, every range read has its sets visible;</description></item>
/// <item><description>a date more than 7 days after today is a gap without any request (no rate date is after today);</description></item>
/// <item><description>each date is answered by the set <see cref="FxRateCoverage"/> picks, when the date is covered and that
/// set settles every asked currency (<see cref="FxRateSet.Knows"/>);</description></item>
/// <item><description>when any date is not, Frankfurter's time series is asked once, from the earliest day needed (the date
/// itself, or the rate date of the set that lacks a currency, <see cref="FxRateCoverage.FetchFrom"/>) to
/// today, for every registered currency against EUR, within the same time limit. The answer is read strictly
/// (anything but the expected shape is refused whole). Every returned day not stored yet is stored as its own set; a
/// set already stored only gains the currencies it lacks, its rates are never changed. Only the newest returned day's <c>fetchedAt</c> is set to now,
/// as the current path does for the latest day, so it counts as fetched today. Then the range it proves complete is recorded
/// (<see cref="FxRateCoverage.RangeOf"/>), unless the recorded ranges already contain it (one more query, for the ranges
/// overlapping it, in <c>RecordRangeAsync</c>). An answer with two consecutive
/// days more than 6 days apart (thinned) is refused whole;</description></item>
/// <item><description>every date is answered again by the same rule; one still not covered, or one whose set has no rate
/// for an asked currency, is a gap (<c>Unavailable</c> <see cref="ErrorCodes.FxRateUnavailable"/>). The newest-stored fallback of
/// current rates never applies here.</description></item>
/// </list>
/// <para>
/// A cross rate goes through EUR and is the quotient of the two EUR rates, unrounded. The caller's
/// cancellation is passed on, never treated as a failure of the source. Logs name the kind of failure,
/// the HTTP status, the rate date or the requested range, the number of gaps and the codes of the currencies left out
/// of an answer, never a rate or an amount.
/// </para>
/// </remarks>
public sealed partial class FrankfurterFxRateProvider : IFxRateProvider
{
    // The most days two consecutive days of a time-series answer may be apart. The whole history from 1999-01-04
    // to 2026-12-07 (one real request, 7 Dec 2026) has at most 5 between publications (Easter: Thursday to
    // Tuesday); 6 leaves one day of slack. An answer thinned to weekly points (7) would make a recorded range
    // claim days it does not hold, so it is refused whole.
    private const int MaxDaysBetweenPublications = 6;

    private static readonly Currency Base = Currency.Eur;
    private static readonly BsonDocument BaseFilter = new("base", Base.Code);
    private static readonly BsonDocument NewestRateDate = new("date", -1);
    private static readonly BsonDocument OldestRateDate = new("date", 1);
    private static readonly BsonDocument EarliestFrom = new("from", 1);

    private readonly HttpClient http;
    private readonly ReferenceCollection<FxRateSet> rates;
    private readonly ReferenceCollection<FxRateRange> ranges;
    private readonly IClock clock;
    private readonly ILogger<FrankfurterFxRateProvider> logger;

    /// <summary>
    /// A provider on <paramref name="http"/>, whose base address is Frankfurter's <c>/v1/</c> and whose
    /// time-out is the limit for one request; <see cref="FxRateServiceCollectionExtensions.AddFxRates"/> sets both.
    /// </summary>
    public FrankfurterFxRateProvider(
        HttpClient http,
        ReferenceCollection<FxRateSet> rates,
        ReferenceCollection<FxRateRange> ranges,
        IClock clock,
        ILogger<FrankfurterFxRateProvider> logger)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(rates);
        ArgumentNullException.ThrowIfNull(ranges);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(logger);

        this.http = http;
        this.rates = rates;
        this.ranges = ranges;
        this.clock = clock;
        this.logger = logger;
    }

    // The registered currencies except the base, in a stable order: what each request asks for.
    private static IReadOnlyList<Currency> Quoted =>
        [.. Currency.All.Where(currency => currency != Base).OrderBy(currency => currency.Code, StringComparer.Ordinal)];

    /// <inheritdoc />
    public async Task<Result<FxRate>> GetRateAsync(Currency from, Currency to, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);

        var now = clock.UtcNow;
        if (from == to)
        {
            return Result.Ok(new FxRate(from, to, 1m, DateOnly.FromDateTime(now.UtcDateTime)));
        }

        // The set with the newest rate date: a time-series fetch stores older days with the same fetch
        // time, so the most recently fetched set may be an old one (plan 2 C5).
        var newestDate = await rates.FindFirstAsync(BaseFilter, NewestRateDate, cancellationToken).ConfigureAwait(false);
        if (newestDate is not null && newestDate.FetchedAt.UtcDateTime.Date == now.UtcDateTime.Date
            && newestDate.Knows(from) && newestDate.Knows(to))
        {
            return Cross(newestDate, from, to);
        }

        var fetched = await FetchAsync(now, cancellationToken).ConfigureAwait(false);
        if (fetched is not null)
        {
            await rates.UpsertAsync(KeyOf(fetched), fetched, cancellationToken).ConfigureAwait(false);
            return Cross(fetched, from, to);
        }

        var newest = await rates.FindFirstAsync(BaseFilter, NewestRateDate, cancellationToken).ConfigureAwait(false);
        if (newest is null)
        {
            LogNoStoredRates();
            return Unavailable();
        }

        LogUsingStoredRates(newest.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        return Cross(newest, from, to);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<DateOnly, Result<FxRatesOn>>> GetRatesOnAsync(
        IReadOnlyCollection<DateOnly> dates,
        IReadOnlyCollection<Currency> currencies,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dates);
        ArgumentNullException.ThrowIfNull(currencies);
        foreach (var currency in currencies)
        {
            ArgumentNullException.ThrowIfNull(currency, nameof(currencies));
        }

        var asked = dates.Distinct().Order().ToList();
        var askedCurrencies = currencies.Distinct().ToList();
        var answers = new Dictionary<DateOnly, Result<FxRatesOn>>();

        if (asked.Count == 0)
        {
            return answers;
        }

        if (askedCurrencies.Count < 2)
        {
            foreach (var date in asked)
            {
                answers.Add(date, Result.Ok(new FxRatesOn(date, date, askedCurrencies.ToDictionary(currency => currency, _ => 1m))));
            }

            return answers;
        }

        var now = clock.UtcNow;
        var today = DayOf(now);
        var windowStart = asked[0].AddDays(-FxRateCoverage.MaxDaysWithoutPublication);
        var latest = asked[^1];

        // Ranges first, then sets: a range is written only after its sets, so every range read here has its sets
        // already stored and visible to the read after it. The other order could see a concurrent fetch's range
        // without its sets, and answer a past date with an older set.
        var recorded = await ReadRangesAsync(windowStart, latest, cancellationToken).ConfigureAwait(false);
        var known = await ReadSetsAsync(windowStart, latest, withNewest: latest >= today, cancellationToken).ConfigureAwait(false);
        var stamps = known.Values.ToDictionary(set => set.Date, set => new StoredRateDate(set.Date, DayOf(set.FetchedAt)));

        // One entry per date that cannot be answered yet: the day its fetch has to start from. A date too far after today
        // can never be covered: it stays a gap without asking the source.
        var fetchFrom = asked
            .Select(date => FxRateCoverage.FetchFrom(date, today, stamps.Values, recorded, rateDate => askedCurrencies.TrueForAll(known[rateDate].Knows)))
            .OfType<DateOnly>()
            .ToList();
        if (fetchFrom.Count > 0)
        {
            var fetched = await FetchSeriesAsync(fetchFrom.Min(), today, fetchFrom.Count, now, cancellationToken).ConfigureAwait(false);
            if (fetched is not null)
            {
                // Stored sets, whoever stored them and whenever, gain what they lack; their rates stay (C28).
                var alreadyStored = await rates.InsertMissingAsync(fetched, set => KeyOf(set), cancellationToken).ConfigureAwait(false);
                await rates.FillMissingAsync(alreadyStored, set => KeyOf(set), FxRateSet.RatesElement, FxRateSet.NotPublishedElement, cancellationToken).ConfigureAwait(false);

                // The newest returned day was just returned by the source: refresh only its fetch time (never its
                // rates), as the current path's upsert does, so "fetched today" holds for later calls today.
                await rates.SetAsync(KeyOf(fetched[^1]), new BsonDocument("fetchedAt", new BsonDateTime(now.UtcDateTime)), cancellationToken).ConfigureAwait(false);

                // Only after its sets are stored: the range claims they are.
                if (FxRateCoverage.RangeOf(fetched[0].Date, fetched[^1].Date, today, today) is { } range)
                {
                    await RecordRangeAsync(range, now, cancellationToken).ConfigureAwait(false);
                    recorded.Add(range);
                }

                foreach (var set in fetched)
                {
                    // As stored: a set stored before keeps its values and fetch time and gains the currencies it
                    // lacked; a new one has the fetch time.
                    if (known.TryGetValue(set.Date, out var stored))
                    {
                        known[set.Date] = stored.FilledWith(set);
                    }
                    else
                    {
                        known.Add(set.Date, set);
                        stamps[set.Date] = new StoredRateDate(set.Date, today);
                    }
                }

                // As stored above: the newest returned day counts as fetched today.
                stamps[fetched[^1].Date] = new StoredRateDate(fetched[^1].Date, today);
            }
        }

        foreach (var date in asked)
        {
            answers.Add(date, FxRateCoverage.RateDateFor(date, today, stamps.Values, recorded) is { } rateDate
                ? RatesOn(date, known[rateDate], askedCurrencies)
                : Gap());
        }

        return answers;
    }

    private static DateOnly DayOf(DateTimeOffset instant) => DateOnly.FromDateTime(instant.UtcDateTime);

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // The rates on a date from one set, for every asked currency or none (a gap).
    private static Result<FxRatesOn> RatesOn(DateOnly date, FxRateSet set, IReadOnlyList<Currency> currencies)
    {
        var unitsPerEur = new Dictionary<Currency, decimal>();
        foreach (var currency in currencies)
        {
            if (!TryEurRate(set, currency, out var units))
            {
                return Gap();
            }

            unitsPerEur.Add(currency, units);
        }

        return Result.Ok(new FxRatesOn(date, set.Date, unitsPerEur));
    }

    private static Result<FxRatesOn> Gap() => Result.Fail<FxRatesOn>(AppError.Unavailable(ErrorCodes.FxRateUnavailable));

    // The stored sets dated from first through last, plus (when asked) the set with the newest rate date,
    // which the rule for today and later reads; by rate date.
    private async Task<Dictionary<DateOnly, FxRateSet>> ReadSetsAsync(DateOnly first, DateOnly last, bool withNewest, CancellationToken cancellationToken)
    {
        var filter = new BsonDocument
        {
            { "base", Base.Code },
            { "date", new BsonDocument { { "$gte", Text(first) }, { "$lte", Text(last) } } },
        };
        var sets = (await rates.FindManyAsync(filter, OldestRateDate, cancellationToken).ConfigureAwait(false))
            .ToDictionary(set => set.Date);

        if (withNewest && await rates.FindFirstAsync(BaseFilter, NewestRateDate, cancellationToken).ConfigureAwait(false) is { } newest)
        {
            sets.TryAdd(newest.Date, newest);
        }

        return sets;
    }

    // Records the range unless the recorded ranges already contain all of it, so repeated fetches (a date far after
    // the newest publication is fetched on every call) do not add a document each time. Two concurrent fetches may
    // still both record it; overlapping ranges are harmless.
    private async Task RecordRangeAsync(RecordedRange range, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var overlapping = await ReadRangesAsync(range.From, range.To, cancellationToken).ConfigureAwait(false);
        if (FxRateCoverage.Contains(overlapping, range.From, range.To))
        {
            return;
        }

        var document = new FxRateRange(Guid.CreateVersion7(now), FxRateRange.CurrentSchemaVersion, Base, range.From, range.To, now);
        await ranges.InsertAsync(document, cancellationToken).ConfigureAwait(false);
    }

    // The recorded ranges that overlap first through last.
    private async Task<List<RecordedRange>> ReadRangesAsync(DateOnly first, DateOnly last, CancellationToken cancellationToken)
    {
        var filter = new BsonDocument
        {
            { "base", Base.Code },
            { "from", new BsonDocument("$lte", Text(last)) },
            { "to", new BsonDocument("$gte", Text(first)) },
        };
        var stored = await ranges.FindManyAsync(filter, EarliestFrom, cancellationToken).ConfigureAwait(false);
        return [.. stored.Select(range => new RecordedRange(range.From, range.To))];
    }

    private static Result<FxRate> Cross(FxRateSet set, Currency from, Currency to) =>
        TryEurRate(set, from, out var fromRate) && TryEurRate(set, to, out var toRate)
            ? Result.Ok(new FxRate(from, to, toRate / fromRate, set.Date))
            : Unavailable();

    // Units of the currency per EUR; none when it was not published that day or never asked for.
    private static bool TryEurRate(FxRateSet set, Currency currency, out decimal rate)
    {
        if (currency == Base)
        {
            rate = 1m;
            return true;
        }

        return set.Rates.TryGetValue(currency.Code, out rate) && rate > 0m;
    }

    private static Result<FxRate> Unavailable() => Result.Fail<FxRate>(AppError.Unavailable(ErrorCodes.FxRateUnavailable));

    private static BsonDocument KeyOf(FxRateSet set) => new()
    {
        { "base", set.Base.Code },
        { "date", set.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) },
    };

    // The newest rates from Frankfurter, or null (logged) when they cannot be had.
    private async Task<FxRateSet?> FetchAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var quoted = Quoted;
        var request = $"latest?base={Base.Code}&symbols={string.Join(',', quoted.Select(currency => currency.Code))}";

        try
        {
            using var response = await http.GetAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                LogRequestFailed("status", (int)response.StatusCode);
                return null;
            }

            var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using (body.ConfigureAwait(false))
            {
                using var json = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken).ConfigureAwait(false);
                var set = Parse(json.RootElement, quoted, now);
                if (set is null)
                {
                    LogRequestFailed("malformed answer", (int)response.StatusCode);
                }
                else if (set.NotPublished.Count > 0)
                {
                    LogNotPublished(string.Join(',', set.NotPublished), Text(set.Date), Text(set.Date));
                }

                return set;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogRequestFailed("time-out", 0);
            return null;
        }
        catch (HttpRequestException)
        {
            LogRequestFailed("no connection", 0);
            return null;
        }
        catch (JsonException)
        {
            LogRequestFailed("malformed answer", 0);
            return null;
        }
    }

    // Every published day from start through end (Frankfurter's time series), sorted by rate date, or null
    // (logged, nothing stored) when they cannot be had; gaps is only for the log.
    private async Task<IReadOnlyList<FxRateSet>?> FetchSeriesAsync(DateOnly start, DateOnly end, int gaps, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var quoted = Quoted;
        var request = $"{Text(start)}..{Text(end)}?base={Base.Code}&symbols={string.Join(',', quoted.Select(currency => currency.Code))}";

        try
        {
            using var response = await http.GetAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                LogSeriesRequestFailed("status", (int)response.StatusCode, Text(start), Text(end), gaps);
                return null;
            }

            var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using (body.ConfigureAwait(false))
            {
                using var json = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken).ConfigureAwait(false);
                var sets = ParseSeries(json.RootElement, quoted, end, now, out var failure);
                if (sets is null)
                {
                    LogSeriesRequestFailed(failure, (int)response.StatusCode, Text(start), Text(end), gaps);
                }
                else if (sets.SelectMany(set => set.NotPublished).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList() is { Count: > 0 } leftOut)
                {
                    LogNotPublished(string.Join(',', leftOut), Text(sets[0].Date), Text(sets[^1].Date));
                }

                return sets;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogSeriesRequestFailed("time-out", 0, Text(start), Text(end), gaps);
            return null;
        }
        catch (HttpRequestException)
        {
            LogSeriesRequestFailed("no connection", 0, Text(start), Text(end), gaps);
            return null;
        }
        catch (JsonException)
        {
            LogSeriesRequestFailed("malformed answer", 0, Text(start), Text(end), gaps);
            return null;
        }
    }

    // Exactly { base: "EUR", rates: { "yyyy-MM-dd": <rates as TryReadRates reads them>, ... } } with at
    // least one day, none after end, none twice and no two consecutive days more than MaxDaysBetweenPublications
    // apart; amount, start_date and end_date are
    // ignored. Anything else is no answer at all (failure names why, for the log).
    private static List<FxRateSet>? ParseSeries(JsonElement root, IReadOnlyList<Currency> quoted, DateOnly end, DateTimeOffset now, out string failure)
    {
        failure = "malformed answer";
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("base", out var baseCode) || baseCode.ValueKind != JsonValueKind.String || baseCode.GetString() != Base.Code
            || !root.TryGetProperty("rates", out var days) || days.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var sets = new List<FxRateSet>();
        var seen = new HashSet<DateOnly>();
        foreach (var day in days.EnumerateObject())
        {
            if (!DateOnly.TryParseExact(day.Name, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || Text(date) != day.Name
                || date > end
                || !seen.Add(date)
                || !TryReadRates(day.Value, quoted, out var published, out var notPublished))
            {
                return null;
            }

            sets.Add(new FxRateSet(Guid.CreateVersion7(now), FxRateSet.CurrentSchemaVersion, Base, date, published, now) { NotPublished = notPublished });
        }

        if (sets.Count == 0)
        {
            failure = "empty answer";
            return null;
        }

        sets.Sort((first, second) => first.Date.CompareTo(second.Date));
        for (var index = 1; index < sets.Count; index++)
        {
            if (sets[index].Date.DayNumber - sets[index - 1].Date.DayNumber > MaxDaysBetweenPublications)
            {
                failure = "sparse answer";
                return null;
            }
        }

        return sets;
    }

    // One day's rates, { <quoted code>: number above zero, ... }: a quoted code that is absent was not published that
    // day. False when a quoted code is present but anything else, or when no quoted code is present; more currencies are
    // ignored.
    private static bool TryReadRates(JsonElement day, IReadOnlyList<Currency> quoted, out Dictionary<string, decimal> published, out List<string> notPublished)
    {
        published = new Dictionary<string, decimal>(StringComparer.Ordinal);
        notPublished = [];
        if (day.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (var code in quoted.Select(currency => currency.Code))
        {
            if (!day.TryGetProperty(code, out var value))
            {
                notPublished.Add(code);
            }
            else if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var rate) && rate > 0m)
            {
                published.Add(code, rate);
            }
            else
            {
                return false;
            }
        }

        return published.Count > 0;
    }

    // Exactly { base: "EUR", date: "yyyy-MM-dd", rates: <rates as TryReadRates reads them> };
    // other elements (amount) are ignored. Anything else is no answer at all.
    private static FxRateSet? Parse(JsonElement root, IReadOnlyList<Currency> quoted, DateTimeOffset now)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("base", out var baseCode) || baseCode.ValueKind != JsonValueKind.String || baseCode.GetString() != Base.Code
            || !root.TryGetProperty("date", out var dateText) || dateText.ValueKind != JsonValueKind.String
            || !DateOnly.TryParseExact(dateText.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            || !root.TryGetProperty("rates", out var day)
            || !TryReadRates(day, quoted, out var published, out var notPublished))
        {
            return null;
        }

        return new FxRateSet(Guid.CreateVersion7(now), FxRateSet.CurrentSchemaVersion, Base, date, published, now) { NotPublished = notPublished };
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "FX rate request failed ({Failure}, HTTP status {StatusCode}).")]
    private partial void LogRequestFailed(string failure, int statusCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "FX rate series request failed ({Failure}, HTTP status {StatusCode}, range {Start}..{End}); {Gaps} dates left as gaps.")]
    private partial void LogSeriesRequestFailed(string failure, int statusCode, string start, string end, int gaps);

    [LoggerMessage(Level = LogLevel.Information, Message = "The FX rate source left out {Codes} (rate dates {First}..{Last}); recorded as not published.")]
    private partial void LogNotPublished(string codes, string first, string last);

    [LoggerMessage(Level = LogLevel.Information, Message = "Using the stored FX rates of {RateDate}.")]
    private partial void LogUsingStoredRates(string rateDate);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No FX rates are stored; totals across currencies are left out.")]
    private partial void LogNoStoredRates();
}
