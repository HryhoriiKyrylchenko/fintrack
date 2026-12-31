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
/// <remarks>
/// The total is made as on the overview, over the buckets above zero: each currency's sum is converted once, then the results are added.
/// So it equals the overview's when both have a total and no bucket is below zero (both leave out archived buckets); the overview
/// also needs the rate of a currency whose buckets are all empty. Each bucket's own conversion is its amount at the rate, rounded by
/// itself, so the conversions can differ from the total by minor units. A share is computed from the unrounded conversions, so that
/// the shares add up to 1 apart from their own rounding.
/// </remarks>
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

        var aboveZero = held.Select(item => item.Available).Where(available => available.Amount > 0m).ToList();
        var total = TotalOf(aboveZero, reporting, currentRates);
        var unroundedTotal = aboveZero.Sum(available => Unrounded(available, reporting, currentRates));
        DateOnly? oldestRateDate = currentRates.Count == 0 ? null : currentRates.Values.Min(rate => rate.Date);

        return Result.Ok(new AllocationSharesDto(
            today,
            reporting,
            new ConvertedTotalDto(total, oldestRateDate, UnavailableReason: null),
            [.. held.Select(item => Share(
                item.Bucket,
                item.Available,
                Conversion(item.Available, reporting, currentRates),
                ShareOf(item.Available, total, unroundedTotal, reporting, currentRates)))]));
    }

    // Each currency's sum is converted once; the reporting currency needs no conversion.
    private static Money TotalOf(List<Money> amounts, Currency reporting, Dictionary<Currency, FxRate> currentRates) =>
        amounts
            .GroupBy(amount => amount.Currency)
            .Select(group => group.Aggregate((sum, amount) => sum + amount))
            .Aggregate(
                Money.Zero(reporting),
                (total, subtotal) => total + (subtotal.Currency == reporting ? subtotal : currentRates[subtotal.Currency].Convert(subtotal)));

    // Each bucket is converted by itself; the reporting currency and a zero amount need no rate.
    private static ConversionDto? Conversion(Money available, Currency reporting, Dictionary<Currency, FxRate> currentRates)
    {
        if (available.Currency == reporting || available.Amount == 0m)
        {
            return null;
        }

        var rate = currentRates[available.Currency];
        return new ConversionDto(rate.Convert(available), rate.Rate, rate.Date);
    }

    // The value in the reporting currency before any rounding, for the shares only: it is never an amount of money.
    private static decimal Unrounded(Money available, Currency reporting, Dictionary<Currency, FxRate> currentRates) =>
        available.Currency == reporting || available.Amount == 0m
            ? available.Amount
            : available.Amount * currentRates[available.Currency].Rate;

    // Nothing is a share of a total of zero (also one that only rounds to zero), and a negative amount cannot be drawn.
    private static decimal? ShareOf(
        Money available,
        Money total,
        decimal unroundedTotal,
        Currency reporting,
        Dictionary<Currency, FxRate> currentRates) =>
        total.Amount == 0m || available.Amount < 0m
            ? null
            : decimal.Round(Unrounded(available, reporting, currentRates) / unroundedTotal, ShareDecimalPlaces, MidpointRounding.ToEven);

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
