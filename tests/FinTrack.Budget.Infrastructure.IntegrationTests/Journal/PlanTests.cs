using FinTrack.Budget.Application;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Application.Plans;
using FinTrack.Budget.Application.Settings;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using FluentResults;
using Microsoft.Extensions.DependencyInjection;
using BucketKind = FinTrack.Budget.Contracts.V1.Buckets.BucketKind;

namespace FinTrack.Budget.Infrastructure.IntegrationTests.Journal;

/// <summary>
/// Contribution plans (plan 1b step 9) through the real ledger and MongoDB: 4.5's example replayed from the store, a version
/// from last month refused with its month, an ended plan that keeps its shortfall, a prepayment; every refusal writes
/// nothing, and another owner can neither change a plan nor pay into it.
/// </summary>
public sealed class PlanTests(BudgetFixture fixture)
{
    // The fixture's clock is FakeClock.DefaultStart: 2026-01-15 in Warsaw, so December 2025 is last month.
    private static readonly DateOnly Today = new(2026, 1, 15);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheExampleOf45_HoldsFromTheStore_AndAPrepaymentSettlesLaterMonths()
    {
        var owner = await NewOwnerAsync();
        var holiday = await CreateBucketAsync(owner, "Holiday");
        var plan = Guid.CreateVersion7();
        (await SendAsync<CreatePlanHandler, CreatePlan>(owner, new CreatePlan(plan, holiday, Pln(500m), new YearMonth(2025, 12), null, Today.AddDays(-40), "Holiday fund", [])))
            .IsSuccess.ShouldBeTrue();
        await DepositAsync(owner, holiday, 300m, -30, plan);

        var standing = await StandingAsync(owner, plan);
        standing.DueNow.ShouldBe(Pln(700m));
        standing.Shortfall.ShouldBe(Pln(200m));

        await DepositAsync(owner, holiday, 1200m, 0, plan);
        standing = await StandingAsync(owner, plan);
        standing.DueNow.ShouldBe(Pln(0m));
        standing.Prepaid.ShouldBe(Pln(500m));
    }

