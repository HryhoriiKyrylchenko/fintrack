using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using Mediator;

namespace FinTrack.Budget.Application.Reports;

/// <summary>
/// Answers <see cref="GetAllocationShares"/> (plan 2 step 23, C5): today's <c>Available</c> of the active buckets, converted with the
/// current rate (<see cref="IFxRateProvider.GetRateAsync"/>, as on the overview), and each one's share of the amounts above zero.
/// Read only.
/// </summary>
public sealed class GetAllocationSharesHandler(BudgetStateLoader loader, IFxRateProvider rates, IClock clock)
    : IQueryHandler<GetAllocationShares, Result<AllocationSharesDto>>
{
    private const int ShareDecimalPlaces = 6;

    /// <inheritdoc />
    public async ValueTask<Result<AllocationSharesDto>> Handle(GetAllocationShares query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var loaded = await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult<AllocationSharesDto>();
        }

        var snapshot = loaded.Value;
        if (snapshot.Settings is not { } settings)
        {
            return Result.Fail<AllocationSharesDto>(AppError.NotFound(BudgetErrorCodes.SettingsNotFound));
        }

        var today = settings.Today(clock.UtcNow);
        var state = snapshot.StateAsOf(today);
        var reporting = settings.ReportingCurrency;
        var held = snapshot.Buckets
            .Where(bucket => bucket.Status == BucketStatus.Active)
            .OrderBy(bucket => bucket.CreatedAt)
            .ThenBy(bucket => bucket.Id)
            .Select(bucket => (Bucket: bucket, state.BalanceOf(bucket.BucketId).Available))
            .ToList();

        // One rate per foreign currency that holds something; all or nothing.
        var needed = held
            .Where(item => item.Available.Currency != reporting && item.Available.Amount != 0m)
            .Select(item => item.Available.Currency)
            .Distinct();
        var currentRates = new Dictionary<Currency, FxRate>();
        foreach (var currency in needed)
        {
            var rate = await rates.GetRateAsync(currency, reporting, cancellationToken).ConfigureAwait(false);
            if (rate.IsFailed)
            {
                return Result.Ok(new AllocationSharesDto(
                    today,
                    reporting,
                    new ConvertedTotalDto(Amount: null, RateDate: null, NetWorthValuation.ReasonOf(rate)),
                    [.. held.Select(item => Share(item.Bucket, item.Available, conversion: null, share: null))]));
            }

            currentRates[currency] = rate.Value;
        }

        var converted = held.Select(item => Convert(item.Bucket, item.Available, reporting, currentRates)).ToList();
        var total = converted
            .Where(item => item.InReporting.Amount > 0m)
            .Aggregate(Money.Zero(reporting), (sum, item) => sum + item.InReporting);
        DateOnly? oldestRateDate = currentRates.Count == 0 ? null : currentRates.Values.Min(rate => rate.Date);

        return Result.Ok(new AllocationSharesDto(
            today,
            reporting,
            new ConvertedTotalDto(total, oldestRateDate, UnavailableReason: null),
            [.. converted.Select(item => Share(item.Bucket, item.Available, item.Conversion, ShareOf(item.Available, item.InReporting, total)))]));
    }

    // Each bucket is converted by itself; the reporting currency and a zero amount need no rate.
    private static (Bucket Bucket, Money Available, ConversionDto? Conversion, Money InReporting) Convert(
        Bucket bucket,
        Money available,
        Currency reporting,
        Dictionary<Currency, FxRate> currentRates)
    {
        if (available.Currency == reporting)
        {
            return (bucket, available, null, available);
        }

        if (available.Amount == 0m)
        {
            return (bucket, available, null, Money.Zero(reporting));
        }

        var rate = currentRates[available.Currency];
        var amount = rate.Convert(available);
        return (bucket, available, new ConversionDto(amount, rate.Rate, rate.Date), amount);
    }

    // Nothing is a share of nothing, and a negative amount cannot be drawn. The sign is the own amount's: a tiny one can convert to zero.
    private static decimal? ShareOf(Money available, Money inReporting, Money total) =>
        total.Amount == 0m || available.Amount < 0m
            ? null
            : decimal.Round(inReporting.Amount / total.Amount, ShareDecimalPlaces, MidpointRounding.ToEven);

    private static AllocationShareDto Share(Bucket bucket, Money available, ConversionDto? conversion, decimal? share) =>
        new(
            bucket.Id,
            bucket.Name,
            BucketContractMapping.ToContract(bucket.Kind),
            BucketContractMapping.ToContract(bucket.SystemRole),
            available,
            conversion,
            share);
}
