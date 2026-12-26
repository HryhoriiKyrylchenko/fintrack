using System.Diagnostics;
using System.Globalization;
using FinTrack.Shared.Infrastructure.Fx;
using FinTrack.Shared.Infrastructure.IntegrationTests.Outbox;
using FinTrack.Shared.Infrastructure.Mongo;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FinTrack.Shared.Infrastructure.IntegrationTests.Fx;

/// <summary>
/// The FX rate behaviour of plan 1a D8, without network: a rate fetched today is reused; otherwise
/// Frankfurter is asked (at most the configured time) and the answer stored per rate date; when that
/// fails the newest stored rates are used; with none stored the rate is unavailable. Cross rates go
/// through EUR. Logs never carry a rate or an amount.
/// </summary>
public sealed class FrankfurterFxRateProviderTests(MongoDatabaseFixture fixture) : IAsyncLifetime
{
    // FakeClock.DefaultStart is Thursday 2026-01-15 09:30 UTC; before 16:00 CET Frankfurter still
    // answers with Wednesday's rates.
    private static readonly string Wednesday = FrankfurterAnswers.Latest("2026-01-14", ("PLN", 4.2135m), ("USD", 1.0912m), ("CHF", 0.9357m));
    private static readonly string WednesdayWithoutUsd = FrankfurterAnswers.Latest("2026-01-14", ("PLN", 4.2135m), ("USD", null));
    private static readonly string Thursday = FrankfurterAnswers.Latest("2026-01-15", ("PLN", 4.2301m), ("USD", 1.0954m));

    private static readonly string[] RateTexts = ["4.2135", "1.0912", "0.9357", "4.2301", "1.0954", "4,2135", "4,2301", .. FrankfurterAnswers.RateTexts];

