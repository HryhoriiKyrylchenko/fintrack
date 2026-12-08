using FinTrack.Budget.Application.Plans;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using FluentValidation;
using Mediator;

namespace FinTrack.Budget.Application.Reports;

/// <summary>Shape check of <see cref="GetMonthlyReport"/>: the first month has no previous month end to start from.</summary>
public sealed class GetMonthlyReportValidator : AbstractValidator<GetMonthlyReport>
{
    /// <summary>The <c>rule</c> when <see cref="GetMonthlyReport.Month"/> is <c>0001-01</c> (reported at <c>month</c>).</summary>
    public const string MonthRange = "MonthRange";

    /// <summary>Creates the rules.</summary>
    public GetMonthlyReportValidator() =>
        RuleFor(query => query.Month)
            .Must(month => month is null || month.Value > YearMonth.MinValue)
            .WithErrorCode(MonthRange);
}

/// <summary>
/// Answers <see cref="GetMonthlyReport"/> (ARCHITECTURE 4.2 to 4.5, plan 2 C6, C7): one replay gives the state at the end of the previous month
/// and at the end of the month (<see cref="BudgetState.ReplayMonthEnds"/>), the lines are summed from the effective entries dated in the month,
/// and the plans come from <see cref="PlanSchedule.StandingAt"/>. Read only: nothing is written and nothing is logged (no amounts reach a log).
/// </summary>
/// <remarks>
/// <para>
/// Net worth of a currency at a point is the sum of <c>Available</c> over every bucket of the currency in that point's state, so the lines
/// explain the change exactly (the property test of step 8): the two states differ by the month's effective entries, and a borrow or a repayment
/// between buckets nets to zero.
/// </para>
/// <para>
/// Plans are read from today's state, not from the point's: a plan defined today with a past start accrues in past months (plan 2 C6, "as known
/// today"), and the end point of a past month does not contain a definition dated after it.
/// </para>
/// <para>
/// Conversion to the reporting currency asks <see cref="IFxRateProvider.GetRatesOnAsync"/> once, only for the days that need a rate and the
/// currencies needed at any of them (never <c>GetRateAsync</c>: a past day must not fall back to the newest rate). A foreign currency whose net
/// worth at a point is exactly zero needs no rate there; with none needing one the point is the reporting currency's own figure and no call is
/// made. Each currency is converted once, with banker's rounding, and each point is all or nothing: one missing rate leaves that point without an
/// amount, with the provider's reason.
/// </para>
/// </remarks>
public sealed class GetMonthlyReportHandler(BudgetStateLoader loader, IFxRateProvider rates, IClock clock)
    : IQueryHandler<GetMonthlyReport, Result<MonthlyReportDto>>
{
    /// <inheritdoc />
    public async ValueTask<Result<MonthlyReportDto>> Handle(GetMonthlyReport query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var loaded = await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult<MonthlyReportDto>();
        }

        var snapshot = loaded.Value;
        if (snapshot.Settings is not { } settings)
        {
            return Result.Fail<MonthlyReportDto>(AppError.NotFound(BudgetErrorCodes.SettingsNotFound));
        }

        // One reading of the clock: the current month, the end day and the day the report is known on are the same day.
        var today = settings.Today(clock.UtcNow);
        var current = YearMonth.FromDate(today);
        var month = query.Month ?? current;
        if (month > current)
        {
            return Result.Fail<MonthlyReportDto>(AppError.BusinessRule(BudgetErrorCodes.ReportMonthInFuture));
        }

        var reporting = settings.ReportingCurrency;
        var points = BudgetState.ReplayMonthEnds(snapshot.Buckets, snapshot.Journal, today, month.Previous(), month);
        var start = points[0];
        var end = points[1];

        var lines = LinesOf(snapshot, month.FirstDay, end.Day);
        var plans = PlansOf(snapshot, month == current ? end.State : snapshot.StateAsOf(today), month);
        var worthStart = NetWorth(start.State);
        var worthEnd = NetWorth(end.State);

        var included = lines.Keys.Where(currency => lines[currency].HasFigures)
            .Concat(plans.Rows.Where(row => row.HasFigures).Select(row => row.Currency))
            .Concat(worthStart.Where(worth => worth.Value.Amount != 0m).Select(worth => worth.Key))
            .Concat(worthEnd.Where(worth => worth.Value.Amount != 0m).Select(worth => worth.Key))
            .Distinct()
            .OrderBy(currency => currency == reporting ? 0 : 1)
            .ThenBy(currency => currency.Code, StringComparer.Ordinal)
            .ToList();

        // A currency with exactly zero net worth at a point needs no rate there: only the other foreign currencies are converted.
        var neededAtStart = included.Where(currency => currency != reporting && Worth(worthStart, currency).Amount != 0m).ToList();
        var neededAtEnd = included.Where(currency => currency != reporting && Worth(worthEnd, currency).Amount != 0m).ToList();
        var days = new List<DateOnly>();
        if (neededAtStart.Count > 0)
        {
            days.Add(start.Day);
        }

        if (neededAtEnd.Count > 0)
        {
            days.Add(end.Day);
        }

        IReadOnlyDictionary<DateOnly, Result<FxRatesOn>>? rateSets = null;
        if (days.Count > 0)
        {
            rateSets = await rates.GetRatesOnAsync(days, [reporting, .. neededAtStart.Union(neededAtEnd)], cancellationToken).ConfigureAwait(false);
        }

        var convertedStart = ToReporting(start.Day, worthStart, neededAtStart, reporting, rateSets);
        var convertedEnd = ToReporting(end.Day, worthEnd, neededAtEnd, reporting, rateSets);

        IReadOnlyList<MonthlyCurrencySectionDto> sections =
        [
            .. included.Select(currency => Section(
                currency,
                Worth(worthStart, currency),
                Worth(worthEnd, currency),
                lines.TryGetValue(currency, out var found) ? found : new Lines(currency),
                plans.Waived.TryGetValue(currency, out var waived) ? waived : Money.Zero(currency),
                convertedStart.Conversions.GetValueOrDefault(currency),
                convertedEnd.Conversions.GetValueOrDefault(currency),
                [.. plans.Rows.Where(row => row.Currency == currency).Select(row => row.Dto)])),
        ];

        Money? change = convertedStart.Total.Amount is { } before && convertedEnd.Total.Amount is { } after ? after - before : null;
        return Result.Ok(new MonthlyReportDto(
            month, start.Day, end.Day, today, reporting, sections, new MonthlyReportingSummaryDto(convertedStart.Total, convertedEnd.Total, change)));
    }

    private static MonthlyCurrencySectionDto Section(
        Currency currency,
        Money worthStart,
        Money worthEnd,
        Lines lines,
        Money waived,
        ConversionDto? startConversion,
        ConversionDto? endConversion,
        IReadOnlyList<MonthlyPlanDto> plans) =>
        new(
            currency,
            worthStart,
            worthEnd,
            worthEnd - worthStart,
            lines.Income,
            lines.OpeningBalances,
            lines.Spends,
            lines.TransfersIn,
            lines.TransfersOut,
            lines.AdjustmentsUp,
            lines.AdjustmentsDown,
            lines.LoansOpened,
            lines.LoansOpenedToOutside,
            lines.LoansRepaid,
            lines.LoansRepaidFromOutside,
            waived,
            startConversion,
            endConversion,
            plans);

    // The sum of Available over every bucket of each currency: savings, Unallocated, investment (net invested) and archived buckets.
    private static Dictionary<Currency, Money> NetWorth(BudgetState state)
    {
        var worth = new Dictionary<Currency, Money>();
        foreach (var balance in state.Balances)
        {
            var available = balance.Available;
            worth[available.Currency] = worth.TryGetValue(available.Currency, out var sum) ? sum + available : available;
        }

        return worth;
    }

    private static Money Worth(Dictionary<Currency, Money> worth, Currency currency) =>
        worth.TryGetValue(currency, out var found) ? found : Money.Zero(currency);

    // The month's lines, from the effective entries (not reversed, never a reversal: over the whole journal) dated from the first day
    // through the end day. A plan's waivers, definitions and recorded balances move no money and give no line.
    private static Dictionary<Currency, Lines> LinesOf(BudgetSnapshot snapshot, DateOnly from, DateOnly through)
    {
        var reversed = BudgetState.ReversedEntryIds(snapshot.Journal);
        var lines = new Dictionary<Currency, Lines>();

        Lines Of(Currency currency)
        {
            if (!lines.TryGetValue(currency, out var found))
            {
                lines[currency] = found = new Lines(currency);
            }

            return found;
        }

        foreach (var entry in snapshot.Journal)
        {
            if (entry is Reversal || reversed.Contains(entry.Id) || entry.OccurredOn < from || entry.OccurredOn > through)
            {
                continue;
            }

            switch (entry)
            {
                case Deposit deposit:
                    Of(deposit.Amount.Currency).Income += deposit.Amount;
                    break;
                case OpeningBalance opening:
                    Of(opening.Amount.Currency).OpeningBalances += opening.Amount;
                    break;
                case Spend spend:
                    Of(spend.Amount.Currency).Spends += spend.Amount;
                    break;
                case Adjustment { Direction: AdjustmentDirection.Increase } increase:
                    Of(increase.Amount.Currency).AdjustmentsUp += increase.Amount;
                    break;
                case Adjustment { Direction: AdjustmentDirection.Decrease } decrease:
                    Of(decrease.Amount.Currency).AdjustmentsDown += decrease.Amount;
                    break;
                case Transfer transfer:
                    Of(transfer.ToAmount.Currency).TransfersIn += transfer.ToAmount;
                    Of(transfer.FromAmount.Currency).TransfersOut += transfer.FromAmount;
                    break;
                case Borrow borrow:
                    var opened = Of(borrow.Principal.Currency);
                    opened.LoansOpened += borrow.Principal;
                    if (borrow.ToBucketId is null)
                    {
                        opened.LoansOpenedToOutside += borrow.Principal;
                    }

                    break;
                case Repayment repayment:
                    var repaid = Of(repayment.Amount.Currency);
                    repaid.LoansRepaid += repayment.Amount;
                    if (repayment.FromBucketId is null)
                    {
                        repaid.LoansRepaidFromOutside += repayment.Amount;
                    }

                    break;
            }
        }

        return lines;
    }

    // Each plan that covers the month (from its first month through its effective end, open without an end) or has a non-zero figure in it,
    // in the replay order of their creation (as GetPlansHandler lists them); the effective waivers of the month per currency come from every plan.
    private static PlanRows PlansOf(BudgetSnapshot snapshot, BudgetState state, YearMonth month)
    {
        var rows = new List<PlanRow>();
        var waived = new Dictionary<Currency, Money>();

        foreach (var plan in state.Plans)
        {
            var standing = PlanSchedule.StandingAt(plan, month);
            var currency = plan.Currency;
            waived[currency] = waived.TryGetValue(currency, out var sum) ? sum + standing.Waived : standing.Waived;

            var effectiveEnd = PlanSchedule.EffectiveEnd(plan);
            var covers = month >= plan.ValidFrom && (effectiveEnd is not { } last || month <= last);
            var hasFigures = standing.Accrued.Amount != 0m || standing.Contributed.Amount != 0m || standing.Waived.Amount != 0m || standing.ShortfallCarriedOut.Amount != 0m;
            if (!covers && !hasFigures)
            {
                continue;
            }

            // Plans are never on Unallocated (the only bucket without a name), and a plan's bucket is always one of the owner's buckets.
            var bucket = snapshot.FindBucket(plan.BucketId.Value)
                ?? throw new InvalidOperationException($"Plan {plan.PlanId} refers to bucket {plan.BucketId}, which is not among the owner's buckets.");
            var name = bucket.Name ?? throw new InvalidOperationException($"Plan {plan.PlanId} is on the system bucket {plan.BucketId}, which has no name.");
            var paused = plan.PauseIn(month)?.Mode is { } mode ? PlanContractMapping.ToContract(mode) : (Contracts.V1.Plans.PauseMode?)null;

            rows.Add(new PlanRow(
                currency,
                hasFigures,
                new MonthlyPlanDto(plan.PlanId.Value, plan.BucketId.Value, name, standing.Accrued, standing.Contributed, standing.Waived, standing.ShortfallCarriedOut, paused)));
        }

        return new PlanRows(rows, waived);
    }

    // The net worth of a point converted to the reporting currency: nothing to convert (no foreign currency with a non-zero worth at the point)
    // gives the reporting currency's own figure; otherwise the day's rates, all or nothing.
    private static ConvertedPoint ToReporting(
        DateOnly day,
        Dictionary<Currency, Money> worth,
        List<Currency> foreign,
        Currency reporting,
        IReadOnlyDictionary<DateOnly, Result<FxRatesOn>>? rateSets)
    {
        var own = Worth(worth, reporting);
        if (foreign.Count == 0 || rateSets is null)
        {
            return new ConvertedPoint(new ConvertedTotalDto(own, RateDate: null, UnavailableReason: null), new Dictionary<Currency, ConversionDto>());
        }

        var answer = rateSets[day];
        if (answer.IsFailed)
        {
            return new ConvertedPoint(new ConvertedTotalDto(Amount: null, RateDate: null, ReasonOf(answer)), new Dictionary<Currency, ConversionDto>());
        }

        var conversions = new Dictionary<Currency, ConversionDto>();
        var total = own;
        foreach (var currency in foreign)
        {
            var rate = answer.Value.Rate(currency, reporting);
            var converted = rate.Convert(Worth(worth, currency));
            conversions[currency] = new ConversionDto(converted, rate.Rate, rate.Date);
            total += converted;
        }

        return new ConvertedPoint(new ConvertedTotalDto(total, answer.Value.RateDate, UnavailableReason: null), conversions);
    }

    // The provider's own code (fx.rate_unavailable); a failure without one is a bug in the provider.
    private static string ReasonOf(IResultBase failed) =>
        failed.Errors.OfType<AppError>().FirstOrDefault()?.Code
        ?? throw new InvalidOperationException("The exchange rate provider failed without an error code.");

    private sealed record PlanRow(Currency Currency, bool HasFigures, MonthlyPlanDto Dto);

    private sealed record PlanRows(IReadOnlyList<PlanRow> Rows, IReadOnlyDictionary<Currency, Money> Waived);

    private sealed record ConvertedPoint(ConvertedTotalDto Total, IReadOnlyDictionary<Currency, ConversionDto> Conversions);

    // One currency's lines of the month, all zero to begin with.
    private sealed class Lines(Currency currency)
    {
        public Money Income { get; set; } = Money.Zero(currency);

        public Money OpeningBalances { get; set; } = Money.Zero(currency);

        public Money Spends { get; set; } = Money.Zero(currency);

        public Money TransfersIn { get; set; } = Money.Zero(currency);

        public Money TransfersOut { get; set; } = Money.Zero(currency);

        public Money AdjustmentsUp { get; set; } = Money.Zero(currency);

        public Money AdjustmentsDown { get; set; } = Money.Zero(currency);

        public Money LoansOpened { get; set; } = Money.Zero(currency);

        public Money LoansOpenedToOutside { get; set; } = Money.Zero(currency);

        public Money LoansRepaid { get; set; } = Money.Zero(currency);

        public Money LoansRepaidFromOutside { get; set; } = Money.Zero(currency);

        // Entries carry amounts above zero, so a line is non-zero exactly when an entry of its kind exists.
        public bool HasFigures =>
            new[] { Income, OpeningBalances, Spends, TransfersIn, TransfersOut, AdjustmentsUp, AdjustmentsDown, LoansOpened, LoansRepaid }
                .Any(line => line.Amount != 0m);
    }
}
