using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using FinTrack.Budget.Application;
using FinTrack.Budget.Application.Allocations;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Application.Reconciliation;
using FinTrack.Budget.Application.Reports;
using FinTrack.Budget.Application.Loans;
using FinTrack.Budget.Application.Overview;
using FinTrack.Budget.Application.Plans;
using FinTrack.Budget.Application.Settings;
using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Reconciliation;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using FluentResults;
using Microsoft.Extensions.DependencyInjection;
using ContractAdjustmentDirection = FinTrack.Budget.Contracts.V1.Journal.AdjustmentDirection;
using ContractBucketKind = FinTrack.Budget.Contracts.V1.Buckets.BucketKind;
using ContractInvestmentProfile = FinTrack.Budget.Contracts.V1.Buckets.InvestmentProfile;
using ContractPauseMode = FinTrack.Budget.Contracts.V1.Plans.PauseMode;

namespace FinTrack.Budget.Infrastructure.IntegrationTests.Performance;

/// <summary>
/// How long the replay of a whole owner's journal takes (plan 1b step 19, ARCHITECTURE rule 6: no stored projection until a
/// measurement asks for one). The test writes a realistic history through the real handlers, with its own clock moved forward month
/// by month so that every entry is written as the owner would have written it (every command is accepted, invariant 6 included),
/// and then times, with the clock at the last month: <c>GetBudgetOverview</c> and <c>AddDeposit</c> end to end (state loader, replay,
/// mapping or commit), <c>BudgetStateLoader.LoadAsync</c> alone (the reads from MongoDB), <c>BudgetState.Replay</c> alone
/// (memory only) and <c>BudgetState.ReplayMonthEnds</c> over the whole journal (memory only; plan 2 C6). For each: the first call (cold, JIT included), five warm-up calls, then 20 timed calls (min, median, 95th
/// percentile by nearest rank, max, in milliseconds).
/// </summary>
/// <remarks>
/// <para>
/// Two sizes: five years at about 30 entries a month (about 1,800 entries) and ten years with the day-to-day entries doubled (about 6,200). Both are explicit
/// (<c>Explicit = true</c>): a normal <c>dotnet test</c> shows them as skipped, because they take minutes and their figures depend
/// on the machine. Nothing asserts a time (it would be flaky); the tests assert only that the generation succeeded and the entry
/// count is in the expected range. The figures are meaningful for a Release build.
/// </para>
/// <para>
/// Run (from the repository root, MongoDB as for the other integration tests), after <c>dotnet build -c Release</c>:
/// <c>dotnet test --project tests/FinTrack.Budget.Infrastructure.IntegrationTests -c Release --no-build --filter-class "*ReplaySpeedTests*" --explicit only --output Detailed</c>
/// (add <c>--filter-method "*RealisticSize*"</c> or <c>"*LargeSize*"</c> for one size). Set <c>FINTRACK_REPLAY_SPEED_OUT</c> to a file
/// path to get the tables appended to that file. The recorded figures are in <c>docs/testing/test-audit.md</c>.
/// </para>
/// <para>
/// The test owns a <see cref="BudgetFixture"/> (its own database and its own fake clock) because it moves the clock; the assembly
/// fixture's clock, shared by the other tests, is never touched. Commands go straight to their handlers, as in the other
/// integration tests of this project (the mediator and its pipeline belong to the Api composition); amounts are invented.
/// </para>
/// </remarks>
public sealed class ReplaySpeedTests
{
    private const string OutputPathVariable = "FINTRACK_REPLAY_SPEED_OUT";
    private const int WarmUpCalls = 5;
    private const int TimedCalls = 20;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>Five years, about 30 entries a month.</summary>
    [Fact(Explicit = true)]
    public Task RealisticSize_FiveYearsOfAboutThirtyEntriesAMonth_IsTimed() =>
        RunAsync("Realistic size: 5 years, volume x1", years: 5, volume: 1, minEntries: 1_500, maxEntries: 2_300);

    /// <summary>Ten years with the day-to-day entries (spends, deposits, transfers, reversals) doubled.</summary>
    [Fact(Explicit = true)]
    public Task LargeSize_TenYearsWithTheDayToDayEntriesDoubled_IsTimed() =>
        RunAsync("Large size: 10 years, volume x2", years: 10, volume: 2, minEntries: 5_000, maxEntries: 9_000);

