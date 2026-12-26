using CsCheck;
using FinTrack.Shared.Infrastructure.Fx;
using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Shared.Tests.Fx;

/// <summary>
/// The coverage rule against its own model (plan 2 C5): a random publication calendar (weekends, holidays, an
/// Easter-like run of four days, now and then eight days or more without publication, each day published at
/// its own hour) and a random history of current fetches and time-series fetches simulated on it, some against a
/// late source that has not yet shown the newest weekdays. The model stores and records ranges by its own rules
/// (insert-only, the newest returned day refreshed, the range ending at the last returned day plus the weekend days
/// right after it). Every date the rule answers must be answered with the rate date that is truly in force, as the
/// calendar says; the code under test never computes the expected value.
/// </summary>
/// <remarks>
/// Per currency (plan 2 C28): every currency but the first has a first day, a hole and perhaps a retirement, and
/// fetches before an upgrade are those of a build that asked for two currencies only and refused an answer without one
/// of them. A lookup then follows the provider's steps: ask from the earliest day needed, fill what is stored, answer.
/// </remarks>
public class FxRateCoveragePropertyTests
{
    private const int CalendarDays = 200;
    private const int HistoryDays = 150;
    private const int MinutesPerDay = 24 * 60;

    private static readonly DateOnly FirstDay = new(2024, 1, 1);
    private static readonly DateTimeOffset FirstInstant = new(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

    // What a build before the upgrade asked for, and what a build asks for after it.
    private static readonly Currency[] OldQuoted = [Currency.Pln, Currency.Usd];
    private static readonly Currency[] Quoted = [Currency.Pln, Currency.Usd, Currency.Cny, Currency.Huf];

    // First day, hole (start and length) and retirement of each currency after the first, as day indexes; half of the
    // currencies are never retired.
    private static readonly Gen<Life[]> Lives =
        Gen.Select(
            Gen.Int[0, 80],
            Gen.Int[0, HistoryDays],
            Gen.Int[0, 12],
            Gen.Int[60, HistoryDays * 2],
            (first, holeStart, holeLength, retired) => new Life(first, holeStart, holeLength, retired))
        .Array[Quoted.Length - 1];

    private static readonly Gen<Calendar> Calendars =
        Gen.Select(
            Gen.Int[0, 19].Array[CalendarDays],
            Gen.Int[13, 18].Array[CalendarDays],
            Gen.Int[0, CalendarDays - 10],
            Gen.Int[0, 2],
            Gen.Int[0, CalendarDays - 15].Array[2],
            Gen.Int[8, 12].Array[2],
            (holidays, hours, easter, longRuns, longRunStarts, longRunLengths) =>
                Calendar.Of(holidays, hours, easter, longRunStarts.Zip(longRunLengths).Take(longRuns)));

    // A late source answers a time series as it stood this long before the fetch: it can miss the newest weekdays.
    private static readonly TimeSpan Lag = TimeSpan.FromHours(30);

    // One series fetch in five meets a late source.
    private static readonly Gen<Fetch> Fetches =
        Gen.Select(
            Gen.Int[0, (HistoryDays * MinutesPerDay) - 1],
            Gen.Bool,
            Gen.Int[0, 40],
            Gen.Int[0, 4],
            (minute, series, startBack, late) => new Fetch(minute, series, startBack, late == 0));

    private static readonly Gen<(Calendar Calendar, Fetch[] Fetches, int QueryAfter)> Scenarios =
        Gen.Select(Calendars, Fetches.Array[0, 15], Gen.Int[0, 5 * MinutesPerDay], (calendar, fetches, queryAfter) => (calendar, fetches, queryAfter));

    // An upgrade right after the last fetch, so that everything stored is from the old build.
    private const int AfterTheLastFetch = int.MaxValue;

    // Every second history ends with the upgrade, and one lookup in five finds the source down.
    private static readonly Gen<(Calendar Calendar, Life[] Lives, Fetch[] Fetches, int Upgrade, int QueryAfter, int DaysBack, int Asked, bool Offline)> LookupScenarios =
        Gen.Select(
            Calendars,
            Lives,
            Fetches.Array[0, 10],
            Gen.OneOf(Gen.Int[0, HistoryDays * MinutesPerDay], Gen.Const(AfterTheLastFetch)),
            Gen.Int[0, 5 * MinutesPerDay],
            Gen.Int[0, 30],
            Gen.Select(Gen.Int[1, (1 << 4) - 1], Gen.Int[0, 4]),
            (calendar, lives, fetches, upgrade, queryAfter, daysBack, last) => (calendar, lives, fetches, upgrade, queryAfter, daysBack, last.Item1, last.Item2 == 0));

    [Fact]
    public void EveryAnsweredDate_HasTheRateDateTrulyInForce()
    {
        var counts = new int[4];

        Scenarios.Sample(
            scenario =>
            {
                var (calendar, fetches, queryAfter) = scenario;
                var store = new Store();
                var ordered = fetches.OrderBy(fetch => fetch.Minute).ToList();
                foreach (var fetch in ordered)
                {
                    var at = FirstInstant.AddMinutes(fetch.Minute);
                    if (fetch.Series)
                    {
                        store.SeriesFetch(calendar, at, DayOf(at).AddDays(-fetch.StartBack), fetch.Late);
                    }
                    else
                    {
                        store.CurrentFetch(calendar, at);
                    }
                }

                Interlocked.Add(ref counts[3], store.LateRangesNarrowed);
                var now = FirstInstant.AddMinutes((ordered.Count == 0 ? 0 : ordered[^1].Minute) + queryAfter);
                var today = DayOf(now);
                for (var date = FirstDay.AddDays(-3); date <= today.AddDays(3); date = date.AddDays(1))
                {
                    var answered = FxRateCoverage.RateDateFor(date, today, store.Sets, store.Ranges);
                    if (answered is not { } rateDate)
                    {
                        continue;
                    }

                    if (date < today)
                    {
                        // Every publication up to the date happened before today: the rate in force is final.
                        rateDate.ShouldBe(calendar.LastPublishedOnOrBefore(date)!.Value, $"asked {date:yyyy-MM-dd}, today {today:yyyy-MM-dd}");
                        Interlocked.Increment(ref counts[rateDate == date ? 0 : 1]);
                    }
                    else
                    {
                        // On or after today, as current totals: the newest publication the source showed at some
                        // moment today (a late source shows it as of up to Lag earlier).
                        rateDate.ShouldBeLessThanOrEqualTo(date);
                        calendar.IsPublished(rateDate).ShouldBeTrue();
                        rateDate.ShouldBeLessThanOrEqualTo(calendar.LatestPublishedAsOf(now)!.Value);
                        if (calendar.LatestPublishedAsOf(new DateTimeOffset(today.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) - Lag) is { } startOfToday)
                        {
                            rateDate.ShouldBeGreaterThanOrEqualTo(startOfToday);
                        }

                        Interlocked.Increment(ref counts[2]);
                    }
                }
            },
            iter: 500);

        // The property is not empty: past dates are answered by their own set, by an earlier one through ranges,
        // today by the newest set fetched today, and a late source made a range stop at its last returned day.
        counts.ShouldAllBe(count => count > 0);
    }

    [Fact]
    public void EveryLookup_AnswersTheTrueRates_AndAGapAfterASuccessfulFetch_WasNotPublished()
    {
        var counts = new int[5];

        LookupScenarios.Sample(
            scenario =>
            {
                var (calendar, lives, fetches, upgrade, queryAfter, daysBack, askedMask, offline) = scenario;
                var source = new Publications(lives);
                var store = new Store(source);
                var ordered = fetches.OrderBy(fetch => fetch.Minute).ToList();
                foreach (var fetch in ordered)
                {
                    var at = FirstInstant.AddMinutes(fetch.Minute);
                    var old = fetch.Minute < upgrade;
                    if (fetch.Series)
                    {
                        store.SeriesFetch(calendar, at, DayOf(at).AddDays(-fetch.StartBack), fetch.Late, old);
                    }
                    else
                    {
                        store.CurrentFetch(calendar, at, old);
                    }
                }

                // The lookup, made after the upgrade: the last days and one after today, for some of the currencies.
                var lastFetch = ordered.Count == 0 ? 0 : ordered[^1].Minute;
                var now = FirstInstant.AddMinutes((upgrade == AfterTheLastFetch ? lastFetch : Math.Max(lastFetch, upgrade)) + queryAfter);
                var today = DayOf(now);
                var dates = Enumerable.Range(-daysBack, daysBack + 2).Select(today.AddDays).ToList();
                var asked = Quoted.Where((_, index) => (askedMask & (1 << index)) != 0).ToList();
                bool Settles(DateOnly rateDate) => asked.TrueForAll(store.Set(rateDate).Knows);

                var before = store.Sets;
                var start = dates.Select(date => FxRateCoverage.FetchFrom(date, today, before, store.Ranges, Settles)).Min();
                var fetched = start is { } from && !offline && store.SeriesFetch(calendar, now, from, late: false, old: false);

                var stamps = store.Sets;
                foreach (var date in dates)
                {
                    if (FxRateCoverage.RateDateFor(date, today, stamps, store.Ranges) is not { } rateDate)
                    {
                        continue;
                    }

                    var set = store.Set(rateDate);
                    foreach (var currency in asked)
                    {
                        var index = Calendar.Index(rateDate);
                        if (set.Rates.TryGetValue(currency.Code, out var rate))
                        {
                            source.Publishes(currency, index).ShouldBeTrue();
                            rate.ShouldBe(Publications.Rate(currency, index));
                            Interlocked.Increment(ref counts[0]);
                        }
                        else if (set.Knows(currency))
                        {
                            source.Publishes(currency, index).ShouldBeFalse($"{currency} on {rateDate:yyyy-MM-dd}");
                            Interlocked.Increment(ref counts[1]);
                        }
                        else
                        {
                            // Never asked for: possible only when the source was down or its answer refused.
                            fetched.ShouldBeFalse($"{currency} on {rateDate:yyyy-MM-dd} is still unknown after a fetch");
                            start.ShouldNotBeNull();
                            Interlocked.Increment(ref counts[2]);
                        }
                    }
                }

                Interlocked.Add(ref counts[3], store.Filled);
                Interlocked.Add(ref counts[4], store.RefusedByTheOldBuild);
            },
            iter: 500);

        // The property is not empty: true rates, gaps that were not published, gaps the source did not settle, old sets
        // that gained a currency, and answers the old build refused.
        counts.ShouldAllBe(count => count > 0, string.Join(' ', counts));
    }

    private static DateOnly DayOf(DateTimeOffset instant) => DateOnly.FromDateTime(instant.UtcDateTime);

    private sealed record Fetch(int Minute, bool Series, int StartBack, bool Late);

    /// <summary>When the source publishes one currency, as day indexes.</summary>
    private sealed record Life(int First, int HoleStart, int HoleLength, int Retired)
    {
        public bool Includes(int index) => index >= First && index < Retired && (index < HoleStart || index >= HoleStart + HoleLength);
    }

    /// <summary>Which currencies a published day holds, and their true rates; the first currency is always there.</summary>
    private sealed class Publications(IReadOnlyList<Life> lives)
    {
        public bool Publishes(Currency currency, int index) =>
            Array.IndexOf(Quoted, currency) is var position && (position == 0 || lives[position - 1].Includes(index));

        public static decimal Rate(Currency currency, int index) => (10m * (Array.IndexOf(Quoted, currency) + 1)) + (index / 1000m);
    }

    /// <summary>Which days the source publishes, and at which hour (UTC) of the day.</summary>
    private sealed class Calendar
    {
        private readonly bool[] published;
        private readonly int[] hours;

        private Calendar(bool[] published, int[] hours)
        {
            this.published = published;
            this.hours = hours;
        }

        public static Calendar Of(int[] holidays, int[] hours, int easter, IEnumerable<(int Start, int Length)> longRuns)
        {
            var published = new bool[CalendarDays];
            for (var index = 0; index < CalendarDays; index++)
            {
                var day = FirstDay.AddDays(index).DayOfWeek;
                published[index] = day is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && holidays[index] != 0;
            }

            // Easter-like: the Friday on or after the position and the Monday after it, with the weekend between.
            var friday = easter;
            while (FirstDay.AddDays(friday).DayOfWeek != DayOfWeek.Friday)
            {
                friday++;
            }

            published[friday] = false;
            published[friday + 3] = false;

            foreach (var (start, length) in longRuns)
            {
                for (var index = start; index < start + length; index++)
                {
                    published[index] = false;
                }
            }

            return new Calendar(published, hours);
        }

        public bool IsPublished(DateOnly date) => Index(date) is var index && index >= 0 && index < CalendarDays && published[index];

        public DateTimeOffset PublishedAt(int index) => FirstInstant.AddDays(index).AddHours(hours[index]);

        public bool IsPublishedBy(int index, DateTimeOffset instant) =>
            index >= 0 && index < CalendarDays && published[index] && PublishedAt(index) <= instant;

        // The rate in force on a day once everything up to it is published.
        public DateOnly? LastPublishedOnOrBefore(DateOnly date)
        {
            for (var index = Math.Min(Index(date), CalendarDays - 1); index >= 0; index--)
            {
                if (published[index])
                {
                    return FirstDay.AddDays(index);
                }
            }

            return null;
        }

        // What the source's latest rates are at an instant.
        public DateOnly? LatestPublishedAsOf(DateTimeOffset instant)
        {
            for (var index = CalendarDays - 1; index >= 0; index--)
            {
                if (IsPublishedBy(index, instant))
                {
                    return FirstDay.AddDays(index);
                }
            }

            return null;
        }

        public static int Index(DateOnly date) => date.DayNumber - FirstDay.DayNumber;
    }

    /// <summary>What the provider stores, as the source would answer each fetch at its instant.</summary>
    private sealed class Store(Publications? source = null)
    {
        private readonly Publications source = source ?? new Publications([.. Quoted.Skip(1).Select(_ => new Life(0, 0, 0, int.MaxValue))]);
        private readonly Dictionary<DateOnly, FxRateSet> sets = [];
        private readonly List<RecordedRange> ranges = [];

        public IReadOnlyCollection<StoredRateDate> Sets => [.. sets.Values.Select(set => new StoredRateDate(set.Date, DayOf(set.FetchedAt)))];

        // Stored sets that gained a rate, and answers the old build refused because a currency was absent.
        public int Filled { get; private set; }

        public int RefusedByTheOldBuild { get; private set; }

        public FxRateSet Set(DateOnly rateDate) => sets[rateDate];

        public IReadOnlyCollection<RecordedRange> Ranges => ranges;

        // Late series fetches that missed a published weekday right after their last day, so the range stopped there.
        public int LateRangesNarrowed { get; private set; }

        // The latest rates: an upsert of that rate date, fetched now.
        public void CurrentFetch(Calendar calendar, DateTimeOffset at, bool old = false)
        {
            if (calendar.LatestPublishedAsOf(at) is { } latest && Accepts([Calendar.Index(latest)], old))
            {
                sets[latest] = Answered(Calendar.Index(latest), at, old);
            }
        }

        // The old build refused an answer that left out one of its currencies.
        private bool Accepts(IReadOnlyList<int> days, bool old)
        {
            if (!old || days.All(index => OldQuoted.All(currency => source.Publishes(currency, index))))
            {
                return true;
            }

            RefusedByTheOldBuild++;
            return false;
        }

        // One day as the build that fetched it stores it; the old one could not say what was not published.
        private FxRateSet Answered(int index, DateTimeOffset at, bool old)
        {
            var quoted = old ? OldQuoted : Quoted;
            var published = quoted.Where(currency => source.Publishes(currency, index)).ToDictionary(currency => currency.Code, currency => Publications.Rate(currency, index));
            return new FxRateSet(Guid.Empty, FxRateSet.CurrentSchemaVersion, Currency.Eur, FirstDay.AddDays(index), published, at)
            {
                NotPublished = [.. quoted.Select(currency => currency.Code).Where(code => !published.ContainsKey(code))],
            };
        }

        // The time series from start to today, as the source shows it (a late source: as of Lag before the fetch):
        // the start moves back to the last publication on or before it (or forward to the first one), the end stops
        // at the last publication. An answer with days more than 6 apart is refused, as the provider does. Then:
        // insert-only, a stored set filled (the rule under test, by the new build only), the newest returned day's fetch
        // day refreshed, and the range, all by this model's own rules. False when nothing was stored.
        public bool SeriesFetch(Calendar calendar, DateTimeOffset at, DateOnly start, bool late, bool old = false)
        {
            var seen = late ? at - Lag : at;
            var today = DayOf(at);
            var startIndex = Calendar.Index(start);
            var todayIndex = Calendar.Index(today);

            var first = -1;
            for (var index = Math.Min(startIndex, todayIndex); index >= 0; index--)
            {
                if (calendar.IsPublishedBy(index, seen))
                {
                    first = index;
                    break;
                }
            }

            if (first < 0)
            {
                for (var index = Math.Max(startIndex, 0); index <= todayIndex; index++)
                {
                    if (calendar.IsPublishedBy(index, seen))
                    {
                        first = index;
                        break;
                    }
                }
            }

            if (first < 0)
            {
                return false;
            }

            var returned = Enumerable.Range(first, todayIndex - first + 1).Where(index => calendar.IsPublishedBy(index, seen)).ToList();
            if (returned.Zip(returned.Skip(1)).Any(pair => pair.Second - pair.First > 6) || !Accepts(returned, old))
            {
                return false;
            }

            foreach (var index in returned)
            {
                var date = FirstDay.AddDays(index);
                var answered = Answered(index, at, old);
                if (!sets.TryAdd(date, answered) && !old)
                {
                    var filled = sets[date].FilledWith(answered);
                    Filled += filled.Rates.Count > sets[date].Rates.Count ? 1 : 0;
                    sets[date] = filled;
                }
            }

            var last = FirstDay.AddDays(returned[^1]);
            sets[last] = sets[last] with { FetchedAt = at };

            // The range: from the first returned day to the last returned day, extended over the Saturdays and Sundays
            // right after it, never past yesterday.
            var yesterday = today.AddDays(-1);
            var to = last < yesterday ? last : yesterday;
            while (to < yesterday && to.AddDays(1).DayOfWeek is (DayOfWeek.Saturday or DayOfWeek.Sunday))
            {
                to = to.AddDays(1);
            }

            var from = FirstDay.AddDays(first);
            if (to >= from)
            {
                ranges.Add(new RecordedRange(from, to));
            }

            if (late && to == last && last < yesterday && calendar.IsPublishedBy(Calendar.Index(last) + 1, at))
            {
                LateRangesNarrowed++;
            }

            return true;
        }
    }
}
