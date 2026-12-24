using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Budget.Contracts.V1.Reports;

/// <summary>The answer to <see cref="GetAllocationShares"/>, version 1 of the contract. It is "as known today" (plan 2 C6).</summary>
/// <remarks>
/// A current total: the rates are the newest ones, as on the overview. All or nothing: when a needed rate is missing,
/// <paramref name="Total"/> carries the reason and no bucket has a conversion or a share; the own amounts stay. The total is
/// not the overview's: it leaves out the buckets below zero, which the overview subtracts, and as each bucket is converted by itself
/// it can also differ by minor units.
/// </remarks>
/// <param name="KnownOn">Today in the owner's time zone: the day of the amounts.</param>
/// <param name="ReportingCurrency">The owner's reporting currency. JSON: its code.</param>
/// <param name="Total">
/// What the shares are of: the sum, in the reporting currency, of the amounts above zero; its rate date is the oldest one used.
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
/// The amount in the reporting currency as a decimal fraction of the total, rounded to six places; <c>null</c> for an amount below
/// zero, when the total is zero and when a rate is missing.
/// </param>
public sealed record AllocationShareDto(
    Guid BucketId,
    string? Name,
    BucketKind Kind,
    BucketSystemRole SystemRole,
    Money Available,
    ConversionDto? Conversion,
    decimal? Share);