    private static async Task RunAsync(string title, int years, int volume, int minEntries, int maxEntries)
    {
        var report = new StringBuilder();
        await using var own = new BudgetFixture();
        await own.InitializeAsync();
        var clock = (FakeClock)own.Services.GetRequiredService<IClock>();
        var owner = BudgetFixture.NewOwner();

        var generator = new HistoryGenerator(own, clock, owner, years, volume, Cancellation);
        var generation = Stopwatch.StartNew();
        await generator.RunAllMonthsAsync();
        generation.Stop();

        BudgetSnapshot snapshot;
        await using (var scope = own.ScopeFor(owner))
        {
            snapshot = (await scope.ServiceProvider.GetRequiredService<BudgetStateLoader>().LoadAsync(Cancellation)).Value;
        }

        var counts = snapshot.Journal.GroupBy(entry => entry.GetType().Name).OrderByDescending(group => group.Count()).ThenBy(group => group.Key).ToList();
        report.AppendLine(CultureInfo.InvariantCulture, $"== {title} ==");
        report.AppendLine(CultureInfo.InvariantCulture, $"Machine: {RuntimeInformation.OSDescription}, {Environment.ProcessorCount} logical cores, {RuntimeInformation.FrameworkDescription}, {Configuration}");
        report.AppendLine(CultureInfo.InvariantCulture, $"Journal entries: {snapshot.Journal.Count}; buckets: {snapshot.Buckets.Count}; commands sent: {generator.Commands}");
        report.AppendLine("Entries per type: " + string.Join(", ", counts.Select(group => $"{group.Key} {group.Count()}")));
        report.AppendLine(CultureInfo.InvariantCulture, $"Generation: {generation.Elapsed.TotalSeconds:F1} s in total");
        report.AppendLine(CultureInfo.InvariantCulture, $"First month: {generator.MonthMilliseconds[0]:F0} ms for {generator.MonthCommands[0]} commands ({generator.MonthMilliseconds[0] / generator.MonthCommands[0]:F1} ms each)");
        report.AppendLine(CultureInfo.InvariantCulture, $"Last month: {generator.MonthMilliseconds[^1]:F0} ms for {generator.MonthCommands[^1]} commands ({generator.MonthMilliseconds[^1] / generator.MonthCommands[^1]:F1} ms each)");

        var timings = new List<Timing>();
        var today = generator.Today;

        timings.Add(await MeasureAsync("GetBudgetOverview (loader + replay + mapping)", async () =>
        {
            await using var scope = own.ScopeFor(owner);
            var result = await ActivatorUtilities.CreateInstance<GetBudgetOverviewHandler>(scope.ServiceProvider).Handle(new GetBudgetOverview(), Cancellation);
            result.IsSuccess.ShouldBeTrue("the overview should succeed");
        }));

        var travel = snapshot.Buckets.Single(bucket => bucket.Name == HistoryGenerator.TravelName).Id;
        timings.Add(await MeasureAsync("AddDeposit (load + replay + commit)", async () =>
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await using var scope = own.ScopeFor(owner);
            var command = new AddDeposit(Guid.CreateVersion7(), Money.From(1m, Currency.Pln), today, travel, null, null, []);
            var result = await ActivatorUtilities.CreateInstance<AddDepositHandler>(scope.ServiceProvider).Handle(command, Cancellation);
            result.IsSuccess.ShouldBeTrue("the deposit should succeed");
        }));

        timings.Add(await MeasureAsync("BudgetStateLoader.LoadAsync (MongoDB reads)", async () =>
        {
            await using var scope = own.ScopeFor(owner);
            var result = await scope.ServiceProvider.GetRequiredService<BudgetStateLoader>().LoadAsync(Cancellation);
            result.IsSuccess.ShouldBeTrue("the load should succeed");
        }));

        var loaded = BudgetState.Replay(snapshot.Buckets, snapshot.Journal, today);
        loaded.ShouldNotBeNull();
        timings.Add(await MeasureAsync("BudgetState.Replay (memory only)", () =>
        {
            BudgetState.Replay(snapshot.Buckets, snapshot.Journal, today).ShouldNotBeNull();
            return Task.CompletedTask;
        }));

        // Every month end of the whole journal in one pass (plan 2 C6, step 6): from the month of the first entry through today's.
        var firstMonth = YearMonth.FromDate(snapshot.Journal.Min(entry => entry.OccurredOn));
        var lastMonth = YearMonth.FromDate(today);
        BudgetState.ReplayMonthEnds(snapshot.Buckets, snapshot.Journal, today, firstMonth, lastMonth).Count.ShouldBe(YearMonth.MonthsBetween(firstMonth, lastMonth) + 1);
        timings.Add(await MeasureAsync("BudgetState.ReplayMonthEnds (memory only, every month end)", () =>
        {
            BudgetState.ReplayMonthEnds(snapshot.Buckets, snapshot.Journal, today, firstMonth, lastMonth).ShouldNotBeEmpty();
            return Task.CompletedTask;
        }));

        report.AppendLine();
        report.AppendLine("| Measured | Cold (ms) | Min (ms) | Median (ms) | P95 (ms) | Max (ms) |");
        report.AppendLine("|---|---|---|---|---|---|");
        foreach (var timing in timings)
        {
            report.AppendLine(CultureInfo.InvariantCulture, $"| {timing.Name} | {timing.Cold:F1} | {timing.Min:F1} | {timing.Median:F1} | {timing.P95:F1} | {timing.Max:F1} |");
        }