    [Fact]
    public async Task EveryRefusal_WritesNothing()
    {
        var owner = await NewOwnerAsync();
        var holiday = await CreateBucketAsync(owner, "Holiday");
        var other = await CreateBucketAsync(owner, "Other");
        var plan = Guid.CreateVersion7();
        (await SendAsync<CreatePlanHandler, CreatePlan>(owner, new CreatePlan(plan, holiday, Pln(500m), new YearMonth(2025, 11), null, Today.AddDays(-50), null, [])))
            .IsSuccess.ShouldBeTrue();
        var before = await StateAsync(owner);

        (await SendAsync<ChangePlanAmountHandler, ChangePlanAmount>(owner, new ChangePlanAmount(Guid.CreateVersion7(), plan, Pln(600m), new YearMonth(2025, 12), Today, null, [])))
            .ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule).Parameters["month"].ShouldBe("2025-12");
        (await SendAsync<SetPlanEndHandler, SetPlanEnd>(owner, new SetPlanEnd(Guid.CreateVersion7(), plan, new YearMonth(2025, 11), Today, null, [])))
            .ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule).Parameters["month"].ShouldBe("2025-12");
        (await SendAsync<ReverseEntryHandler, ReverseEntry>(owner, new ReverseEntry(Guid.CreateVersion7(), plan, Today, null, [])))
            .ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule);
        (await SendAsync<AddDepositHandler, AddDeposit>(owner, new AddDeposit(Guid.CreateVersion7(), Pln(1m), Today, other, null, null, [], plan)))
            .ShouldFailWith(BudgetErrorCodes.PlanBucketMismatch, ErrorKind.BusinessRule);
        (await SendAsync<ArchiveBucketHandler, ArchiveBucket>(owner, new ArchiveBucket(holiday)))
            .ShouldFailWith(BudgetErrorCodes.BucketHasActivePlan, ErrorKind.BusinessRule);
        (await SendAsync<CreatePlanHandler, CreatePlan>(owner, new CreatePlan(Guid.CreateVersion7(), holiday, Pln(1m), new YearMonth(2026, 2), new YearMonth(2026, 1), Today, null, [])))
            .ShouldFailWith(BudgetErrorCodes.PlanMonthsInvalid, ErrorKind.Validation);

        var after = await StateAsync(owner);
        after.Version.ShouldBe(before.Version);
        after.Journal.Count.ShouldBe(before.Journal.Count);
        after.Buckets.Single(bucket => bucket.Id == holiday).Status.ShouldBe(BucketStatus.Active);
    }

    [Fact]
    public async Task AnEndedPlan_KeepsItsShortfall_ReplayedFromTheStore()
    {
        var owner = await NewOwnerAsync();
        var holiday = await CreateBucketAsync(owner, "Holiday");
        var plan = Guid.CreateVersion7();
        (await SendAsync<CreatePlanHandler, CreatePlan>(owner, new CreatePlan(plan, holiday, Pln(100m), new YearMonth(2025, 11), null, Today.AddDays(-60), null, [])))
            .IsSuccess.ShouldBeTrue();
        (await SendAsync<SetPlanEndHandler, SetPlanEnd>(owner, new SetPlanEnd(Guid.CreateVersion7(), plan, new YearMonth(2025, 12), Today, "Goal changed", [])))
            .IsSuccess.ShouldBeTrue();

        var standing = await StandingAsync(owner, plan);
        standing.Status.ShouldBe(PlanStatus.Ended);
        standing.Shortfall.ShouldBe(Pln(200m));
        standing.IsActive.ShouldBeTrue();
    }

    [Fact]
    public async Task AnotherOwner_CannotChangeAPlan_NorPayIntoIt()
    {
        var a = await NewOwnerAsync();
        var holiday = await CreateBucketAsync(a, "Holiday");
        var plan = Guid.CreateVersion7();
        (await SendAsync<CreatePlanHandler, CreatePlan>(a, new CreatePlan(plan, holiday, Pln(100m), new YearMonth(2026, 1), null, Today, null, []))).IsSuccess.ShouldBeTrue();
        var b = await NewOwnerAsync();
        var mine = await CreateBucketAsync(b, "Mine");

        (await SendAsync<ChangePlanAmountHandler, ChangePlanAmount>(b, new ChangePlanAmount(Guid.CreateVersion7(), plan, Pln(1m), new YearMonth(2026, 2), Today, null, [])))
            .ShouldFailWith(BudgetErrorCodes.PlanNotFound, ErrorKind.NotFound);
        (await SendAsync<SetPlanEndHandler, SetPlanEnd>(b, new SetPlanEnd(Guid.CreateVersion7(), plan, null, Today, null, [])))
            .ShouldFailWith(BudgetErrorCodes.PlanNotFound, ErrorKind.NotFound);
        (await SendAsync<AddDepositHandler, AddDeposit>(b, new AddDeposit(Guid.CreateVersion7(), Pln(1m), Today, mine, null, null, [], plan)))
            .ShouldFailWith(BudgetErrorCodes.PlanNotFound, ErrorKind.NotFound);
        (await SendAsync<CreatePlanHandler, CreatePlan>(b, new CreatePlan(Guid.CreateVersion7(), holiday, Pln(1m), new YearMonth(2026, 1), null, Today, null, [])))
            .ShouldFailWith(BudgetErrorCodes.BucketNotFound, ErrorKind.NotFound);

        (await StateAsync(b)).StateAsOf(Today).Plans.ShouldBeEmpty();
        (await StateAsync(a)).StateAsOf(Today).Plans.ShouldHaveSingleItem().PlanId.Value.ShouldBe(plan);
    }

    [Fact]
    public async Task APause_AndAWaiver_ReplayFromTheStore_AndTheirRefusalsWriteNothing()
    {
        var owner = await NewOwnerAsync();
        var holiday = await CreateBucketAsync(owner, "Holiday");
        var plan = Guid.CreateVersion7();
        (await SendAsync<CreatePlanHandler, CreatePlan>(owner, new CreatePlan(plan, holiday, Pln(100m), new YearMonth(2025, 11), new YearMonth(2026, 4), Today.AddDays(-60), null, [])))
            .IsSuccess.ShouldBeTrue();
        var pause = Guid.CreateVersion7();
        (await SendAsync<PausePlanHandler, PausePlan>(owner, new PausePlan(pause, plan, new YearMonth(2026, 1), null, Contracts.V1.Plans.PauseMode.Shift, Today, null, [])))
            .IsSuccess.ShouldBeTrue();
        (await SendAsync<WaiveShortfallHandler, WaiveShortfall>(owner, new WaiveShortfall(Guid.CreateVersion7(), plan, Pln(150m), Today, "Agreed", []))).IsSuccess.ShouldBeTrue();

        var standing = await StandingAsync(owner, plan);
        standing.Status.ShouldBe(PlanStatus.Paused);
        standing.EffectiveEnd.ShouldBeNull();
        standing.Waived.ShouldBe(Pln(150m));
        standing.Shortfall.ShouldBe(Pln(50m));
        var before = await StateAsync(owner);

        (await SendAsync<PausePlanHandler, PausePlan>(owner, new PausePlan(Guid.CreateVersion7(), plan, new YearMonth(2026, 3), null, Contracts.V1.Plans.PauseMode.Skip, Today, null, [])))
            .ShouldFailWith(BudgetErrorCodes.PlanPauseOverlaps, ErrorKind.BusinessRule);
        (await SendAsync<ChangePlanPauseHandler, ChangePlanPause>(owner, new ChangePlanPause(Guid.CreateVersion7(), plan, pause, new YearMonth(2025, 12), null, Contracts.V1.Plans.PauseMode.Shift, Today, null, [])))
            .ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule).Parameters["month"].ShouldBe("2025-12");
        (await SendAsync<WaiveShortfallHandler, WaiveShortfall>(owner, new WaiveShortfall(Guid.CreateVersion7(), plan, Pln(50.01m), Today, "Agreed", [])))
            .ShouldFailWith(BudgetErrorCodes.PlanWaiverExceedsShortfall, ErrorKind.BusinessRule);
        (await StateAsync(owner)).Version.ShouldBe(before.Version);

        // Resumed: paused in January only, so the four months of November to April end in May.
        (await SendAsync<ChangePlanPauseHandler, ChangePlanPause>(owner, new ChangePlanPause(Guid.CreateVersion7(), plan, pause, new YearMonth(2026, 1), new YearMonth(2026, 1), Contracts.V1.Plans.PauseMode.Shift, Today, null, [])))
            .IsSuccess.ShouldBeTrue();
        (await StandingAsync(owner, plan)).EffectiveEnd.ShouldBe(new YearMonth(2026, 5));
    }

    [Fact]
    public async Task ABulkPauseAndItsResume_ReplayFromTheStore_InOneGroup_AndTheirRefusalsAndRepeatsWriteNothing()
    {
        var owner = await NewOwnerAsync();
        var holiday = await CreateBucketAsync(owner, "Holiday");
        var car = await CreateBucketAsync(owner, "Car");
        var holidayPlan = Guid.CreateVersion7();
        var carPlan = Guid.CreateVersion7();
        (await SendAsync<CreatePlanHandler, CreatePlan>(owner, new CreatePlan(holidayPlan, holiday, Pln(100m), new YearMonth(2025, 11), null, Today.AddDays(-60), null, []))).IsSuccess.ShouldBeTrue();
        (await SendAsync<CreatePlanHandler, CreatePlan>(owner, new CreatePlan(carPlan, car, Pln(500m), new YearMonth(2025, 11), null, Today.AddDays(-60), null, []))).IsSuccess.ShouldBeTrue();
        var january = new YearMonth(2026, 1);
        var group = Guid.CreateVersion7();
        var holidayPause = Guid.CreateVersion7();
        var carPause = Guid.CreateVersion7();
        var pauses = new PausePlans(
            group, january, january, Contracts.V1.Plans.PauseMode.Skip, Today, [new(holidayPlan, holidayPause), new(carPlan, carPause)], "Quiet month", []);

        // From December, which has passed: refused naming the month and the first plan; nothing is written.
        var before = await StateAsync(owner);
        var refused = await SendAsync<PausePlansHandler, PausePlans>(
            owner, pauses with { From = new YearMonth(2025, 12), Lines = [.. pauses.Lines.Select(line => line with { PauseId = Guid.CreateVersion7() })], GroupId = Guid.CreateVersion7() });
        var error = refused.ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule);
        error.Parameters["month"].ShouldBe("2025-12");
        error.Parameters["planId"].ShouldBe(holidayPlan.ToString("D"));
        (await StateAsync(owner)).Version.ShouldBe(before.Version);

        // January only: two entries in one group, in one commit.
        (await SendAsync<PausePlansHandler, PausePlans>(owner, pauses)).IsSuccess.ShouldBeTrue();
        var written = await StateAsync(owner);
        written.Version.ShouldBe(before.Version + 1);
        written.FindGroup(group).Select(entry => entry.Id).ShouldBe([holidayPause, carPause], ignoreOrder: true);
        foreach (var plan in new[] { holidayPlan, carPlan })
        {
            var state = written.StateAsOf(Today);
            state.StandingOf(state.FindPlan(PlanId.From(plan))!).Status.ShouldBe(PlanStatus.Paused);
        }

        // The whole group again: nothing written. A part of it, and the same pause under another group: id_reused.
        (await SendAsync<PausePlansHandler, PausePlans>(owner, pauses)).IsSuccess.ShouldBeTrue();
        (await SendAsync<PausePlansHandler, PausePlans>(owner, pauses with { Lines = [pauses.Lines[0]] })).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        (await SendAsync<PausePlansHandler, PausePlans>(owner, pauses with { GroupId = Guid.CreateVersion7() })).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        (await StateAsync(owner)).Version.ShouldBe(written.Version);

        // Resumed in bulk: the pauses end in January (they were open for the month), and one is changed alone afterwards.
        var resumeGroup = Guid.CreateVersion7();
        var resume = new ChangePlanPauses(
            resumeGroup, Today,
            [new(Guid.CreateVersion7(), holidayPlan, holidayPause, january, Contracts.V1.Plans.PauseMode.Shift, january), new(Guid.CreateVersion7(), carPlan, carPause, january, Contracts.V1.Plans.PauseMode.Shift, january)],
            null, []);
        (await SendAsync<ChangePlanPausesHandler, ChangePlanPauses>(owner, resume)).IsSuccess.ShouldBeTrue();
        (await SendAsync<ChangePlanPausesHandler, ChangePlanPauses>(owner, resume)).IsSuccess.ShouldBeTrue();
        (await SendAsync<ChangePlanPauseHandler, ChangePlanPause>(owner, new ChangePlanPause(
            Guid.CreateVersion7(), carPlan, carPause, january, new YearMonth(2026, 2), Contracts.V1.Plans.PauseMode.Skip, Today, null, []))).IsSuccess.ShouldBeTrue();

        var final = await StateAsync(owner);
        final.FindGroup(resumeGroup).Count.ShouldBe(2);
        var replayed = final.StateAsOf(Today);
        replayed.FindPlan(PlanId.From(holidayPlan))!.Pauses.ShouldHaveSingleItem().ShouldBe(new PlanPause(PauseId.From(holidayPause), january, january, PauseMode.Shift));
        replayed.FindPlan(PlanId.From(carPlan))!.Pauses.ShouldHaveSingleItem().ShouldBe(new PlanPause(PauseId.From(carPause), january, new YearMonth(2026, 2), PauseMode.Skip));

        // Another owner can neither pause nor change them.
        var other = await NewOwnerAsync();
        (await SendAsync<PausePlansHandler, PausePlans>(other, pauses with { GroupId = Guid.CreateVersion7(), Lines = [new(holidayPlan, Guid.CreateVersion7())] }))
            .ShouldFailWith(BudgetErrorCodes.PlanNotFound, ErrorKind.NotFound).Parameters["planId"].ShouldBe(holidayPlan.ToString("D"));
        (await SendAsync<ChangePlanPausesHandler, ChangePlanPauses>(other, resume with { GroupId = Guid.CreateVersion7(), Lines = [resume.Lines[0] with { Id = Guid.CreateVersion7() }] }))
            .ShouldFailWith(BudgetErrorCodes.PlanNotFound, ErrorKind.NotFound);
    }

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    private async Task<OwnerId> NewOwnerAsync()
    {
        var owner = BudgetFixture.NewOwner();
        await using var scope = fixture.ScopeFor(owner);
        (await ActivatorUtilities.CreateInstance<SaveOwnerSettingsHandler>(scope.ServiceProvider)
            .Handle(new SaveOwnerSettings(Currency.Pln, "Europe/Warsaw", "pl-PL"), Cancellation)).IsSuccess.ShouldBeTrue();
        return owner;
    }

    private async Task<Guid> CreateBucketAsync(OwnerId owner, string name)
    {
        var id = Guid.CreateVersion7();
        (await SendAsync<CreateBucketHandler, CreateBucket>(owner, new CreateBucket(id, name, Currency.Pln, BucketKind.Savings, null))).IsSuccess.ShouldBeTrue();
        return id;
    }

    private async Task DepositAsync(OwnerId owner, Guid bucket, decimal amount, int day, Guid? plan) =>
        (await SendAsync<AddDepositHandler, AddDeposit>(owner, new AddDeposit(Guid.CreateVersion7(), Pln(amount), Today.AddDays(day), bucket, null, null, [], plan))).IsSuccess.ShouldBeTrue();

    private async Task<PlanStanding> StandingAsync(OwnerId owner, Guid plan)
    {
        var state = (await StateAsync(owner)).StateAsOf(Today);
        return state.StandingOf(state.FindPlan(PlanId.From(plan))!);
    }

    private async Task<Result> SendAsync<THandler, TCommand>(OwnerId owner, TCommand command)
        where THandler : Mediator.ICommandHandler<TCommand, Result>
        where TCommand : Mediator.ICommand<Result>
    {
        await using var scope = fixture.ScopeFor(owner);
        return await ActivatorUtilities.CreateInstance<THandler>(scope.ServiceProvider).Handle(command, Cancellation);
    }

    private async Task<BudgetSnapshot> StateAsync(OwnerId owner)
    {
        await using var scope = fixture.ScopeFor(owner);
        return (await scope.ServiceProvider.GetRequiredService<BudgetStateLoader>().LoadAsync(Cancellation)).Value;
    }
}
