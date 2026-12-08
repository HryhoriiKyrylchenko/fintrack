using System.Globalization;
using FinTrack.Shared.Infrastructure.Fx;
using FinTrack.Shared.Infrastructure.IntegrationTests.Outbox;
using FinTrack.Shared.Infrastructure.Mongo;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;
using FluentResults;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FinTrack.Shared.Infrastructure.IntegrationTests.Fx;

/// <summary>
/// Rates on past days (plan 2 C5), without network: the dates not covered are fetched in one time-series
/// request up to today, every returned day is stored once and never changed, the range is recorded, and a
/// date that cannot be answered is a gap with <c>fx.rate_unavailable</c>, never an invented rate.
/// </summary>
public sealed class FrankfurterRateSeriesTests(MongoDatabaseFixture fixture) : IAsyncLifetime
{
    private const string RecordedEaster = "Fixtures.frankfurter-2024-03-24..2024-04-03.json";
    private const string Address = "https://frankfurter.test/v1/";

    private static readonly Currency[] PlnUsd = [Currency.Pln, Currency.Usd];
    private static readonly string[] RateTexts = ["4.1111", "4.2222", "4.3123", "1.0811", "4,1111", "4,2222", "4,3123"];

    private readonly FakeClock clock = new();
    private readonly FakeFrankfurter handler = new();
    private readonly CapturingLoggerFactory logs = new();
    private readonly string ratesName = $"ref_it_{Guid.NewGuid():N}";
    private readonly string rangesName = $"ref_it_{Guid.NewGuid():N}";
    private ReferenceCollection<FxRateSet> rates = null!;
    private ReferenceCollection<FxRateRange> ranges = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ASundayMonthEnd_IsAnsweredByFriday_FromOneRequestUpToToday()
    {
        clock.Set(At(2025, 12, 2, 10));
        handler.Answer(Series(("2025-11-28", 4.2301m, 1.0954m), ("2025-12-01", 4.2311m, 1.0961m)));

        var answer = await GetAsync([Day(2025, 11, 30)], PlnUsd);

        var monthEnd = answer[Day(2025, 11, 30)].Value;
        monthEnd.Date.ShouldBe(Day(2025, 11, 30));
        monthEnd.RateDate.ShouldBe(Day(2025, 11, 28));
        monthEnd.Rate(Currency.Pln, Currency.Usd).ShouldBe(new FxRate(Currency.Pln, Currency.Usd, 1.0954m / 4.2301m, Day(2025, 11, 28)));
        handler.Requests.ShouldBe([$"{Address}2025-11-30..2025-12-02?base=EUR&symbols=PLN,USD"]);
        (await StoredSetsAsync()).Select(set => set["date"].AsString).ShouldBe(["2025-11-28", "2025-12-01"]);
        (await StoredRangesAsync()).ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            range => range["from"].AsString.ShouldBe("2025-11-28"),
            range => range["to"].AsString.ShouldBe("2025-12-01"));
    }

    [Theory]
    [InlineData("2024-03-24", "2024-03-22")]
    [InlineData("2024-03-28", "2024-03-28")]
    [InlineData("2024-03-29", "2024-03-28")]
    [InlineData("2024-03-31", "2024-03-28")]
    [InlineData("2024-04-01", "2024-03-28")]
    [InlineData("2024-04-02", "2024-04-02")]
    public async Task Easter2024_FromTheRecordedAnswer(string asked, string rateDate)
    {
        // The evening of 3 April 2024: that day's rates are published.
        clock.Set(At(2024, 4, 3, 18));
        handler.Answer(Recorded());
        DateOnly[] easter = [Day(2024, 3, 24), Day(2024, 3, 28), Day(2024, 3, 29), Day(2024, 3, 31), Day(2024, 4, 1), Day(2024, 4, 2)];

        var answer = await GetAsync(easter, [Currency.Eur, Currency.Pln, Currency.Usd]);

        answer.Keys.ShouldBe(easter, ignoreOrder: true);
        answer[Parse(asked)].Value.RateDate.ShouldBe(Parse(rateDate));
        handler.Requests.ShouldBe([$"{Address}2024-03-24..2024-04-03?base=EUR&symbols=PLN,USD"]);
    }

    [Fact]
    public async Task Easter2024_TheSundayMonthEnd_HasMaundyThursdaysPublishedRates()
    {
        clock.Set(At(2024, 4, 3, 18));
        handler.Answer(Recorded());

        var monthEnd = (await GetAsync([Day(2024, 3, 31)], PlnUsd))[Day(2024, 3, 31)].Value;

        monthEnd.Rate(Currency.Pln, Currency.Usd).Rate.ShouldBe(1.0811m / 4.3123m);
        (await StoredSetsAsync()).Select(set => set["date"].AsString)
            .ShouldBe(["2024-03-22", "2024-03-25", "2024-03-26", "2024-03-27", "2024-03-28", "2024-04-02", "2024-04-03"]);
        var range = (await StoredRangesAsync()).ShouldHaveSingleItem();
        range["from"].AsString.ShouldBe("2024-03-22");
        range["to"].AsString.ShouldBe("2024-04-02");
    }

    [Fact]
    public async Task Offline_CoveredDatesAreAnswered_AndTheOthersAreGaps()
    {
        clock.Set(At(2024, 4, 3, 18));
        handler.Answer(Recorded());
        await GetAsync([Day(2024, 3, 31)], PlnUsd);
        clock.Set(At(2024, 4, 20, 9));
        handler.Answer("network");

        var answer = await GetAsync([Day(2024, 3, 31), Day(2024, 4, 10), Day(2024, 4, 3)], PlnUsd);

        answer[Day(2024, 3, 31)].Value.RateDate.ShouldBe(Day(2024, 3, 28));
        answer[Day(2024, 4, 3)].Value.RateDate.ShouldBe(Day(2024, 4, 3));
        answer[Day(2024, 4, 10)].ShouldFailWith(ErrorCodes.FxRateUnavailable, ErrorKind.Unavailable);
        handler.Requests[^1].ShouldBe($"{Address}2024-04-10..2024-04-20?base=EUR&symbols=PLN,USD");
        logs.Lines.ShouldContain(line => line.StartsWith("Warning: FX rate series request failed (no connection, HTTP status 0, range 2024-04-10..2024-04-20); 1 dates left as gaps.", StringComparison.Ordinal));
        logs.Lines.ShouldAllBe(line => !RateTexts.Any(text => line.Contains(text, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Offline_WithNothingStored_EveryDateIsAGap()
    {
        handler.Answer("network");

        var answer = await GetAsync([Day(2025, 10, 31), Day(2025, 11, 30), Day(2025, 12, 31)], PlnUsd);

        answer.Count.ShouldBe(3);
        answer.Values.ShouldAllBe(result => result.IsFailed);
        answer[Day(2025, 11, 30)].ShouldFailWith(ErrorCodes.FxRateUnavailable, ErrorKind.Unavailable);
        handler.Requests.ShouldHaveSingleItem();
        (await StoredSetsAsync()).ShouldBeEmpty();
        (await StoredRangesAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task SixtyMonthEnds_AreOneRequest_AndASecondCallMakesNone()
    {
        // FakeClock starts on Thursday 2026-01-15 09:30, before that day's publication.
        var monthEnds = Enumerable.Range(0, 60).Select(month => new DateOnly(2021, 1, 1).AddMonths(month + 1).AddDays(-1)).ToArray();
        handler.Answer(Weekdays(Day(2021, 1, 29), Day(2026, 1, 14)));

        var first = await GetAsync(monthEnds, PlnUsd);

        handler.Requests.ShouldBe([$"{Address}2021-01-31..2026-01-15?base=EUR&symbols=PLN,USD"]);
        first.Count.ShouldBe(60);
        foreach (var monthEnd in monthEnds)
        {
            first[monthEnd].Value.RateDate.ShouldBe(LastWeekdayOnOrBefore(monthEnd));
        }

        clock.Advance(TimeSpan.FromDays(3));
        var second = await GetAsync(monthEnds, PlnUsd);

        handler.Requests.Count.ShouldBe(1);
        monthEnds.ShouldAllBe(monthEnd => second[monthEnd].Value.RateDate == first[monthEnd].Value.RateDate);
    }

    [Fact]
    public async Task AStoredSet_IsNeverChangedByASeriesFetch()
    {
        var earlier = At(2025, 11, 28, 16);
        var stored = new FxRateSet(Guid.CreateVersion7(earlier), FxRateSet.CurrentSchemaVersion, Currency.Eur, Day(2025, 11, 28), new Dictionary<string, decimal> { ["PLN"] = 4.1111m, ["USD"] = 1.0911m }, earlier);
        await rates.UpsertAsync(new BsonDocument { { "base", "EUR" }, { "date", "2025-11-28" } }, stored, Cancellation);
        var before = (await StoredSetsAsync()).ShouldHaveSingleItem();
        clock.Set(At(2025, 12, 2, 10));
        handler.Answer(Series(("2025-11-27", 4.2000m, 1.0900m), ("2025-11-28", 4.2222m, 1.0922m), ("2025-12-01", 4.2333m, 1.0933m)));

        var answer = await GetAsync([Day(2025, 11, 26), Day(2025, 11, 30)], PlnUsd);

        var after = await StoredSetsAsync();
        after.Single(set => set["date"] == "2025-11-28").ShouldBe(before);
        after.Single(set => set["date"] == "2025-12-01")["fetchedAt"].ToUniversalTime().ShouldBe(clock.UtcNow.UtcDateTime);
        answer[Day(2025, 11, 30)].Value.Rate(Currency.Pln, Currency.Usd).Rate.ShouldBe(1.0911m / 4.1111m);
        logs.Lines.ShouldAllBe(line => !RateTexts.Any(text => line.Contains(text, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task SetsInsertedByAnotherWriter_WhileFetching_AreNoFailure()
    {
        clock.Set(At(2025, 12, 2, 10));
        handler.Answer(Series(("2025-11-28", 4.2301m, 1.0954m), ("2025-12-01", 4.2311m, 1.0961m)));
        var other = new FxRateSet(Guid.CreateVersion7(), FxRateSet.CurrentSchemaVersion, Currency.Eur, Day(2025, 12, 1), new Dictionary<string, decimal> { ["PLN"] = 4.2311m, ["USD"] = 1.0961m }, At(2025, 12, 2, 9));
        handler.OnSendAsync = () => rates.UpsertAsync(new BsonDocument { { "base", "EUR" }, { "date", "2025-12-01" } }, other, Cancellation);

        var answer = await GetAsync([Day(2025, 11, 30), Day(2025, 12, 1)], PlnUsd);

        answer[Day(2025, 11, 30)].Value.RateDate.ShouldBe(Day(2025, 11, 28));
        answer[Day(2025, 12, 1)].Value.RateDate.ShouldBe(Day(2025, 12, 1));
        var stored = await StoredSetsAsync();
        stored.Select(set => set["date"].AsString).ShouldBe(["2025-11-28", "2025-12-01"]);
        stored[1]["_id"].AsGuid.ShouldBe(other.Id);
    }

    public static TheoryData<string, string, string> BadAnswers => new()
    {
        { "status 500", "status:500", "status, HTTP status 500" },
        { "status 404", "status:404", "status, HTTP status 404" },
        { "network", "network", "no connection, HTTP status 0" },
        { "time-out", "timeout", "time-out, HTTP status 0" },
        { "not JSON", "<html>Moved</html>", "malformed answer, HTTP status 0" },
        { "empty body", string.Empty, "malformed answer, HTTP status 0" },
        { "an array", "[]", "malformed answer, HTTP status 200" },
        { "another base", """{"base":"USD","rates":{"2025-11-28":{"PLN":3.86,"USD":1}}}""", "malformed answer, HTTP status 200" },
        { "no base", """{"rates":{"2025-11-28":{"PLN":4.23,"USD":1.09}}}""", "malformed answer, HTTP status 200" },
        { "no rates", """{"amount":1.0,"base":"EUR","start_date":"2025-11-28","end_date":"2025-12-01"}""", "malformed answer, HTTP status 200" },
        { "rates not an object", """{"base":"EUR","rates":[]}""", "malformed answer, HTTP status 200" },
        { "empty rates", """{"amount":1.0,"base":"EUR","start_date":"2025-11-28","end_date":"2025-12-01","rates":{}}""", "empty answer, HTTP status 200" },
        { "a latest answer", """{"base":"EUR","date":"2025-12-01","rates":{"PLN":4.23,"USD":1.09}}""", "malformed answer, HTTP status 200" },
        { "a key with a time", """{"base":"EUR","rates":{"2025-11-28T00:00":{"PLN":4.23,"USD":1.09}}}""", "malformed answer, HTTP status 200" },
        { "a short key", """{"base":"EUR","rates":{"2025-11-3":{"PLN":4.23,"USD":1.09}}}""", "malformed answer, HTTP status 200" },
        { "a key after the end", """{"base":"EUR","rates":{"2025-11-28":{"PLN":4.23,"USD":1.09},"2025-12-03":{"PLN":4.23,"USD":1.09}}}""", "malformed answer, HTTP status 200" },
        { "a day twice", """{"base":"EUR","rates":{"2025-11-28":{"PLN":4.23,"USD":1.09},"2025-11-28":{"PLN":4.24,"USD":1.09}}}""", "malformed answer, HTTP status" },
        { "a day not an object", """{"base":"EUR","rates":{"2025-11-28":4.23}}""", "malformed answer, HTTP status 200" },
        { "a missing currency", """{"base":"EUR","rates":{"2025-11-28":{"PLN":4.23,"USD":1.09},"2025-12-01":{"PLN":4.23}}}""", "malformed answer, HTTP status 200" },
        { "a zero rate", """{"base":"EUR","rates":{"2025-11-28":{"PLN":0,"USD":1.09}}}""", "malformed answer, HTTP status 200" },
        { "a negative rate", """{"base":"EUR","rates":{"2025-11-28":{"PLN":-4.23,"USD":1.09}}}""", "malformed answer, HTTP status 200" },
        { "a rate as text", """{"base":"EUR","rates":{"2025-11-28":{"PLN":"4.23","USD":1.09}}}""", "malformed answer, HTTP status 200" },
        { "a null rate", """{"base":"EUR","rates":{"2025-11-28":{"PLN":null,"USD":1.09}}}""", "malformed answer, HTTP status 200" },
        { "thinned to weekly", """{"base":"EUR","rates":{"2025-11-17":{"PLN":4.23,"USD":1.09},"2025-11-24":{"PLN":4.23,"USD":1.09},"2025-12-01":{"PLN":4.23,"USD":1.09}}}""", "sparse answer, HTTP status 200" },
        { "seven days apart", """{"base":"EUR","rates":{"2025-11-24":{"PLN":4.23,"USD":1.09},"2025-12-01":{"PLN":4.23,"USD":1.09}}}""", "sparse answer, HTTP status 200" },
    };

    [Theory]
    [MemberData(nameof(BadAnswers))]
    public async Task ABadAnswer_LeavesGaps_StoresNothing_AndIsLogged(string failure, string answer, string logged)
    {
        _ = failure;
        clock.Set(At(2025, 12, 2, 10));
        handler.Answer(answer);

        var result = await GetAsync([Day(2025, 11, 30), Day(2025, 11, 28)], PlnUsd);

        result.Values.ShouldAllBe(date => date.IsFailed);
        result[Day(2025, 11, 30)].ShouldFailWith(ErrorCodes.FxRateUnavailable, ErrorKind.Unavailable);
        (await StoredSetsAsync()).ShouldBeEmpty();
        (await StoredRangesAsync()).ShouldBeEmpty();
        logs.Lines.ShouldContain(line => line.StartsWith($"Warning: FX rate series request failed ({logged}", StringComparison.Ordinal)
            && line.Contains("range 2025-11-28..2025-12-02); 2 dates left as gaps.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DaysSixApart_AreAccepted()
    {
        // The real history has at most 5 days between publications; 6 is still accepted, 7 is not (BadAnswers).
        clock.Set(At(2025, 12, 2, 10));
        handler.Answer(Series(("2025-11-24", 4.2301m, 1.0954m), ("2025-11-30", 4.2311m, 1.0961m)));

        var answer = await GetAsync([Day(2025, 11, 24)], PlnUsd);

        answer[Day(2025, 11, 24)].Value.RateDate.ShouldBe(Day(2025, 11, 24));
        (await StoredSetsAsync()).Count.ShouldBe(2);
    }

    [Fact]
    public async Task ARangeAlreadyRecorded_IsNotRecordedAgain()
    {
        // A date before the source's first data is fetched on every call (the answer starts after it); each fetch
        // proves the same range, which is recorded once.
        clock.Set(At(1999, 1, 6, 18));
        var answer = Series(("1999-01-04", 4.0712m, 1.1789m), ("1999-01-05", 4.0245m, 1.179m), ("1999-01-06", 4.0185m, 1.1743m));
        handler.Answer(answer);
        handler.Answer(answer);

        var first = await GetAsync([Day(1999, 1, 1)], PlnUsd);
        var second = await GetAsync([Day(1999, 1, 1)], PlnUsd);

        first[Day(1999, 1, 1)].ShouldFailWith(ErrorCodes.FxRateUnavailable, ErrorKind.Unavailable);
        second[Day(1999, 1, 1)].ShouldFailWith(ErrorCodes.FxRateUnavailable, ErrorKind.Unavailable);
        handler.Requests.Count.ShouldBe(2);
        var range = (await StoredRangesAsync()).ShouldHaveSingleItem();
        range["from"].AsString.ShouldBe("1999-01-04");
        range["to"].AsString.ShouldBe("1999-01-05");
    }

    [Fact]
    public async Task ADateEightDaysAfterToday_IsAGap_WithoutARequest()
    {
        // No rate date is after today, so nothing can stand in for a date more than 7 days later.
        handler.Answer("network");

        var answer = await GetAsync([Day(2026, 1, 23)], PlnUsd);

        answer[Day(2026, 1, 23)].ShouldFailWith(ErrorCodes.FxRateUnavailable, ErrorKind.Unavailable);
        handler.Requests.ShouldBeEmpty();
        (await StoredSetsAsync()).ShouldBeEmpty();
        (await StoredRangesAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task ADateEightDaysAfterToday_DoesNotStopTheOthersFromBeingFetched()
    {
        handler.Answer(Series(("2026-01-14", 4.2135m, 1.0912m)));

        var answer = await GetAsync([Day(2026, 1, 15), Day(2026, 1, 23)], PlnUsd);

        answer[Day(2026, 1, 15)].Value.RateDate.ShouldBe(Day(2026, 1, 14));
        answer[Day(2026, 1, 23)].ShouldFailWith(ErrorCodes.FxRateUnavailable, ErrorKind.Unavailable);
        handler.Requests.ShouldBe([$"{Address}2026-01-15..2026-01-15?base=EUR&symbols=PLN,USD"]);
    }

    [Fact]
    public async Task ADateSevenDaysAfterToday_IsStillFetched()
    {
        // 22 January is 7 days after Thursday 15 January and 8 after the newest publication (14 January): fetched,
        // and still a gap.
        handler.Answer(Series(("2026-01-14", 4.2135m, 1.0912m)));

        var answer = await GetAsync([Day(2026, 1, 22)], PlnUsd);

        answer[Day(2026, 1, 22)].ShouldFailWith(ErrorCodes.FxRateUnavailable, ErrorKind.Unavailable);
        handler.Requests.ShouldBe([$"{Address}2026-01-15..2026-01-15?base=EUR&symbols=PLN,USD"]);
    }

    [Fact]
    public async Task ARangeContainedInTwoRecordedOnes_IsNotRecordedAgain()
    {
        // Recorded before: 24 to 27 November and 28 November to 1 December. A fetch proving 25 November to
        // 1 December adds nothing.
        await ranges.InsertAsync(new FxRateRange(Guid.CreateVersion7(), FxRateRange.CurrentSchemaVersion, Currency.Eur, Day(2025, 11, 24), Day(2025, 11, 27), At(2025, 11, 28, 9)), Cancellation);
        await ranges.InsertAsync(new FxRateRange(Guid.CreateVersion7(), FxRateRange.CurrentSchemaVersion, Currency.Eur, Day(2025, 11, 28), Day(2025, 12, 1), At(2025, 12, 2, 9)), Cancellation);
        clock.Set(At(2025, 12, 2, 10));
        handler.Answer(Series(("2025-11-25", 4.2301m, 1.0954m), ("2025-11-26", 4.2301m, 1.0954m), ("2025-11-27", 4.2301m, 1.0954m), ("2025-11-28", 4.2301m, 1.0954m), ("2025-12-01", 4.2311m, 1.0961m)));

        var answer = await GetAsync([Day(2025, 11, 25)], PlnUsd);

        answer[Day(2025, 11, 25)].Value.RateDate.ShouldBe(Day(2025, 11, 25));
        (await StoredRangesAsync()).Count.ShouldBe(2);
    }

    [Fact]
    public async Task AfterAnUnpublishedMonday_TheRangeEndsOnSunday_AndMondayIsNotClaimed()
    {
        // Tuesday morning; Monday 19 January had no rate in the answer: a holiday or a late source. The weekend after
        // Friday is claimed, Monday is not: asking Monday later is fetched again, never answered by Friday.
        clock.Set(At(2026, 1, 20, 9));
        handler.Answer(Series(("2026-01-15", 4.2201m, 1.0944m), ("2026-01-16", 4.2301m, 1.0954m)));

        await GetAsync([Day(2026, 1, 15)], PlnUsd);
        clock.Set(At(2026, 1, 21, 9));
        handler.Answer("network");
        var later = await GetAsync([Day(2026, 1, 18), Day(2026, 1, 19)], PlnUsd);

        var range = (await StoredRangesAsync()).ShouldHaveSingleItem();
        range["to"].AsString.ShouldBe("2026-01-18");
        later[Day(2026, 1, 18)].Value.RateDate.ShouldBe(Day(2026, 1, 16));
        later[Day(2026, 1, 19)].ShouldFailWith(ErrorCodes.FxRateUnavailable, ErrorKind.Unavailable);
        handler.Requests[^1].ShouldBe($"{Address}2026-01-19..2026-01-21?base=EUR&symbols=PLN,USD");
    }

    [Fact]
    public async Task TheRanges_AreReadBeforeTheSets()
    {
        // A range is written after its sets, so reading the ranges first means every range seen has its sets visible.
        // The order is pinned by the commands the server receives.
        var finds = new List<string>();
        var settings = fixture.Client.Settings.Clone();
        settings.ClusterConfigurator = builder => builder.Subscribe<MongoDB.Driver.Core.Events.CommandStartedEvent>(started =>
        {
            if (started.CommandName == "find")
            {
                lock (finds)
                {
                    finds.Add(started.Command["find"].AsString);
                }
            }
        });
        using var client = new MongoClient(settings);
        var database = client.GetDatabase(fixture.DatabaseName);
        var watchedRates = new ReferenceCollection<FxRateSet>(database, ratesName);
        var watchedRanges = new ReferenceCollection<FxRateRange>(database, rangesName);
        var http = new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri(Address), Timeout = TimeSpan.FromMilliseconds(500) };
        var provider = new FrankfurterFxRateProvider(http, watchedRates, watchedRanges, clock, logs.CreateLogger<FrankfurterFxRateProvider>());
        handler.Answer("network");

        await provider.GetRatesOnAsync([Day(2025, 11, 30)], PlnUsd, Cancellation);

        List<string> seen;
        lock (finds)
        {
            seen = [.. finds];
        }

        seen.ShouldBe([rangesName, ratesName]);
    }

    [Fact]
    public async Task ExtraCurrenciesAndElements_AreIgnored()
    {
        clock.Set(At(2025, 12, 2, 10));
        handler.Answer("""{"amount":1.0,"base":"EUR","start_date":"2025-11-28","end_date":"2025-12-01","note":"x","rates":{"2025-11-28":{"CHF":0.93,"PLN":4.2301,"USD":1.0954},"2025-12-01":{"PLN":4.2311,"USD":1.0961}}}""");

        var answer = await GetAsync([Day(2025, 11, 30)], PlnUsd);

        answer[Day(2025, 11, 30)].Value.RateDate.ShouldBe(Day(2025, 11, 28));
        (await StoredSetsAsync())[0]["rates"].AsBsonDocument.Names.ShouldBe(["PLN", "USD"]);
    }

    [Fact]
    public async Task AFirstDayAfterTheRequestedStart_IsAccepted_AndEarlierDatesStayGaps()
    {
        // Before the source's first data the start moves forward.
        clock.Set(At(1999, 1, 6, 18));
        handler.Answer(Series(("1999-01-04", 4.0712m, 1.1789m), ("1999-01-05", 4.0245m, 1.179m), ("1999-01-06", 4.0185m, 1.1743m)));

        var answer = await GetAsync([Day(1998, 12, 31), Day(1999, 1, 5)], PlnUsd);

        answer[Day(1998, 12, 31)].ShouldFailWith(ErrorCodes.FxRateUnavailable, ErrorKind.Unavailable);
        answer[Day(1999, 1, 5)].Value.RateDate.ShouldBe(Day(1999, 1, 5));
        var range = (await StoredRangesAsync()).ShouldHaveSingleItem();
        range["from"].AsString.ShouldBe("1999-01-04");
        range["to"].AsString.ShouldBe("1999-01-05");
    }

    [Fact]
    public async Task Today_BeforePublication_IsAnsweredByTheLatestDay_AndThenWithoutARequest()
    {
        handler.Answer(Series(("2026-01-14", 4.2135m, 1.0912m)));

        var first = await GetAsync([Day(2026, 1, 15)], PlnUsd);
        clock.Advance(TimeSpan.FromHours(2));
        var second = await GetAsync([Day(2026, 1, 15)], PlnUsd);

        first[Day(2026, 1, 15)].Value.RateDate.ShouldBe(Day(2026, 1, 14));
        second[Day(2026, 1, 15)].Value.RateDate.ShouldBe(Day(2026, 1, 14));
        handler.Requests.ShouldBe([$"{Address}2026-01-15..2026-01-15?base=EUR&symbols=PLN,USD"]);

        // The range holds only the day before today: today's rate may still be published.
        var range = (await StoredRangesAsync()).ShouldHaveSingleItem();
        range["from"].AsString.ShouldBe("2026-01-14");
        range["to"].AsString.ShouldBe("2026-01-14");
    }

    [Fact]
    public async Task OnASaturday_FridaysStoredSet_IsRefreshedOnce_AndThenAnswersWithoutARequest()
    {
        // Friday's set was stored on Friday by a current fetch; on Saturday it is not "fetched today" until the
        // series fetch returns it again as its newest day.
        var friday = await StoreAsync(Day(2026, 1, 16), 4.2301m, 1.0954m, At(2026, 1, 16, 17));
        var before = (await StoredSetsAsync()).Single();
        clock.Set(At(2026, 1, 17, 10));
        handler.Answer(Series(("2026-01-16", 4.2301m, 1.0954m)));

        var first = await GetAsync([Day(2026, 1, 17)], PlnUsd);
        var second = await GetAsync([Day(2026, 1, 17)], PlnUsd);

        first[Day(2026, 1, 17)].Value.RateDate.ShouldBe(Day(2026, 1, 16));
        second[Day(2026, 1, 17)].Value.RateDate.ShouldBe(Day(2026, 1, 16));
        handler.Requests.ShouldBe([$"{Address}2026-01-17..2026-01-17?base=EUR&symbols=PLN,USD"]);
        var after = (await StoredSetsAsync()).ShouldHaveSingleItem();
        after["_id"].AsGuid.ShouldBe(friday.Id);
        after["rates"].ShouldBe(before["rates"]);
        after["fetchedAt"].ToUniversalTime().ShouldBe(clock.UtcNow.UtcDateTime);
    }

    [Fact]
    public async Task OnASaturday_AfterOneSuccessfulCall_FridayIsAnsweredOffline_WithoutARequest()
    {
        await StoreAsync(Day(2026, 1, 16), 4.2301m, 1.0954m, At(2026, 1, 16, 17));
        clock.Set(At(2026, 1, 17, 10));
        handler.Answer(Series(("2026-01-16", 4.2301m, 1.0954m)));
        await GetAsync([Day(2026, 1, 17)], PlnUsd);
        clock.Advance(TimeSpan.FromHours(5));
        handler.Answer("network");

        var answer = await GetAsync([Day(2026, 1, 17)], PlnUsd);

        answer[Day(2026, 1, 17)].Value.RateDate.ShouldBe(Day(2026, 1, 16));
        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task OnASaturday_AfterTheSeriesFetch_CurrentTotalsUseFriday_WithoutARequest()
    {
        await StoreAsync(Day(2026, 1, 16), 4.2301m, 1.0954m, At(2026, 1, 16, 17));
        clock.Set(At(2026, 1, 17, 10));
        handler.Answer(Series(("2026-01-16", 4.2301m, 1.0954m)));
        await GetAsync([Day(2026, 1, 17)], PlnUsd);

        var rate = (await Provider().GetRateAsync(Currency.Eur, Currency.Pln, Cancellation)).Value;

        rate.ShouldBe(new FxRate(Currency.Eur, Currency.Pln, 4.2301m, Day(2026, 1, 16)));
        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task OnlyTheNewestReturnedDay_HasItsFetchTimeRefreshed()
    {
        // Thursday and Friday were stored before; Wednesday is missing. The series returns all three: Wednesday is
        // inserted, Friday (the newest) is refreshed, Thursday keeps its fetch time.
        var storedAt = At(2026, 1, 16, 17);
        await StoreAsync(Day(2026, 1, 15), 4.2201m, 1.0944m, storedAt);
        await StoreAsync(Day(2026, 1, 16), 4.2301m, 1.0954m, storedAt);
        clock.Set(At(2026, 1, 17, 10));
        handler.Answer(Series(("2026-01-14", 4.2135m, 1.0912m), ("2026-01-15", 4.2201m, 1.0944m), ("2026-01-16", 4.2301m, 1.0954m)));

        var answer = await GetAsync([Day(2026, 1, 14), Day(2026, 1, 17)], PlnUsd);

        answer[Day(2026, 1, 14)].Value.RateDate.ShouldBe(Day(2026, 1, 14));
        answer[Day(2026, 1, 17)].Value.RateDate.ShouldBe(Day(2026, 1, 16));
        handler.Requests.ShouldBe([$"{Address}2026-01-14..2026-01-17?base=EUR&symbols=PLN,USD"]);
        var fetchedAt = (await StoredSetsAsync()).ToDictionary(set => set["date"].AsString, set => set["fetchedAt"].ToUniversalTime());
        fetchedAt["2026-01-14"].ShouldBe(clock.UtcNow.UtcDateTime);
        fetchedAt["2026-01-15"].ShouldBe(storedAt.UtcDateTime);
        fetchedAt["2026-01-16"].ShouldBe(clock.UtcNow.UtcDateTime);
    }

    [Fact]
    public async Task Today_IsNeverAnsweredByTheNewestStoredFallback()
    {
        // Wednesday's set was stored yesterday; today the source is down: today is a gap, not Wednesday's rate.
        var yesterday = At(2026, 1, 14, 17);
        var stored = new FxRateSet(Guid.CreateVersion7(yesterday), FxRateSet.CurrentSchemaVersion, Currency.Eur, Day(2026, 1, 14), new Dictionary<string, decimal> { ["PLN"] = 4.2135m, ["USD"] = 1.0912m }, yesterday);
        await rates.UpsertAsync(new BsonDocument { { "base", "EUR" }, { "date", "2026-01-14" } }, stored, Cancellation);
        handler.Answer("network");

        var answer = await GetAsync([Day(2026, 1, 15)], PlnUsd);

        answer[Day(2026, 1, 15)].ShouldFailWith(ErrorCodes.FxRateUnavailable, ErrorKind.Unavailable);
        handler.Requests.ShouldBe([$"{Address}2026-01-15..2026-01-15?base=EUR&symbols=PLN,USD"]);
    }

    [Fact]
    public async Task ADateAfterToday_IsAskedFromToday()
    {
        handler.Answer("network");

        var answer = await GetAsync([Day(2026, 1, 20)], PlnUsd);

        answer[Day(2026, 1, 20)].IsFailed.ShouldBeTrue();
        handler.Requests.ShouldBe([$"{Address}2026-01-15..2026-01-15?base=EUR&symbols=PLN,USD"]);
    }

    [Fact]
    public async Task ASetWithoutAnAskedCurrency_IsAGapForThatDate_AllOrNothing()
    {
        var at = At(2025, 11, 28, 16);
        var plnOnly = new FxRateSet(Guid.CreateVersion7(at), FxRateSet.CurrentSchemaVersion, Currency.Eur, Day(2025, 11, 28), new Dictionary<string, decimal> { ["PLN"] = 4.2301m }, at);
        await rates.UpsertAsync(new BsonDocument { { "base", "EUR" }, { "date", "2025-11-28" } }, plnOnly, Cancellation);

        var withUsd = await GetAsync([Day(2025, 11, 28)], [Currency.Eur, Currency.Pln, Currency.Usd]);
        var withoutUsd = await GetAsync([Day(2025, 11, 28)], [Currency.Eur, Currency.Pln]);

        withUsd[Day(2025, 11, 28)].ShouldFailWith(ErrorCodes.FxRateUnavailable, ErrorKind.Unavailable);
        withoutUsd[Day(2025, 11, 28)].Value.Rate(Currency.Eur, Currency.Pln).Rate.ShouldBe(4.2301m);
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task OneCurrency_IsIdentity_WithoutALookup()
    {
        var answer = await GetAsync([Day(2025, 11, 30), Day(2025, 11, 30), Day(2024, 2, 29)], [Currency.Pln, Currency.Pln]);

        answer.Count.ShouldBe(2);
        var monthEnd = answer[Day(2025, 11, 30)].Value;
        monthEnd.RateDate.ShouldBe(Day(2025, 11, 30));
        monthEnd.Rate(Currency.Pln, Currency.Pln).ShouldBe(new FxRate(Currency.Pln, Currency.Pln, 1m, Day(2025, 11, 30)));
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task NoCurrencies_IsIdentity_WithoutALookup()
    {
        var answer = await GetAsync([Day(2025, 11, 30)], []);

        answer[Day(2025, 11, 30)].Value.Currencies.ShouldBeEmpty();
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task NoDates_IsAnEmptyAnswer_WithoutALookup()
    {
        (await GetAsync([], PlnUsd)).ShouldBeEmpty();

        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheCallersCancellation_IsPassedOn_NotAGap()
    {
        using var caller = new CancellationTokenSource();
        handler.OnSend = caller.Cancel;
        handler.Answer("timeout");

        await Should.ThrowAsync<OperationCanceledException>(() => Provider().GetRatesOnAsync([Day(2025, 11, 30)], PlnUsd, caller.Token));

        logs.Lines.ShouldNotContain(line => line.Contains("request failed", StringComparison.Ordinal));
        (await StoredSetsAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task ASeriesSet_HasTheSameStoredShape_AsACurrentOne()
    {
        clock.Set(At(2025, 12, 2, 10));
        handler.Answer(Series(("2025-11-28", 4.2301m, 1.0954m)));

        await GetAsync([Day(2025, 11, 30)], PlnUsd);

        var stored = (await StoredSetsAsync()).ShouldHaveSingleItem();
        ByName(stored).ShouldBe(ByName(new BsonDocument
        {
            { "_id", stored["_id"] },
            { "schemaVersion", 1 },
            { "base", "EUR" },
            { "date", "2025-11-28" },
            { "rates", new BsonDocument { { "PLN", new BsonDecimal128(4.2301m) }, { "USD", new BsonDecimal128(1.0954m) } } },
            { "fetchedAt", new BsonDateTime(clock.UtcNow.UtcDateTime) },
        }));
        stored["_id"].AsBsonBinaryData.SubType.ShouldBe(BsonBinarySubType.UuidStandard);
        stored["_id"].AsGuid.Version.ShouldBe(7);
    }

    [Fact]
    public async Task ARecordedRange_HasItsExplicitStoredShape()
    {
        clock.Set(At(2025, 12, 2, 10));
        handler.Answer(Series(("2025-11-28", 4.2301m, 1.0954m), ("2025-12-01", 4.2311m, 1.0961m)));

        await GetAsync([Day(2025, 11, 30)], PlnUsd);

        var stored = (await StoredRangesAsync()).ShouldHaveSingleItem();
        stored.ShouldBe(new BsonDocument
        {
            { "_id", stored["_id"] },
            { "schemaVersion", 1 },
            { "base", "EUR" },
            { "from", "2025-11-28" },
            { "to", "2025-12-01" },
            { "recordedAt", new BsonDateTime(clock.UtcNow.UtcDateTime) },
        });
        stored["_id"].AsBsonBinaryData.SubType.ShouldBe(BsonBinarySubType.UuidStandard);
        stored["_id"].AsGuid.Version.ShouldBe(7);
    }

    public async ValueTask InitializeAsync()
    {
        await FxRateIndexInitializer.CreateIndexAsync(fixture.Database, ratesName, Cancellation);
        await FxRateRangeIndexInitializer.CreateIndexAsync(fixture.Database, rangesName, Cancellation);
        rates = new ReferenceCollection<FxRateSet>(fixture.Database, ratesName);
        ranges = new ReferenceCollection<FxRateRange>(fixture.Database, rangesName);
    }

    public ValueTask DisposeAsync()
    {
        handler.Dispose();
        logs.Dispose();
        return ValueTask.CompletedTask;
    }

    private static DateOnly Day(int year, int month, int day) => new(year, month, day);

    private static DateOnly Parse(string date) => DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateTimeOffset At(int year, int month, int day, int hour) => new(year, month, day, hour, 0, 0, TimeSpan.Zero);

    private static DateOnly LastWeekdayOnOrBefore(DateOnly date)
    {
        while (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            date = date.AddDays(-1);
        }

        return date;
    }

    private static BsonDocument ByName(BsonDocument document) => new(document.OrderBy(element => element.Name, StringComparer.Ordinal));

    // The real answer for 2024-03-24..2024-04-03, as Frankfurter sent it on 7 Dec 2026.
    private static string Recorded()
    {
        using var stream = typeof(FrankfurterRateSeriesTests).Assembly.GetManifestResourceStream(RecordedEaster)
            ?? throw new InvalidOperationException($"The fixture {RecordedEaster} is not embedded.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    // A time-series answer with invented rates.
    private static string Series(params (string Date, decimal Pln, decimal Usd)[] days) =>
        "{\"amount\":1.0,\"base\":\"EUR\",\"rates\":{"
        + string.Join(',', days.Select(day => string.Create(CultureInfo.InvariantCulture, $"\"{day.Date}\":{{\"PLN\":{day.Pln},\"USD\":{day.Usd}}}")))
        + "}}";

    // Every weekday from first through last, with invented rates.
    private static string Weekdays(DateOnly first, DateOnly last)
    {
        var days = new List<(string, decimal, decimal)>();
        for (var date = first; date <= last; date = date.AddDays(1))
        {
            if (date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
            {
                days.Add((date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), 4m + ((date.DayNumber % 100) / 1000m), 1m + ((date.DayNumber % 50) / 1000m)));
            }
        }

        return Series([.. days]);
    }

    // A set as a current fetch stores it.
    private async Task<FxRateSet> StoreAsync(DateOnly date, decimal pln, decimal usd, DateTimeOffset fetchedAt)
    {
        var set = new FxRateSet(Guid.CreateVersion7(fetchedAt), FxRateSet.CurrentSchemaVersion, Currency.Eur, date, new Dictionary<string, decimal> { ["PLN"] = pln, ["USD"] = usd }, fetchedAt);
        await rates.UpsertAsync(new BsonDocument { { "base", "EUR" }, { "date", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) } }, set, Cancellation);
        return set;
    }

    private async Task<IReadOnlyDictionary<DateOnly, Result<FxRatesOn>>> GetAsync(DateOnly[] dates, Currency[] currencies) =>
        await Provider().GetRatesOnAsync(dates, currencies, Cancellation);

    // A new provider per call, as the Api creates one per request; the stored rates and ranges connect them.
    private FrankfurterFxRateProvider Provider()
    {
        var http = new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri(Address), Timeout = TimeSpan.FromMilliseconds(500) };
        return new FrankfurterFxRateProvider(http, rates, ranges, clock, logs.CreateLogger<FrankfurterFxRateProvider>());
    }

    private Task<List<BsonDocument>> StoredSetsAsync() =>
        fixture.Database.GetCollection<BsonDocument>(ratesName).Find(FilterDefinition<BsonDocument>.Empty).Sort(new BsonDocument("date", 1)).ToListAsync(Cancellation);

    private Task<List<BsonDocument>> StoredRangesAsync() =>
        fixture.Database.GetCollection<BsonDocument>(rangesName).Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(Cancellation);
}