        report.AppendLine(CultureInfo.InvariantCulture, $"({WarmUpCalls} warm-up calls, then {TimedCalls} timed calls; the deposit run adds {1 + WarmUpCalls + TimedCalls} entries to the journal.)");

        await using var companion = new ReplayCompanion(own);
        await companion.InitializeAsync(Cancellation);
        report.AppendLine();
        report.AppendLine(await MeasureReadsAsync(companion, owner, snapshot, years, firstMonth, today));
        Publish(report.ToString());

        snapshot.Journal.Count.ShouldBeInRange(minEntries, maxEntries);
    }

    private static string Configuration =>
#if DEBUG
        "Debug build (figures are not meaningful)";
#else
        "Release build";
#endif

    private static async Task<Timing> MeasureAsync(string name, Func<Task> action)
    {
        var cold = await TimeAsync(action);
        for (var i = 0; i < WarmUpCalls; i++)
        {
            await action();
        }

        var samples = new List<double>();
        for (var i = 0; i < TimedCalls; i++)
        {
            samples.Add(await TimeAsync(action));
        }

        samples.Sort();
        var median = (samples[(TimedCalls / 2) - 1] + samples[TimedCalls / 2]) / 2;
        var p95 = samples[(int)Math.Ceiling(0.95 * TimedCalls) - 1];
        return new Timing(name, cold, samples[0], median, p95, samples[^1]);
    }

    /// <summary>
    /// The reads of plan 2 step 32, timed like the others, against the history already written: the monthly report (a month in the middle,
    /// the current month), the net-worth history over five and ten years, one journal page (the first, one deep in the history) and the
    /// reconciliation (today, a day in the middle) with home-account groups, which reads both ledgers. The Accounts history (four
    /// accounts, one observation of each a month, home-account groups) is written first through the Accounts handlers, and the rate sets
    /// of every day are stored beforehand; the provider's HTTP client fails if it is ever used.
    /// </summary>
    private static async Task<string> MeasureReadsAsync(ReplayCompanion companion, OwnerId owner, BudgetSnapshot snapshot, int years, YearMonth firstMonth, DateOnly today)
    {
        var lastMonth = YearMonth.FromDate(today);
        var middleMonth = firstMonth.AddMonths(years * 12 / 2);
        var middleDay = new DateOnly(middleMonth.Year, middleMonth.Month, 15);

        var generation = Stopwatch.StartNew();
        var bucketIds = snapshot.Buckets.Where(bucket => bucket.Name is not null).ToDictionary(bucket => bucket.Name!, bucket => bucket.Id);
        var accounts = await companion.GenerateAccountsAsync(owner, bucketIds, firstMonth, years * 12, Cancellation);
        var rangeStart = lastMonth.AddMonths(-120);
        await companion.StoreRatesAsync(new DateOnly(rangeStart.Year, rangeStart.Month, 1), today, Cancellation);
        generation.Stop();
        var (accountCount, accountEntries, perType) = await companion.CountAccountsAsync(owner, Cancellation);

        async Task<TDto> AskAsync<THandler, TQuery, TDto>(TQuery query)
            where THandler : Mediator.IQueryHandler<TQuery, Result<TDto>>
            where TQuery : Mediator.IQuery<Result<TDto>>
        {
            await using var scope = companion.ScopeFor(owner);
            var result = await ActivatorUtilities.CreateInstance<THandler>(scope.ServiceProvider).Handle(query, Cancellation);
            result.IsSuccess.ShouldBeTrue($"{typeof(TQuery).Name} should succeed: {string.Join("; ", result.Errors.Select(error => error is AppError app ? app.Code : error.Message))}");
            return result.Value;
        }

        // Check once that the answers are real (not an empty or gapped one), then time them.
        var net5 = await AskAsync<GetNetWorthHistoryHandler, GetNetWorthHistory, NetWorthHistoryDto>(new GetNetWorthHistory(lastMonth.AddMonths(-59), lastMonth));
        var net10 = await AskAsync<GetNetWorthHistoryHandler, GetNetWorthHistory, NetWorthHistoryDto>(new GetNetWorthHistory(lastMonth.AddMonths(-119), lastMonth));
        net5.Points.Count.ShouldBe(60);
        net10.Points.Count.ShouldBe(120);
        net10.Points.ShouldAllBe(point => point.Reporting.UnavailableReason == null, "every month end has a stored rate");
        net10.Points[^1].Reporting.Amount.ShouldNotBeNull();

        var today1 = await AskAsync<GetReconciliationHandler, GetReconciliation, IReadOnlyList<ReconciliationDto>>(new GetReconciliation());
        var groups = today1.Sum(row => row.Groups.Count);
        groups.ShouldBeGreaterThan(0, "the home accounts make groups");
        var middle1 = await AskAsync<GetReconciliationHandler, GetReconciliation, IReadOnlyList<ReconciliationDto>>(new GetReconciliation(middleDay));
        middle1.Sum(row => row.Groups.Count).ShouldBeGreaterThan(0);

        var deepCursor = await DeepCursorAsync(companion, owner, snapshot.Journal.Count / 2);

        var timings = new List<Timing>
        {
            await MeasureAsync("GetMonthlyReport, month in the middle", () => AskAsync<GetMonthlyReportHandler, GetMonthlyReport, MonthlyReportDto>(new GetMonthlyReport(middleMonth))),
            await MeasureAsync("GetMonthlyReport, current month", () => AskAsync<GetMonthlyReportHandler, GetMonthlyReport, MonthlyReportDto>(new GetMonthlyReport())),
            await MeasureAsync("GetNetWorthHistory, 5 years (60 points; stored rates)", () => AskAsync<GetNetWorthHistoryHandler, GetNetWorthHistory, NetWorthHistoryDto>(new GetNetWorthHistory(lastMonth.AddMonths(-59), lastMonth))),
            await MeasureAsync("GetNetWorthHistory, 10 years (120 points; stored rates)", () => AskAsync<GetNetWorthHistoryHandler, GetNetWorthHistory, NetWorthHistoryDto>(new GetNetWorthHistory(lastMonth.AddMonths(-119), lastMonth))),
            await MeasureAsync("GetJournal, first page (50 entries)", () => AskAsync<GetJournalHandler, GetJournal, JournalPageDto>(new GetJournal())),
            await MeasureAsync("GetJournal, page after half of the journal (50 entries)", () => AskAsync<GetJournalHandler, GetJournal, JournalPageDto>(new GetJournal(Cursor: deepCursor))),
            await MeasureAsync("GetReconciliation, today (both ledgers, home-account groups)", () => AskAsync<GetReconciliationHandler, GetReconciliation, IReadOnlyList<ReconciliationDto>>(new GetReconciliation())),
            await MeasureAsync("GetReconciliation, day in the middle of the history", () => AskAsync<GetReconciliationHandler, GetReconciliation, IReadOnlyList<ReconciliationDto>>(new GetReconciliation(middleDay))),
        };

        companion.NetworkCalls.ShouldBe(0, "every rate must come from the stored sets");

        var text = new StringBuilder();
        text.AppendLine("-- Reads of plan 2 step 32 (monthly report, net worth, journal page, reconciliation) --");
        text.AppendLine(CultureInfo.InvariantCulture, $"Accounts ledger: {accountCount} accounts, {accountEntries} entries ({perType}); {accounts.Commands} commands sent; reconciliation answers {today1.Count} currencies with {groups} groups today.");
        text.AppendLine(CultureInfo.InvariantCulture, $"Stored rate sets: one per calendar day, {new DateOnly(rangeStart.Year, rangeStart.Month, 1):yyyy-MM-dd} to {today:yyyy-MM-dd}; network calls: {companion.NetworkCalls}. Accounts and rates generation: {generation.Elapsed.TotalSeconds:F1} s.");
        text.AppendLine("| Measured | Cold (ms) | Min (ms) | Median (ms) | P95 (ms) | Max (ms) |");
        text.AppendLine("|---|---|---|---|---|---|");
        foreach (var timing in timings)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"| {timing.Name} | {timing.Cold:F1} | {timing.Min:F1} | {timing.Median:F1} | {timing.P95:F1} | {timing.Max:F1} |");
        }

        text.AppendLine(CultureInfo.InvariantCulture, $"({WarmUpCalls} warm-up calls, then {TimedCalls} timed calls; nothing is written by these reads.)");
        return text.ToString();
    }

    // The cursor after about <entries> entries, found by paging 200 at a time (a cursor is opaque; the page size does not matter).
    private static async Task<string> DeepCursorAsync(ReplayCompanion companion, OwnerId owner, int entries)
    {
        string? cursor = null;
        var seen = 0;
        while (seen < entries)
        {
            await using var scope = companion.ScopeFor(owner);
            var page = (await ActivatorUtilities.CreateInstance<GetJournalHandler>(scope.ServiceProvider).Handle(new GetJournal(Limit: GetJournal.MaxLimit, Cursor: cursor), Cancellation)).Value;
            seen += page.Entries.Count;
            cursor = page.NextCursor ?? throw new InvalidOperationException("The journal ended before its middle.");
        }

        return cursor ?? throw new InvalidOperationException("The journal is empty.");
    }

    private static async Task<double> TimeAsync(Func<Task> action)
    {
        var start = Stopwatch.GetTimestamp();
        await action();
        return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    private static void Publish(string text)
    {
        var output = TestContext.Current.TestOutputHelper;
        foreach (var line in text.Split('\n'))
        {
            output?.WriteLine(line.TrimEnd('\r'));
        }

        TestContext.Current.SendDiagnosticMessage(text);
        if (Environment.GetEnvironmentVariable(OutputPathVariable) is { Length: > 0 } path)
        {
            File.AppendAllText(path, text.ReplaceLineEndings("\n") + "\n");
        }
    }

    private sealed record Timing(string Name, double Cold, double Min, double Median, double P95, double Max);

    /// <summary>
    /// The history of one invented owner (see the class remarks): settings in PLN; eight buckets (six in PLN, one an investment bucket,
    /// two in EUR); six plans with amount changes, a yearly pause, an end for two of them and a waived shortfall; one loan a year with a
    /// repayment plan; two limits, raised later. A fixed random seed makes every run write the same amounts.
    /// </summary>
    private sealed class HistoryGenerator(BudgetFixture fixture, FakeClock clock, OwnerId owner, int years, int volume, CancellationToken cancellation)
    {
        public const string TravelName = "Travel";

        private const int FirstYear = 2021;
        private const int CarPlanEndMonth = 40;
        private const int InvestPlanEndMonth = 50;

        private static readonly YearMonth FirstMonth = new(FirstYear, 1);

        private readonly Random random = new(20261205);
        private readonly Dictionary<string, Guid> buckets = [];
        private readonly List<PlanInfo> plans = [];
        private int month;
        private int amountChanges;
        private Money? skippedTravel;
        private PauseInfo? lastPause;
        private Guid? openLoan;
        private decimal loanOutstanding;
        private readonly List<Guid> unallocatedSpends = [];

        public int Commands { get; private set; }

        public DateOnly Today { get; private set; }

        public List<double> MonthMilliseconds { get; } = [];

        public List<int> MonthCommands { get; } = [];

        public async Task RunAllMonthsAsync()
        {
            for (month = 0; month < years * 12; month++)
            {
                var before = Commands;
                var started = Stopwatch.GetTimestamp();
                await RunMonthAsync();
                MonthMilliseconds.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                MonthCommands.Add(Commands - before);
            }
        }

        private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

        private static Money Eur(decimal amount) => Money.From(amount, Currency.Eur);

        private YearMonth CurrentMonth => FirstMonth.AddMonths(month);

        private async Task RunMonthAsync()
        {
            var inYear = month % 12;

            At(1);
            if (month == 0)
            {
                await SetUpAsync();
            }

            await ChangeDefinitionsAsync(inYear);

            At(2);
            await IncomeAsync(inYear);

            At(3);
            await OkAsync<AddSpendHandler, AddSpend>(new AddSpend(Guid.CreateVersion7(), Pln(2500m), Today, buckets["Rent"], null, "Rent", []));

            At(4);
            await DepositsAsync();

            if (inYear == 2)
            {
                await LoanAsync();
            }

            At(10);
            await SpendsAsync();

            At(12);
            await TransfersAsync();

            if (month > 0 && month % 3 == 0)
            {
                At(14);
                var direction = (month / 3) % 2 == 0 ? ContractAdjustmentDirection.Increase : ContractAdjustmentDirection.Decrease;
                await OkAsync<AddAdjustmentHandler, AddAdjustment>(
                    new AddAdjustment(Guid.CreateVersion7(), Pln(15m), direction, Today, buckets[TravelName], null, "Invented correction", []));
            }

            At(20);
            foreach (var spend in unallocatedSpends.TakeLast(volume))
            {
                await OkAsync<ReverseEntryHandler, ReverseEntry>(new ReverseEntry(Guid.CreateVersion7(), spend, Today, "Invented reversal", []));
            }

            unallocatedSpends.Clear();
        }

        // Day d of the current month, 09:00 UTC (the owner's date is the same in Warsaw); each command then moves the clock on by a second.
        private void At(int day)
        {
            var date = new DateOnly(CurrentMonth.Year, CurrentMonth.Month, day);
            Today = date;
            clock.Set(new DateTimeOffset(date.Year, date.Month, date.Day, 9, 0, 0, TimeSpan.Zero));
        }

        private async Task SetUpAsync()
        {
            (await WithHandlerAsync<SaveOwnerSettingsHandler, SaveOwnerSettings>(new SaveOwnerSettings(Currency.Pln, "Europe/Warsaw", "pl-PL")))
                .IsSuccess.ShouldBeTrue("setup: settings were refused");
            Commands++;

            await CreateBucketAsync("Cushion", Currency.Pln, ContractBucketKind.Savings, null);
            await CreateBucketAsync("Rent", Currency.Pln, ContractBucketKind.Savings, null);
            await CreateBucketAsync("Food", Currency.Pln, ContractBucketKind.Savings, null);
            await CreateBucketAsync(TravelName, Currency.Pln, ContractBucketKind.Savings, null);
            await CreateBucketAsync("Car", Currency.Pln, ContractBucketKind.Savings, null);
            await CreateBucketAsync("Invest", Currency.Pln, ContractBucketKind.Investment, ContractInvestmentProfile.RealValueAssets);
            await CreateBucketAsync("EurSavings", Currency.Eur, ContractBucketKind.Savings, null);
            await CreateBucketAsync("EurTravel", Currency.Eur, ContractBucketKind.Savings, null);

            await OpeningAsync("Cushion", Pln(20_000m));
            await OpeningAsync("EurSavings", Eur(5_000m));
            await OpeningAsync("EurTravel", Eur(1_000m));

            foreach (var (bucket, amount) in new[] { ("Rent", 2500m), ("Food", 1800m), (TravelName, 800m), ("Car", 600m), ("Cushion", 1000m), ("Invest", 1500m) })
            {
                var id = Guid.CreateVersion7();
                await OkAsync<CreatePlanHandler, CreatePlan>(new CreatePlan(id, buckets[bucket], Pln(amount), CurrentMonth, null, Today, null, []));
                plans.Add(new PlanInfo(id, bucket, amount));
            }

            await OkAsync<SetBucketLimitHandler, SetBucketLimit>(new SetBucketLimit(Guid.CreateVersion7(), buckets["Cushion"], Pln(45_000m), Today, null, []));
            await OkAsync<SetBucketLimitHandler, SetBucketLimit>(new SetBucketLimit(Guid.CreateVersion7(), buckets["Invest"], Pln(30_000m), Today, null, []));
        }

        private async Task CreateBucketAsync(string name, Currency currency, ContractBucketKind kind, ContractInvestmentProfile? profile)
        {
            var id = Guid.CreateVersion7();
            await OkAsync<CreateBucketHandler, CreateBucket>(new CreateBucket(id, name, currency, kind, profile));
            buckets[name] = id;
        }

        private Task OpeningAsync(string bucket, Money amount) =>
            OkAsync<AddOpeningBalanceHandler, AddOpeningBalance>(new AddOpeningBalance(Guid.CreateVersion7(), amount, Today, buckets[bucket], null, null, []));

        // Day 1: everything that changes how plans, pauses and limits count from now on (never a past month).
        private async Task ChangeDefinitionsAsync(int inYear)
        {
            var year = month / 12;

            if (month > 0 && (inYear == 1 || inYear == 7))
            {
                amountChanges++;
                for (var i = 0; i < plans.Count; i++)
                {
                    var plan = plans[i];
                    if (IsEnded(plan.Bucket))
                    {
                        continue;
                    }

                    var amount = Math.Round(BaseAmount(plan.Bucket) * (100 + (3 * amountChanges)) / 100m / 10m) * 10m;
                    await OkAsync<ChangePlanAmountHandler, ChangePlanAmount>(
                        new ChangePlanAmount(Guid.CreateVersion7(), plan.Id, Pln(amount), CurrentMonth.Next(), Today, null, []));
                    plan.Amount = amount;
                }
            }

            if (month == 30)
            {
                await OkAsync<SetPlanEndHandler, SetPlanEnd>(
                    new SetPlanEnd(Guid.CreateVersion7(), PlanOf("Car").Id, FirstMonth.AddMonths(CarPlanEndMonth), Today, null, []));
            }

            if (month == 45)
            {
                await OkAsync<SetPlanEndHandler, SetPlanEnd>(
                    new SetPlanEnd(Guid.CreateVersion7(), PlanOf("Invest").Id, FirstMonth.AddMonths(InvestPlanEndMonth), Today, null, []));
            }

            if (month == 36)
            {
                await OkAsync<SetBucketLimitHandler, SetBucketLimit>(new SetBucketLimit(Guid.CreateVersion7(), buckets["Invest"], Pln(45_000m), Today, null, []));
            }

            if (inYear == 5)
            {
                // A shortfall left in March of the year is written off in the next month, then a pause of two months from the one after.
                if (skippedTravel is { } skipped)
                {
                    await OkAsync<WaiveShortfallHandler, WaiveShortfall>(
                        new WaiveShortfall(Guid.CreateVersion7(), PlanOf(TravelName).Id, skipped, Today, "Invented write-off", []));
                    skippedTravel = null;
                }

                var target = year % 2 == 0 || month >= 45 ? "Cushion" : "Invest";
                var mode = year % 2 == 0 ? ContractPauseMode.Shift : ContractPauseMode.Skip;
                var pause = new PauseInfo(Guid.CreateVersion7(), PlanOf(target).Id, CurrentMonth.AddMonths(2), CurrentMonth.AddMonths(3), mode);
                await OkAsync<PausePlanHandler, PausePlan>(new PausePlan(pause.Id, pause.PlanId, pause.From, pause.To, mode, Today, null, []));
                lastPause = pause;
            }

            if (inYear == 6 && year % 3 == 0 && lastPause is { } last)
            {
                await OkAsync<ChangePlanPauseHandler, ChangePlanPause>(
                    new ChangePlanPause(Guid.CreateVersion7(), last.PlanId, last.Id, last.From, last.To!.Value.Next(), last.Mode, Today, null, []));
                lastPause = null;
            }
        }

        private static decimal BaseAmount(string bucket) => bucket switch
        {
            "Rent" => 2500m,
            "Food" => 1800m,
            TravelName => 800m,
            "Car" => 600m,
            "Cushion" => 1000m,
            _ => 1500m,
        };

        private bool IsEnded(string bucket) =>
            (bucket == "Car" && month >= 30) || (bucket == "Invest" && month >= 45);

        private PlanInfo PlanOf(string bucket) => plans.Single(plan => plan.Bucket == bucket);

        // Day 2: the salary as one allocation from outside, the plans' dues and the loan's instalment first, the rest to Unallocated.
        private async Task IncomeAsync(int inYear)
        {
            var income = 12_000m + (480m * amountChanges);
            var requests = plans.Select(plan => new PreviewAllocationLine(Pln(income), PlanId: plan.Id)).ToList();
            if (openLoan is { } loan)
            {
                requests.Add(new PreviewAllocationLine(Pln(Math.Min(500m, loanOutstanding)), LoanId: loan));
            }

            var preview = await WithQueryAsync<PreviewAllocationHandler, PreviewAllocation, AllocationPreviewDto>(new PreviewAllocation(Pln(income), requests));
            preview.IsSuccess.ShouldBeTrue($"Month {month}: the preview of the salary was refused: {Describe(preview)}");

            var lines = new List<AllocationLine>();
            var allocated = 0m;
            decimal repaid = 0m;
            foreach (var line in preview.Value.Lines)
            {
                if (line.Proposed.Amount == 0m)
                {
                    continue;
                }

                if (line.PlanId is { } planId && planId == PlanOf(TravelName).Id && inYear == 4)
                {
                    // The March (here: May) instalment of Travel is left unpaid, to be written off next month.
                    skippedTravel = line.Proposed;
                    continue;
                }

                lines.Add(new AllocationLine(Guid.CreateVersion7(), line.Proposed, line.PlanId, line.LoanId, null, null));
                allocated += line.Proposed.Amount;
                if (line.LoanId is not null)
                {
                    repaid = line.Proposed.Amount;
                }
            }

            lines.Add(new AllocationLine(Guid.CreateVersion7(), Pln(income - allocated), null, null, null, Currency.Pln));
            await OkAsync<AllocatePaymentHandler, AllocatePayment>(
                new AllocatePayment(Guid.CreateVersion7(), Pln(income), Today, lines, null, null, "Salary", []));

            if (openLoan is not null)
            {
                loanOutstanding -= repaid;
                if (loanOutstanding == 0m)
                {
                    openLoan = null;
                }
            }

            if (volume >= 2)
            {
                var extra = new List<AllocationLine> { new(Guid.CreateVersion7(), Pln(300m), null, null, buckets[TravelName], null) };
                var rest = 1_200m - 300m;
                if (month <= CarPlanEndMonth)
                {
                    extra.Add(new AllocationLine(Guid.CreateVersion7(), Pln(200m), null, null, buckets["Car"], null));
                    rest -= 200m;
                }

                extra.Add(new AllocationLine(Guid.CreateVersion7(), Pln(rest), null, null, null, Currency.Pln));
                await OkAsync<AllocatePaymentHandler, AllocatePayment>(
                    new AllocatePayment(Guid.CreateVersion7(), Pln(1_200m), Today, extra, null, null, "Side income", []));
            }
        }

        // Day 4: euros from outside, some PLN to Travel on odd months, and twice in the run the deposit that raises the Cushion's limit.
        private async Task DepositsAsync()
        {
            for (var i = 0; i < volume; i++)
            {
                await OkAsync<AddDepositHandler, AddDeposit>(new AddDeposit(Guid.CreateVersion7(), Eur(200m), Today, buckets["EurSavings"], null, null, []));
            }

            if (month % 2 == 1)
            {
                await OkAsync<AddDepositHandler, AddDeposit>(new AddDeposit(Guid.CreateVersion7(), Pln(300m), Today, buckets[TravelName], null, null, []));
            }

            if (month == 30 || month == 70)
            {
                var limit = month == 30 ? 60_000m : 80_000m;
                await OkAsync<AddDepositHandler, AddDeposit>(new AddDeposit(
                    Guid.CreateVersion7(), Pln(100m), Today, buckets["Cushion"], null, "Deposit with a raised limit", [],
                    RaiseLimit: new RaiseLimit(Guid.CreateVersion7(), Pln(limit)), GroupId: Guid.CreateVersion7()));
            }
        }

        // A loan of 5,500 from the Cushion into Unallocated, a repayment plan of 500 a month from the next month, 500 repaid at once.
        private async Task LoanAsync()
        {
            var id = Guid.CreateVersion7();
            At(5);
            await OkAsync<AddBorrowHandler, AddBorrow>(new AddBorrow(id, buckets["Cushion"], Pln(5_500m), Today, null, Currency.Pln, "Invented loan", []));
            At(6);
            await OkAsync<SetRepaymentPlanHandler, SetRepaymentPlan>(new SetRepaymentPlan(Guid.CreateVersion7(), id, Pln(500m), CurrentMonth.Next(), Today, null, []));
            At(7);
            await OkAsync<AddRepaymentHandler, AddRepayment>(new AddRepayment(Guid.CreateVersion7(), id, Pln(500m), Today, null, Currency.Pln, null, []));
            openLoan = id;
            loanOutstanding = 5_000m;
        }

        // Day 10: the month's spends (about 15 a month at volume 1). Each group stays below what the month paid into its bucket.
        private async Task SpendsAsync()
        {
            for (var i = 0; i < 8 * volume; i++)
            {
                await SpendAsync(buckets["Food"], null, Pln(Next(1_700m, 8 * volume)), "Food");
            }

            for (var i = 0; i < 2 * volume; i++)
            {
                if (month <= CarPlanEndMonth)
                {
                    await SpendAsync(buckets["Car"], null, Pln(Next(300m, 2 * volume)), "Car");
                }
                else
                {
                    await SpendAsync(null, Currency.Pln, Pln(Next(300m, 2 * volume)), "Car, from Unallocated");
                }
            }

            for (var i = 0; i < 4 * volume; i++)
            {
                unallocatedSpends.Add(await SpendAsync(null, Currency.Pln, Pln(Next(2_400m, 4 * volume)), "Daily"));
            }

            for (var i = 0; i < volume; i++)
            {
                await SpendAsync(buckets["EurSavings"], null, Eur(Next(30m, volume)), "Euro spend");
            }
        }

        private async Task<Guid> SpendAsync(Guid? bucket, Currency? unallocated, Money amount, string note)
        {
            var id = Guid.CreateVersion7();
            await OkAsync<AddSpendHandler, AddSpend>(new AddSpend(id, amount, Today, bucket, unallocated, note, []));
            return id;
        }

        // A whole amount of at least 10 that keeps count such amounts under budget.
        private decimal Next(decimal budget, int count) => random.Next(10, Math.Max(11, (int)(budget / count)));

        // Day 12: money moved between buckets; one transfer in three is linked to the Rent plan (a contribution), one is in euros.
        private async Task TransfersAsync()
        {
            for (var i = 0; i < volume; i++)
            {
                await OkAsync<AddTransferHandler, AddTransfer>(new AddTransfer(
                    Guid.CreateVersion7(), Pln(150m), Pln(150m), null, Today, null, Currency.Pln, buckets[TravelName], null, null, []));
                await OkAsync<AddTransferHandler, AddTransfer>(new AddTransfer(
                    Guid.CreateVersion7(), Pln(100m), Pln(100m), null, Today, null, Currency.Pln, buckets["Rent"], null, null, [], PlanOf("Rent").Id));
                await OkAsync<AddTransferHandler, AddTransfer>(new AddTransfer(
                    Guid.CreateVersion7(), Eur(50m), Eur(50m), null, Today, buckets["EurSavings"], null, buckets["EurTravel"], null, null, []));
            }
        }

        private async Task OkAsync<THandler, TCommand>(TCommand command)
            where THandler : Mediator.ICommandHandler<TCommand, Result>
            where TCommand : Mediator.ICommand<Result>
        {
            var result = await WithHandlerAsync<THandler, TCommand>(command);
            result.IsSuccess.ShouldBeTrue($"Month {month} (day {Today.Day}): {typeof(TCommand).Name} was refused: {Describe(result)}");
            Commands++;
        }

        private async Task<Result> WithHandlerAsync<THandler, TCommand>(TCommand command)
            where THandler : Mediator.ICommandHandler<TCommand, Result>
            where TCommand : Mediator.ICommand<Result>
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await using var scope = fixture.ScopeFor(owner);
            return await ActivatorUtilities.CreateInstance<THandler>(scope.ServiceProvider).Handle(command, cancellation);
        }

        private async Task<Result<TResult>> WithQueryAsync<THandler, TQuery, TResult>(TQuery query)
            where THandler : Mediator.IQueryHandler<TQuery, Result<TResult>>
            where TQuery : Mediator.IQuery<Result<TResult>>
        {
            await using var scope = fixture.ScopeFor(owner);
            return await ActivatorUtilities.CreateInstance<THandler>(scope.ServiceProvider).Handle(query, cancellation);
        }

        private static string Describe(IResultBase result) =>
            string.Join("; ", result.Errors.Select(error => error is AppError app ? app.Code : error.Message));

        private sealed class PlanInfo(Guid id, string bucket, decimal amount)
        {
            public Guid Id { get; } = id;

            public string Bucket { get; } = bucket;

            public decimal Amount { get; set; } = amount;
        }

        private sealed record PauseInfo(Guid Id, Guid PlanId, YearMonth From, YearMonth? To, ContractPauseMode Mode);
    }
}
