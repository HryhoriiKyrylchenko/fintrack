using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using Mediator;

namespace FinTrack.Budget.Application.Reports;

/// <summary>
/// Answers <see cref="GetNetWorthHistory"/> (plan 2 step 23, C5, C6): one replay gives every month end of the range
/// (<see cref="BudgetState.ReplayMonthEnds"/>), and <see cref="NetWorthValuation"/> converts them with one request of rates. Read only:
/// nothing is written and nothing is logged.
/// </summary>
public sealed class GetNetWorthHistoryHandler(BudgetStateLoader loader, IFxRateProvider rates, IClock clock)
    : IQueryHandler<GetNetWorthHistory, Result<NetWorthHistoryDto>>
{
    /// <inheritdoc />
    public async ValueTask<Result<NetWorthHistoryDto>> Handle(GetNetWorthHistory query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var loaded = await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult<NetWorthHistoryDto>();
        }

        var snapshot = loaded.Value;
        if (snapshot.Settings is not { } settings)
        {
            return Result.Fail<NetWorthHistoryDto>(AppError.NotFound(BudgetErrorCodes.SettingsNotFound));
        }

        var today = settings.Today(clock.UtcNow);
        var range = ReportRange.Resolve(query.From, query.To, YearMonth.FromDate(today));
        if (range.IsFailed)
        {
            return range.ToResult<NetWorthHistoryDto>();
        }

        var reporting = settings.ReportingCurrency;
        var monthEnds = BudgetState.ReplayMonthEnds(snapshot.Buckets, snapshot.Journal, today, range.Value.From, range.Value.To);
        var worth = monthEnds
            .Select(end => (end.Day, Worth: (IReadOnlyDictionary<Currency, Money>)NetWorthValuation.Of(end.State)))
            .ToList();

        IReadOnlyList<Currency> currencies =
        [
            .. worth
                .SelectMany(point => point.Worth.Where(amount => amount.Value.Amount != 0m).Select(amount => amount.Key))
                .Distinct()
                .ReportOrder(reporting),
        ];

        var converted = await NetWorthValuation.ConvertAsync(worth, reporting, rates, cancellationToken).ConfigureAwait(false);

        IReadOnlyList<NetWorthPointDto> points =
        [
            .. monthEnds.Select((end, index) => new NetWorthPointDto(
                end.Month,
                end.Day,
                [.. currencies.Select(currency => new NetWorthAmountDto(
                    NetWorthValuation.Worth(worth[index].Worth, currency),
                    converted[index].Conversions.GetValueOrDefault(currency)))],
                converted[index].Total)),
        ];

        return Result.Ok(new NetWorthHistoryDto(today, range.Value.From, range.Value.To, reporting, currencies, points, FirstEntryMonth(snapshot)));
    }

    // The entries that move money; plan, pause, waiver, limit and repayment-plan definitions do not.
    private static YearMonth? FirstEntryMonth(BudgetSnapshot snapshot) =>
        snapshot.Effective()
            .Where(entry => entry is OpeningBalance or Deposit or Spend or Adjustment or Transfer or Borrow or Repayment)
            .Select(entry => (YearMonth?)YearMonth.FromDate(entry.OccurredOn))
            .Min();
}
