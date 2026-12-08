using CsCheck;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Plans;
using FinTrack.Budget.Application.Tests.Reports;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using ContractPauseMode = FinTrack.Budget.Contracts.V1.Plans.PauseMode;
using DomainPlans = FinTrack.Budget.Domain.Plans;

namespace FinTrack.Budget.Application.Tests.Plans;

/// <summary>
/// The properties of plan 2 step 10 (C12) on random plans (one to four, starting from three months back to next month, some with an end)
/// and a random bulk pause (months from three back to two ahead, open or closed, shift or skip, a random subset of the plans), through the
/// real handlers: (1) an accepted <c>PausePlans</c> leaves what every plan accrued in each month before the current one unchanged
/// (invariant 6, with the accruals read from the plans rebuilt from the journal, apart from the writer's own check); (2) a refusal because
/// of a month that has passed names the plan whose single pause is refused with the same month; (3) each pause an accepted bulk wrote can
/// be changed alone (a later last month), and each pause written alone can be changed in bulk, in one group. Today is 8 December 2026.
/// </summary>
public class BulkPausePropertyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 8);
    private static readonly YearMonth Current = new(2026, 12);

    // A plan's start (months from the current one), its end (months after the start; negative: none) and the amount.
    private sealed record PlanSpec(int Start, int EndAfter, long Units);

    // LimitUnits: the bucket's limit in hundredths; zero or less: none. A limit caps what the plans accrue together (B12).
    private sealed record Spec(PlanSpec[] Plans, int From, int Length, bool Shift, int Mask, long LimitUnits);

    private static readonly Gen<PlanSpec> PlanSpecs = Gen.Select(Gen.Int[-3, 1], Gen.Int[-1, 4], Gen.Long[100, 90_000], (start, end, units) => new PlanSpec(start, end, units));

    // A length below zero: open-ended. About half the samples have a limit, from nothing to a little above what the plans give in a month.
    private static readonly Gen<Spec> Specs = Gen.Select(
        PlanSpecs.Array[1, 4],
        Gen.Int[-3, 2],
        Gen.Int[-1, 2],
        Gen.Bool,
        Gen.Int[1, 15],
        Gen.Long[-100_000, 150_000],
        (plans, from, length, shift, mask, limit) => new Spec(plans, from, length, shift, mask, limit));

    [Fact]
    public void AnAcceptedBulkPause_ChangesNoMonthThatHasPassed_AndEveryPauseCanBeChangedAlone() =>
        Specs.Sample(spec =>
        {
            var world = new World(spec);
            var before = world.Accruals();
            var command = world.BulkPause();

            var result = world.Budget.Send(command);
            if (result.IsFailed)
            {
                world.CheckRefusal(command, result);
                return;
            }

            // Invariant 6, from the plans rebuilt from the journal.
            var after = world.Accruals();
            foreach (var key in before.Keys)
            {
                after[key].ShouldBe(before[key], $"plan {key.Plan} changed in {key.Month}");
            }

            // Each pause just written can be changed alone: the same months and mode, a later last month.
            foreach (var line in command.Lines)
            {
                var pause = world.PauseOf(line.PlanId, line.PauseId);
                var single = new ChangePlanPause(Guid.CreateVersion7(), line.PlanId, line.PauseId, pause.From, Extended(pause.To), command.Mode, Today, null, []);
                var changed = world.Budget.Send(single);
                changed.IsSuccess.ShouldBeTrue($"the pause {line.PauseId} of plan {line.PlanId} could not be changed alone: {Codes(changed)}");
            }
        });

    [Fact]
    public void ASinglePause_CanBeChangedInBulk_WithAnotherInTheSameGroup() =>
        Specs.Sample(spec =>
        {
            var world = new World(spec);
            var singles = new List<(Guid Plan, Guid Pause, DomainPlans.PlanPause Values)>();
            foreach (var plan in world.Chosen)
            {
                var id = Guid.CreateVersion7();
                var written = world.Budget.Send(new PausePlan(id, plan, Month(spec.From), Last(spec), spec.Shift ? ContractPauseMode.Shift : ContractPauseMode.Skip, Today, null, []));
                if (written.IsSuccess)
                {
                    singles.Add((plan, id, world.PauseOf(plan, id)));
                }
            }

            if (singles.Count == 0)
            {
                return;
            }

            var lines = singles.Select(single => new ChangePlanPausesLine(
                Guid.CreateVersion7(), single.Plan, single.Pause, single.Values.From,
                single.Values.Mode == DomainPlans.PauseMode.Shift ? ContractPauseMode.Shift : ContractPauseMode.Skip, Extended(single.Values.To))).ToList();
            var result = world.Budget.Send(new ChangePlanPauses(Guid.CreateVersion7(), Today, lines, null, []));

            result.IsSuccess.ShouldBeTrue($"pauses written alone could not be changed in bulk: {Codes(result)}");
            foreach (var single in singles)
            {
                world.PauseOf(single.Plan, single.Pause).To.ShouldBe(Extended(single.Values.To));
            }
        });

    [Fact]
    public void Histories_ReachAcceptedBulkPauses_AndRefusalsOfAMonthThatHasPassed()
    {
        var accepted = 0;
        var pastRefusals = 0;
        var gate = new object();

        Specs.Sample(
            spec =>
            {
                var world = new World(spec);
                var command = world.BulkPause();
                var result = world.Budget.Send(command);

                // CsCheck runs samples on several threads.
                lock (gate)
                {
                    if (result.IsSuccess)
                    {
                        accepted++;
                    }
                    else if (result.Errors[0] is AppError { Code: BudgetErrorCodes.PlanPastPeriodChanged })
                    {
                        pastRefusals++;
                    }
                }
            },
            iter: 300);

        accepted.ShouldBeGreaterThan(0);
        pastRefusals.ShouldBeGreaterThan(0);
    }

    // One month later when the pause lasts into the current month or beyond, closed a little ahead when open; a pause that ended before
    // the current month is left as it is (extending it would reach into a month that has passed). Never reaches back.
    private static YearMonth? Extended(YearMonth? to) => to is { } last ? (last >= Current ? last.AddMonths(1) : last) : Current.AddMonths(5);

    private static YearMonth Month(int offset) => Current.AddMonths(offset);

    private static YearMonth? Last(Spec spec) => spec.Length < 0 ? null : Month(spec.From + spec.Length);

    private static string Codes(FluentResults.Result result) => string.Join(", ", result.Errors.Select(error => (error as AppError)?.Code ?? error.Message));

    private sealed class World
    {
        private readonly Spec spec;

        public World(Spec spec)
        {
            this.spec = spec;
            Budget = new ReportBudget(Now).WithSettings(Currency.Pln);
            var bucket = Budget.Bucket("Main", Currency.Pln);
            PlanIds = [.. spec.Plans.Select(plan => Budget.Plan(
                bucket, plan.Units / 100m, Month(plan.Start), Today, plan.EndAfter < 0 ? null : Month(plan.Start + plan.EndAfter)))];

            // The limit is set when the writer accepts it; a refusal (it would change a month that has passed) leaves the bucket without one.
            if (spec.LimitUnits > 0)
            {
                Budget.Send(new SetBucketLimit(Guid.CreateVersion7(), bucket, Money.From(spec.LimitUnits / 100m, Currency.Pln), Today, null, []));
            }
        }

        public ReportBudget Budget { get; }

        public IReadOnlyList<Guid> PlanIds { get; }

        // The plans the mask picks, in order; the first plan when it picks none.
        public IReadOnlyList<Guid> Chosen
        {
            get
            {
                var picked = PlanIds.Where((_, index) => (spec.Mask & (1 << index)) != 0).ToList();
                return picked.Count > 0 ? picked : [PlanIds[0]];
            }
        }

        public PausePlans BulkPause() => new(
            Guid.CreateVersion7(),
            Month(spec.From),
            Last(spec),
            spec.Shift ? ContractPauseMode.Shift : ContractPauseMode.Skip,
            Today,
            [.. Chosen.Select(plan => new PausePlansLine(plan, Guid.CreateVersion7()))],
            null,
            []);

        // What each plan accrues in each month from six months back through last month, from the plans rebuilt from the journal.
        public Dictionary<(Guid Plan, YearMonth Month), decimal> Accruals()
        {
            var state = BudgetState.Replay(Budget.Budget.Buckets, Budget.Budget.Journal, Today);
            var accruals = new Dictionary<(Guid, YearMonth), decimal>();
            foreach (var plan in state.Plans)
            {
                for (var month = Month(-6); month < Current; month = month.Next())
                {
                    accruals[(plan.PlanId.Value, month)] = DomainPlans.PlanSchedule.Accrual(plan, month).Amount;
                }
            }

            return accruals;
        }

        public DomainPlans.PlanPause PauseOf(Guid plan, Guid pause) =>
            BudgetState.Replay(Budget.Budget.Buckets, Budget.Budget.Journal, Today).FindPlan(DomainPlans.PlanId.From(plan))!.Pauses.Single(candidate => candidate.PauseId.Value == pause);

        // A refusal because a month has passed names a plan, and that plan's single pause is refused with the same month.
        public void CheckRefusal(PausePlans command, FluentResults.Result result)
        {
            if (result.Errors[0] is not AppError { Code: BudgetErrorCodes.PlanPastPeriodChanged } error)
            {
                return;
            }

            var named = Guid.Parse((string)error.Parameters["planId"]);
            command.Lines.ShouldContain(line => line.PlanId == named);
            var single = Budget.Send(new PausePlan(Guid.CreateVersion7(), named, command.From, command.To, command.Mode, Today, null, []));
            var refused = single.Errors.ShouldHaveSingleItem().ShouldBeOfType<AppError>();
            refused.Code.ShouldBe(BudgetErrorCodes.PlanPastPeriodChanged);
            refused.Parameters["month"].ShouldBe(error.Parameters["month"]);
        }
    }
}
