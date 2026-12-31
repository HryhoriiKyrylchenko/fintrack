using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Budget.Contracts.V1.Reports;

/// <summary>The answer to <see cref="GetAllocationShares"/>, version 1 of the contract. It is "as known today" (plan 2 C6).</summary>
/// <remarks>
/// A current total: the rates are the newest ones, as on the overview. All or nothing: when a needed rate is missing,
/// <paramref name="Total"/> carries the reason and no bucket has a conversion or a share; the own amounts stay.
/// The total converts the sum of each currency once, as the overview does, over the buckets above zero. So it equals the overview's
/// total when both have a total and no bucket is below zero (both leave out archived buckets). The overview also needs the rate of
/// a currency whose buckets are all empty. Each bucket's conversion is rounded by itself, so the buckets' conversions can differ
/// from the total by minor units.
/// </remarks>
/// <param name="KnownOn">Today in the owner's time zone: the day of the amounts.</param>
/// <param name="ReportingCurrency">The owner's reporting currency. JSON: its code.</param>
/// <param name="Total">
/// What the shares are of: the amounts above zero, summed per currency, each sum converted to the reporting currency once, then added;
/// its rate date is the oldest one used.
/// </param>
/// <param name="Buckets">Every active bucket and <c>Unallocated</c>, in the order the buckets were created; archived ones are left out.</param>
public sealed record AllocationSharesDto(
    DateOnly KnownOn,
    Currency ReportingCurrency,
    ConvertedTotalDto Total,
    IReadOnlyList<AllocationShareDto> Buckets);

/// <summary>One bucket's amount and share.</summary>
/// <param name="BucketId">The bucket (a GUID string in JSON).</param>
/// <param name="Name">The bucket's name; <c>null</c> for <c>Unallocated</c>.</param>
/// <param name="Kind">Savings or investment.</param>
/// <param name="SystemRole">Whether it is the <c>Unallocated</c> bucket.</param>
/// <param name="Available">
/// The bucket's <c>Available</c> today, in its own currency (an investment bucket's net invested, which may be below zero).
/// </param>
/// <param name="Conversion">
/// <paramref name="Available"/> converted to the reporting currency; <c>null</c> for the reporting currency itself, when the amount is
/// zero, and when any needed rate is missing.
/// </param>
/// <param name="Share">
/// The bucket's part of the amounts above zero, as a decimal fraction computed from their values in the reporting currency before any
/// rounding (so not from <paramref name="Conversion"/> over the total), rounded to six places; <c>null</c> for an amount below zero,
/// when the total is zero and when a rate is missing.
/// </param>
public sealed record AllocationShareDto(
    Guid BucketId,
    string? Name,
    BucketKind Kind,
    BucketSystemRole SystemRole,
    Money Available,
    ConversionDto? Conversion,
    decimal? Share);
