using CsCheck;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Domain.Tests.State;

/// <summary>
/// A goal's forecast (plan 2 step 25, C16) against a replayed oracle: month by month today moves forward, every plan of the bucket is paid
/// what it has due with a linked deposit, and the real state builder says when <c>NetContributed</c> reaches the limit. Waivers are in the
/// history too, each one accepted when written (at most <see cref="PlanSchedule.ShortfallAt"/>).
/// </summary>
public class GoalForecastPropertyTests
{
    private static readonly DateOnly Today = new(2026, 3, 15);
    private static readonly YearMonth Current = new(2026, 3);

    // How many months ahead the oracle walks: each one replays the journal.
    private const int Horizon = 48;

    private sealed record PlanShape(
        int Amount,
        int Start,
        int? Length,
        (int Offset, int? Length, bool Shift)? Pause,
        (int Offset, int Amount)? Change,
        (int Month, int Amount)? Paid,
        (int Month, int Amount)? Waived);

    private sealed record Shape(PlanShape[] Plans, int Limit, int LimitMonth, int Opening, int? EarlierLimit);

    private static Gen<Shape> Shapes()
    {
        var plan = Gen.Select(
            Gen.Select(Gen.Int[1, 400], Gen.Int[-8, 4], Gen.Int[-6, 24].Select(months => months < 0 ? (int?)null : months)),
            Gen.Select(Gen.Int[0, 3], Gen.Int[0, 10], Gen.Int[0, 5], Gen.Bool)
                .Select((use, offset, length, shift) => use == 0 ? ((int, int?, bool)?)(offset, length == 0 ? null : length, shift) : null),
            Gen.Select(Gen.Bool, Gen.Int[0, 12], Gen.Int[1, 400]).Select((use, offset, amount) => use ? ((int, int)?)(offset, amount) : null),
            Gen.Select(Gen.Bool, Gen.Int[-6, 0], Gen.Int[1, 2000]).Select((use, month, amount) => use ? ((int, int)?)(month, amount) : null),
            Gen.Select(Gen.Bool, Gen.Int[-6, 0], Gen.Int[1, 3000]).Select((use, month, amount) => use ? ((int, int)?)(month, amount) : null),
            (basic, pause, change, paid, waived) => new PlanShape(basic.Item1, basic.Item2, basic.Item3, pause, change, paid, waived));

        return Gen.Select(plan.Array[1, 3], Gen.Int[100, 6000], Gen.Int[-10, 0], Gen.Int[0, 1500], Gen.Int[-3000, 6000].Select(value => value <= 0 ? (int?)null : value),
            (plans, limit, limitMonth, opening, earlier) => new Shape(plans, limit, limitMonth, opening, earlier));
    }

    [Fact]
    public void TheForecast_IsTheMonthAReplayPayingExactlyWhatIsDueReachesTheLimit() =>
        Shapes().Sample(
            shape =>
            {
                var (journal, entries) = Build(shape);
                var forecast = Forecast(journal, entries);
                var within = forecast is { } month && month <= Current.AddMonths(Horizon) ? forecast : null;

                Replayed(journal, entries, shape.Limit).ShouldBe(within);
            },
            iter: 300);

    private static (LimitJournal Journal, List<JournalEntry> Entries) Build(Shape shape)
    {
        var journal = new LimitJournal(Today);
        var entries = new List<JournalEntry> { journal.Limit(journal.Cushion, shape.Limit, Day(shape.LimitMonth)) };
        if (shape.EarlierLimit is { } earlier)
        {
            entries.Add(journal.Limit(journal.Cushion, earlier, Day(shape.LimitMonth - 3)));
        }

        if (shape.Opening > 0)
        {
            entries.Add(journal.Opening(journal.Cushion, shape.Opening, Day(-10)));
        }

        foreach (var plan in shape.Plans)
        {
            var from = Current.AddMonths(plan.Start);
            var created = journal.Plan(journal.Cushion, plan.Amount, from, plan.Length is { } length ? from.AddMonths(length) : null);
            entries.Add(created);
            if (plan.Pause is { } pause)
            {
                var pausedFrom = from.AddMonths(pause.Offset);
                entries.Add(journal.Pause(created, pausedFrom, pause.Length is { } months ? pausedFrom.AddMonths(months - 1) : null, pause.Shift ? PauseMode.Shift : PauseMode.Skip));
            }

            if (plan.Change is { } change)
            {
                entries.Add(journal.Change(created, change.Amount, from.AddMonths(change.Offset)));
            }

            if (plan.Paid is { } paid)
            {
                entries.Add(journal.Deposit(journal.Cushion, paid.Amount, Day(paid.Month), created));
            }

            // As the handler accepts it: at most the shortfall at its date, with what is in the journal by then.
            if (plan.Waived is { } waived)
            {
                var date = Day(waived.Month);
                var found = journal.Replay([.. entries]).FindPlan(created.PlanId)!;
                var amount = Math.Min(waived.Amount, PlanSchedule.ShortfallAt(found, YearMonth.FromDate(date)).Amount);
                if (amount > 0m)
                {
                    entries.Add(journal.Waive(created, amount, date));
                }
            }
        }

        return (journal, entries);
    }

    private static YearMonth? Forecast(LimitJournal journal, List<JournalEntry> entries) =>
        journal.Replay([.. entries]).GoalOf(journal.Cushion.WithTargetMonth(Current))!.ForecastMonth;

    private static YearMonth? Replayed(LimitJournal journal, List<JournalEntry> entries, int limit)
    {
        var all = entries.ToList();
        var month = Current;
        for (var ahead = 0; ahead <= Horizon; ahead++, month = month.Next())
        {
            var day = ahead == 0 ? Today : month.FirstDay.AddDays(14);
            var state = BudgetState.Replay([journal.Cushion], all, day);
            var payments = state.Plans
                .Select(plan => (plan.PlanId, Due: state.StandingOf(plan).DueNow))
                .Where(plan => plan.Due.Amount > 0m)
                .Select(plan => journal.Pay(journal.Cushion, plan.Due, day, plan.PlanId))
                .ToList();
            all.AddRange(payments);

            var held = BudgetState.Replay([journal.Cushion], all, day).BalanceOf(journal.Cushion.BucketId).NetContributed;
            if (held.Amount >= limit)
            {
                return month;
            }
        }

        return null;
    }

    private static DateOnly Day(int monthsFromCurrent) => new DateOnly(2026, 3, 10).AddMonths(monthsFromCurrent);
}