    private readonly FakeClock clock = new();
    private readonly FakeFrankfurter handler = new();
    private readonly CapturingLoggerFactory logs = new();
    private readonly string collectionName = $"ref_it_{Guid.NewGuid():N}";
    private ReferenceCollection<FxRateSet> rates = null!;
    private ReferenceCollection<FxRateRange> ranges = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SameCurrency_IsOne_WithoutAnyCall()
    {
        var rate = (await GetAsync(Currency.Pln, Currency.Pln)).Value;

        rate.Rate.ShouldBe(1m);
        rate.Date.ShouldBe(new DateOnly(2026, 1, 15));
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task NothingStored_AsksFrankfurter_ForEveryRegisteredCurrency_AndStoresTheAnswer()
    {
        handler.Answer(Wednesday);

        var rate = (await GetAsync(Currency.Eur, Currency.Pln)).Value;

        rate.ShouldBe(new FxRate(Currency.Eur, Currency.Pln, 4.2135m, new DateOnly(2026, 1, 14)));
        handler.Requests.ShouldBe(["https://frankfurter.test/v1/latest?base=EUR&symbols=AUD,CAD,CHF,CNY,CZK,DKK,GBP,HUF,JPY,NOK,PLN,RON,SEK,USD"]);
        var stored = (await StoredAsync()).ShouldHaveSingleItem();
        stored["date"].AsString.ShouldBe("2026-01-14");
        stored["rates"].ShouldBe(FrankfurterAnswers.Stored(("PLN", 4.2135m), ("USD", 1.0912m), ("CHF", 0.9357m)));
        stored.Contains("notPublished").ShouldBeFalse();
        stored["fetchedAt"].ToUniversalTime().ShouldBe(FakeClock.DefaultStart.UtcDateTime);
    }

    [Fact]
    public async Task CrossRates_GoThroughEur()
    {
        handler.Answer(Wednesday);

        (await GetAsync(Currency.Pln, Currency.Eur)).Value.Rate.ShouldBe(1m / 4.2135m);
        (await GetAsync(Currency.Pln, Currency.Usd)).Value.Rate.ShouldBe(1.0912m / 4.2135m);
        (await GetAsync(Currency.Usd, Currency.Pln)).Value.Rate.ShouldBe(4.2135m / 1.0912m);
        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task ACrossRate_ConvertsOnce_WithBankersRounding()
    {
        handler.Answer(Wednesday);
        var plnToUsd = (await GetAsync(Currency.Pln, Currency.Usd)).Value;

        var direct = plnToUsd.Convert(Money.From(1000m, Currency.Pln));

        // 1000 PLN = 237.33 EUR = 258.98 USD; the direct cross rate gives the exact quotient.
        direct.ShouldBe(Money.From(258.98m, Currency.Usd));
    }

    [Fact]
    public async Task FetchedToday_IsReused_WithoutASecondCall()
    {
        handler.Answer(Wednesday);
        await GetAsync(Currency.Eur, Currency.Pln);
        clock.Advance(TimeSpan.FromHours(14));

        (await GetAsync(Currency.Eur, Currency.Usd)).Value.Date.ShouldBe(new DateOnly(2026, 1, 14));

        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task TodaysRatesPublishedToday_AnswerTodayWithoutASecondCall()
    {
        // The rate date equals the asked date (today): the newest set still covers it.
        handler.Answer(Thursday);
        await GetAsync(Currency.Eur, Currency.Pln);
        var today = new DateOnly(2026, 1, 15);

        var answer = await Provider().GetRatesOnAsync([today], [Currency.Eur, Currency.Pln], Cancellation);

        answer[today].Value.RateDate.ShouldBe(today);
        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task FetchedYesterday_IsStale_AndTheNewAnswerIsStoredNextToIt()
    {
        handler.Answer(Wednesday);
        await GetAsync(Currency.Eur, Currency.Pln);
        clock.Advance(TimeSpan.FromDays(1));
        handler.Answer(Thursday);

        var rate = (await GetAsync(Currency.Eur, Currency.Pln)).Value;

        rate.ShouldBe(new FxRate(Currency.Eur, Currency.Pln, 4.2301m, new DateOnly(2026, 1, 15)));
        handler.Requests.Count.ShouldBe(2);
        (await StoredAsync()).Select(document => document["date"].AsString).ShouldBe(["2026-01-14", "2026-01-15"]);
    }

    [Fact]
    public async Task OnAWeekend_FridaysRatesCountAsFetchedToday()
    {
        clock.Set(new DateTimeOffset(2026, 1, 17, 8, 0, 0, TimeSpan.Zero));
        handler.Answer(FrankfurterAnswers.Latest("2026-01-16"));

        (await GetAsync(Currency.Eur, Currency.Pln)).Value.Date.ShouldBe(new DateOnly(2026, 1, 16));
        clock.Advance(TimeSpan.FromHours(10));
        (await GetAsync(Currency.Eur, Currency.Pln)).Value.Date.ShouldBe(new DateOnly(2026, 1, 16));

        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task TheSameRateDateFetchedAgain_IsOneStoredSet_WithTheNewFetchTime()
    {
        handler.Answer(Wednesday);
        await GetAsync(Currency.Eur, Currency.Pln);
        var firstId = (await StoredAsync()).Single()["_id"];
        clock.Advance(TimeSpan.FromDays(1));
        handler.Answer(Wednesday);

        await GetAsync(Currency.Eur, Currency.Pln);

        var stored = (await StoredAsync()).ShouldHaveSingleItem();
        stored["_id"].ShouldBe(firstId);
        stored["fetchedAt"].ToUniversalTime().ShouldBe(clock.UtcNow.UtcDateTime);
    }

    public static TheoryData<string, string> Failures => new()
    {
        { "status 500", "status:500" },
        { "status 404", "status:404" },
        { "network", "network" },
        { "timeout", "timeout" },
        { "not JSON", "<html>Moved</html>" },
        { "empty", string.Empty },
        { "an array", "[]" },
        { "another base", """{"amount":1.0,"base":"USD","date":"2026-01-15","rates":{"PLN":3.86,"EUR":0.91}}""" },
        { "no base", """{"amount":1.0,"date":"2026-01-15","rates":{"PLN":4.23,"USD":1.09}}""" },
        { "no date", """{"amount":1.0,"base":"EUR","rates":{"PLN":4.23,"USD":1.09}}""" },
        { "a malformed date", """{"amount":1.0,"base":"EUR","date":"15.01.2026","rates":{"PLN":4.23,"USD":1.09}}""" },
        { "no rates", """{"amount":1.0,"base":"EUR","date":"2026-01-15"}""" },
        { "no quoted currency", """{"amount":1.0,"base":"EUR","date":"2026-01-15","rates":{"XXX":4.23}}""" },
        { "rates not an object", """{"amount":1.0,"base":"EUR","date":"2026-01-15","rates":[]}""" },
        { "a null rate", """{"amount":1.0,"base":"EUR","date":"2026-01-15","rates":{"PLN":4.23,"USD":null}}""" },
        { "a zero rate next to an absent one", """{"amount":1.0,"base":"EUR","date":"2026-01-15","rates":{"USD":0}}""" },
        { "a zero rate", """{"amount":1.0,"base":"EUR","date":"2026-01-15","rates":{"PLN":0,"USD":1.09}}""" },
        { "a negative rate", """{"amount":1.0,"base":"EUR","date":"2026-01-15","rates":{"PLN":-4.23,"USD":1.09}}""" },
        { "a rate as text", """{"amount":1.0,"base":"EUR","date":"2026-01-15","rates":{"PLN":"4.23","USD":1.09}}""" },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task WhenFrankfurterFails_TheNewestStoredRatesAreUsed(string failure, string answer)
    {
        _ = failure;
        handler.Answer(FrankfurterAnswers.Latest("2026-01-13"));
        handler.Answer(Wednesday);
        await GetAsync(Currency.Eur, Currency.Pln);
        clock.Advance(TimeSpan.FromDays(1));
        await GetAsync(Currency.Eur, Currency.Pln);
        clock.Advance(TimeSpan.FromDays(1));
        handler.Answer(answer);

        var rate = (await GetAsync(Currency.Eur, Currency.Pln)).Value;

        rate.ShouldBe(new FxRate(Currency.Eur, Currency.Pln, 4.2135m, new DateOnly(2026, 1, 14)));
        (await StoredAsync()).Count.ShouldBe(2);
        logs.Lines.ShouldContain(line => line.StartsWith("Warning: FX rate request failed", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task WhenFrankfurterFails_AndNothingIsStored_TheRateIsUnavailable(string failure, string answer)
    {
        _ = failure;
        handler.Answer(answer);

        (await GetAsync(Currency.Eur, Currency.Pln)).ShouldFailWith(ErrorCodes.FxRateUnavailable, ErrorKind.Unavailable);

        (await StoredAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task ACurrencyLeftOutOfTheAnswer_IsRecordedAsNotPublished_AndTheOthersAreAnswered()
    {
        handler.Answer(WednesdayWithoutUsd);

        var pln = (await GetAsync(Currency.Eur, Currency.Pln)).Value;

        pln.ShouldBe(new FxRate(Currency.Eur, Currency.Pln, 4.2135m, new DateOnly(2026, 1, 14)));
        var stored = (await StoredAsync()).ShouldHaveSingleItem();
        stored["rates"].AsBsonDocument.Names.ShouldBe(FrankfurterAnswers.CodesWithout("USD"));
        stored["notPublished"].ShouldBe(new BsonArray { "USD" });
        logs.Lines.ShouldContain(line => line.StartsWith("Information: The FX rate source left out USD (rate dates 2026-01-14..2026-01-14); recorded as not published.", StringComparison.Ordinal));
        logs.Lines.ShouldAllBe(line => !RateTexts.Any(text => line.Contains(text, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ACurrencyNoLongerPublished_HasNoCurrentRate_WithoutARequestOnEveryCall_AndWithoutItsOldRate()
    {
        // As when a country adopts the euro: RON has a rate on Tuesday and is absent from Wednesday on.
        handler.Answer(FrankfurterAnswers.Latest("2026-01-13", ("RON", 4.9876m)));
        (await GetAsync(Currency.Eur, Currency.Ron)).Value.Rate.ShouldBe(4.9876m);
        clock.Advance(TimeSpan.FromDays(1));
        handler.Answer(FrankfurterAnswers.Latest("2026-01-14", ("RON", null)));

        (await GetAsync(Currency.Pln, Currency.Ron)).ShouldFailWith(ErrorCodes.FxRateUnavailable, ErrorKind.Unavailable);
        (await GetAsync(Currency.Ron, Currency.Eur)).ShouldFailWith(ErrorCodes.FxRateUnavailable, ErrorKind.Unavailable);
        foreach (var currency in Currency.All.Where(currency => currency != Currency.Ron && currency != Currency.Eur))
        {
            (await GetAsync(Currency.Eur, currency)).Value.Date.ShouldBe(new DateOnly(2026, 1, 14));
        }

        handler.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task ASetFetchedTodayWithoutTheAskedCurrency_IsFetchedOnceMore()
    {
        // The day of an upgrade: today's set was stored by a build that knew only PLN and USD.
        var before = await StoreFromBeforeTheUpgradeAsync(FakeClock.DefaultStart.AddHours(-1));
        handler.Answer(Wednesday);

        var rate = (await GetAsync(Currency.Eur, Currency.Chf)).Value;
        await GetAsync(Currency.Jpy, Currency.Cny);

        rate.ShouldBe(new FxRate(Currency.Eur, Currency.Chf, 0.9357m, new DateOnly(2026, 1, 14)));
        handler.Requests.Count.ShouldBe(1);
        var stored = (await StoredAsync()).ShouldHaveSingleItem();
        stored["_id"].AsGuid.ShouldBe(before.Id);
        stored["rates"].AsBsonDocument.Names.ShouldBe(FrankfurterAnswers.CodesWithout());
    }

    [Fact]
    public async Task OfflineOnTheDayOfAnUpgrade_TheOldCurrenciesKeepTheirRates()
    {
        await StoreFromBeforeTheUpgradeAsync(FakeClock.DefaultStart.AddHours(-1));
        handler.Answer("network");

        (await GetAsync(Currency.Eur, Currency.Chf)).ShouldFailWith(ErrorCodes.FxRateUnavailable, ErrorKind.Unavailable);
        (await GetAsync(Currency.Eur, Currency.Pln)).Value.Rate.ShouldBe(4.2135m);
        (await GetAsync(Currency.Pln, Currency.Usd)).Value.Rate.ShouldBe(1.0912m / 4.2135m);

        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task ARateDateFetchedAgain_WithACurrencyPublishedMeanwhile_NoLongerCallsItNotPublished()
    {
        handler.Answer(WednesdayWithoutUsd);
        await GetAsync(Currency.Eur, Currency.Pln);
        clock.Advance(TimeSpan.FromDays(1));
        handler.Answer(Wednesday);

        (await GetAsync(Currency.Eur, Currency.Usd)).Value.Rate.ShouldBe(1.0912m);

        var stored = (await StoredAsync()).ShouldHaveSingleItem();
        stored["rates"].AsBsonDocument.Names.ShouldBe(FrankfurterAnswers.CodesWithout());
        stored.Contains("notPublished").ShouldBeFalse();
    }

    [Fact]
    public async Task TheCallersCancellation_IsNotAFailureOfFrankfurter()
    {
        // The caller gives up while the request is open: that is no reason to fall back to stored rates.
        using var caller = new CancellationTokenSource();
        handler.OnSend = caller.Cancel;
        handler.Answer("timeout");

        await Should.ThrowAsync<OperationCanceledException>(() => Provider().GetRateAsync(Currency.Eur, Currency.Pln, caller.Token));
        logs.Lines.ShouldNotContain(line => line.Contains("FX rate request failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Logs_NeverCarryARate()
    {
        handler.Answer(Wednesday);
        await GetAsync(Currency.Eur, Currency.Pln);
        clock.Advance(TimeSpan.FromDays(1));
        handler.Answer("status:503");
        await GetAsync(Currency.Pln, Currency.Usd);

        logs.Lines.ShouldNotBeEmpty();
        logs.Lines.ShouldAllBe(line => !RateTexts.Any(text => line.Contains(text, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AfterASeriesFetch_CurrentTotalsStillUseTheNewestRateDate()
    {
        // Wednesday's rates were fetched at 08:00; at 09:30 a series fetch stores older days with a newer
        // fetch time. None of them counts as "fetched today": the newest rate date does.
        clock.Set(new DateTimeOffset(2026, 1, 15, 8, 0, 0, TimeSpan.Zero));
        handler.Answer(Wednesday);
        await GetAsync(Currency.Eur, Currency.Pln);
        clock.Set(FakeClock.DefaultStart);
        // The series answer (a late source: it stops at Tuesday) leaves Wednesday's set as it was.
        handler.Answer(FrankfurterAnswers.Series(("2026-01-09", [("PLN", 4.1501m)]), ("2026-01-12", [("PLN", 4.1602m)]), ("2026-01-13", [("PLN", 4.1703m)])));
        var past = await Provider().GetRatesOnAsync([new DateOnly(2026, 1, 9)], [Currency.Eur, Currency.Pln], Cancellation);
        past[new DateOnly(2026, 1, 9)].Value.RateDate.ShouldBe(new DateOnly(2026, 1, 9));

        var rate = (await GetAsync(Currency.Eur, Currency.Pln)).Value;

        rate.ShouldBe(new FxRate(Currency.Eur, Currency.Pln, 4.2135m, new DateOnly(2026, 1, 14)));
        handler.Requests.Count.ShouldBe(2);
        (await StoredAsync()).Select(document => document["date"].AsString).ShouldBe(["2026-01-09", "2026-01-12", "2026-01-13", "2026-01-14"]);
    }

    /// <summary>
    /// The one call to the real service, run by hand (<c>--filter-method "*AgainstTheRealService*"</c>)
    /// and recorded in the plan's Result note; it is never part of a normal run.
    /// </summary>
    [Fact(Explicit = true)]
    public async Task AgainstTheRealService()
    {
        using var requests = new TimedRequests();
        using var http = new HttpClient(requests, disposeHandler: false) { BaseAddress = new Uri("https://api.frankfurter.dev/v1/"), Timeout = TimeSpan.FromSeconds(5) };
        var provider = new FrankfurterFxRateProvider(http, rates, ranges, new SystemClock(), logs.CreateLogger<FrankfurterFxRateProvider>());
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var rate = (await provider.GetRateAsync(Currency.Pln, Currency.Usd, Cancellation)).Value;

        rate.Rate.ShouldBeGreaterThan(0m);
        rate.Date.ShouldBeGreaterThan(today.AddDays(-7));
        Report($"Latest rates of {rate.Date:yyyy-MM-dd}: request {requests.Last.TotalMilliseconds:F0} ms.");

        // Ten years for every currency, in one request within the time limit (plan 2 C28).
        var tenYearsAgo = today.AddYears(-10);
        var watch = Stopwatch.StartNew();
        var tenYears = await provider.GetRatesOnAsync([tenYearsAgo], Currency.All, Cancellation);
        Report($"Ten years, every currency: request {requests.Last.TotalMilliseconds:F0} ms, with storing {watch.ElapsedMilliseconds} ms.");

        tenYears[tenYearsAgo].Value.Currencies.Count.ShouldBe(Currency.All.Count);
        requests.Count.ShouldBe(2);

        // Easter 2024 from what is stored now: Good Friday and the Sunday month end have Maundy Thursday's rates.
        DateOnly[] easter = [new(2024, 3, 31), new(2024, 3, 29)];
        var past = await provider.GetRatesOnAsync(easter, [Currency.Pln, Currency.Usd], Cancellation);

        foreach (var asked in easter)
        {
            var ratesOn = past[asked].Value;
            ratesOn.RateDate.ShouldBe(new DateOnly(2024, 3, 28));
            ratesOn.Rate(Currency.Pln, Currency.Usd).Rate.ShouldBeGreaterThan(0m);
        }

        requests.Count.ShouldBe(2);

        // A long range comes back day by day (not sampled): a full week of 2025 without holidays is stored whole.
        var week = await fixture.Database.GetCollection<BsonDocument>(collectionName)
            .Find(new BsonDocument("date", new BsonDocument { { "$gte", "2025-06-02" }, { "$lte", "2025-06-06" } }))
            .ToListAsync(Cancellation);
        week.Count.ShouldBe(5);

        await FillTenYearsOfOldSetsAsync();

        // A day in 1999: CNY was not published yet, the other fourteen are answered; close to the longest request there is.
        var day = new DateOnly(1999, 6, 15);
        watch.Restart();
        var in1999 = await provider.GetRatesOnAsync([day], [.. Currency.All.Where(currency => currency != Currency.Cny)], Cancellation);
        Report($"Since 1999, every currency: request {requests.Last.TotalMilliseconds:F0} ms, with storing {watch.ElapsedMilliseconds} ms.");

        in1999[day].Value.RateDate.ShouldBe(day);
        in1999[day].Value.Currencies.Count.ShouldBe(Currency.All.Count - 1);
        (await provider.GetRatesOnAsync([day], Currency.All, Cancellation))[day].ShouldFailWith(ErrorCodes.FxRateUnavailable, ErrorKind.Unavailable);
        requests.Count.ShouldBe(3);
        (await StoredAsync()).Single(set => set["date"] == "1999-06-15")["notPublished"].ShouldBe(new BsonArray { "CNY" });
    }

    public async ValueTask InitializeAsync()
    {
        rates = await NewCollectionAsync();
        var rangesName = $"ref_it_{Guid.NewGuid():N}";
        await FxRateRangeIndexInitializer.CreateIndexAsync(fixture.Database, rangesName, Cancellation);
        ranges = new ReferenceCollection<FxRateRange>(fixture.Database, rangesName);
    }

    public ValueTask DisposeAsync()
    {
        handler.Dispose();
        logs.Dispose();
        return ValueTask.CompletedTask;
    }

    private static void Report(string line) => TestContext.Current.TestOutputHelper?.WriteLine(line);

    // The stored sets of the last ten years once more, as a build from before plan 2 step 31b left them, and the time to fill them.
    private async Task FillTenYearsOfOldSetsAsync()
    {
        var byDate = new BsonDocument("date", 1);
        var fetched = await rates.FindManyAsync(new BsonDocument(), byDate, Cancellation);
        var oldName = $"ref_it_{Guid.NewGuid():N}";
        await FxRateIndexInitializer.CreateIndexAsync(fixture.Database, oldName, Cancellation);
        var old = new ReferenceCollection<FxRateSet>(fixture.Database, oldName);
        await old.InsertMissingAsync(
            [.. fetched.Select(set => set with { Rates = set.Rates.Where(rate => rate.Key is "PLN" or "USD").ToDictionary(), NotPublished = [] })],
            KeyOf,
            Cancellation);

        var watch = Stopwatch.StartNew();
        await old.FillMissingAsync(fetched, KeyOf, FxRateSet.RatesElement, FxRateSet.NotPublishedElement, Cancellation);
        Report($"Filling {fetched.Count} old sets: {watch.ElapsedMilliseconds} ms.");

        var filled = await old.FindManyAsync(new BsonDocument(), byDate, Cancellation);
        filled.Count.ShouldBe(fetched.Count);
        filled.ShouldAllBe(set => set.Rates.Count == Currency.All.Count - 1);

        static FilterDefinition<FxRateSet> KeyOf(FxRateSet set) =>
            new BsonDocument { { "base", "EUR" }, { "date", set.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) } };
    }

    private async Task<FluentResults.Result<FxRate>> GetAsync(Currency from, Currency to) =>
        await Provider().GetRateAsync(from, to, Cancellation);

    // Wednesday's set as a build from before plan 2 step 31b stored it: PLN and USD, and not a word about the others.
    private async Task<FxRateSet> StoreFromBeforeTheUpgradeAsync(DateTimeOffset fetchedAt)
    {
        var set = new FxRateSet(Guid.CreateVersion7(fetchedAt), FxRateSet.CurrentSchemaVersion, Currency.Eur, new DateOnly(2026, 1, 14), new Dictionary<string, decimal> { ["PLN"] = 4.2135m, ["USD"] = 1.0912m }, fetchedAt);
        await rates.UpsertAsync(new BsonDocument { { "base", "EUR" }, { "date", "2026-01-14" } }, set, Cancellation);
        return set;
    }

    // A new provider per call, as the Api creates one per request; the stored rates connect them.
    private FrankfurterFxRateProvider Provider()
    {
        var http = new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri("https://frankfurter.test/v1/"), Timeout = TimeSpan.FromMilliseconds(500) };
        return new FrankfurterFxRateProvider(http, rates, ranges, clock, logs.CreateLogger<FrankfurterFxRateProvider>());
    }

    private async Task<ReferenceCollection<FxRateSet>> NewCollectionAsync()
    {
        await FxRateIndexInitializer.CreateIndexAsync(fixture.Database, collectionName, Cancellation);
        return new ReferenceCollection<FxRateSet>(fixture.Database, collectionName);
    }

    private Task<List<BsonDocument>> StoredAsync() =>
        fixture.Database.GetCollection<BsonDocument>(collectionName).Find(FilterDefinition<BsonDocument>.Empty).Sort(new BsonDocument("date", 1)).ToListAsync(Cancellation);

    /// <summary>The network, counting the requests and timing the last one with its whole body.</summary>
    private sealed class TimedRequests() : DelegatingHandler(new HttpClientHandler())
    {
        public int Count { get; private set; }

        public TimeSpan Last { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Count++;
            var watch = Stopwatch.StartNew();
            var response = await base.SendAsync(request, cancellationToken);
            await response.Content.LoadIntoBufferAsync(cancellationToken);
            Last = watch.Elapsed;
            return response;
        }
    }
}
