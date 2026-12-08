using CsCheck;
using FinTrack.Shared.Infrastructure.Fx;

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
public class FxRateCoveragePropertyTests
{
    private const int CalendarDays = 200;
    private const int HistoryDays = 150;
    private const int MinutesPerDay = 24 * 60;

    private static readonly DateOnly FirstDay = new(2024, 1, 1);
    private static readonly DateTimeOffset FirstInstant = new(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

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

    private static DateOnly DayOf(DateTimeOffset instant) => DateOnly.FromDateTime(instant.UtcDateTime);

    private sealed record Fetch(int Minute, bool Series, int StartBack, bool Late);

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
    private sealed class Store
    {
        private readonly Dictionary<DateOnly, StoredRateDate> sets = [];
        private readonly List<RecordedRange> ranges = [];

        public IReadOnlyCollection<StoredRateDate> Sets => sets.Values;

        public IReadOnlyCollection<RecordedRange> Ranges => ranges;

        // Late series fetches that missed a published weekday right after their last day, so the range stopped there.
        public int LateRangesNarrowed { get; private set; }

        // The latest rates: an upsert of that rate date, fetched now.
        public void CurrentFetch(Calendar calendar, DateTimeOffset at)
        {
            if (calendar.LatestPublishedAsOf(at) is { } latest)
            {
                sets[latest] = new StoredRateDate(latest, DayOf(at));
            }
        }

        // The time series from start to today, as the source shows it (a late source: as of Lag before the fetch):
        // the start moves back to the last publication on or before it (or forward to the first one), the end stops
        // at the last publication. An answer with days more than 6 apart is refused, as the provider does. Then:
        // insert-only, the newest returned day's fetch day refreshed, and the range, all by this model's own rules.
        public void SeriesFetch(Calendar calendar, DateTimeOffset at, DateOnly start, bool late)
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
                return;
            }

            var returned = Enumerable.Range(first, todayIndex - first + 1).Where(index => calendar.IsPublishedBy(index, seen)).ToList();
            if (returned.Zip(returned.Skip(1)).Any(pair => pair.Second - pair.First > 6))
            {
                return;
            }

            foreach (var index in returned)
            {
                var date = FirstDay.AddDays(index);
                sets.TryAdd(date, new StoredRateDate(date, today));
            }

            var last = FirstDay.AddDays(returned[^1]);
            sets[last] = new StoredRateDate(last, today);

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
        }
    }
}
