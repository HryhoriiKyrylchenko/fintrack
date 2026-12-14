using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FluentResults;

namespace FinTrack.Budget.Application.Buckets;

/// <summary>
/// The confirmed answer to "Raise the limit to X?" (ARCHITECTURE 4.6, plan 1b B12) that a command adding money to a bucket may carry
/// (<c>AddDeposit</c>; later an allocation line, B16): a <c>LimitChanged</c> of the receiving bucket to <paramref name="Limit"/>, dated
/// like the money and written in the same commit under the command's group (B15).
/// </summary>
/// <param name="Id">The <c>LimitChanged</c> entry's ID, a version 7 UUID from the client.</param>
/// <param name="Limit">The new limit, above zero, in the money's currency.</param>
public sealed record RaiseLimit(Guid Id, Money Limit)
{
    /// <summary>The rule code for IDs of one command that are not all different (entry IDs and the group ID).</summary>
    public const string DistinctIds = "DistinctIds";

    /// <summary>
    /// The raise's entry and its rules about the receiving <paramref name="bucket"/> (<see cref="LimitRules.CheckTarget"/>), for a
    /// command's draft: dated <paramref name="occurredOn"/> (the money's date), with the context's group.
    /// </summary>
    /// <param name="context">The command's write context.</param>
    /// <param name="entryId">The raise's entry ID (one of <see cref="JournalWriteContext.EntryIds"/>).</param>
    /// <param name="bucket">The bucket that receives the money.</param>
    /// <param name="occurredOn">The money's date.</param>
    public (Result<JournalEntry> Entry, Result Rules) Draft(JournalWriteContext context, JournalEntryId entryId, Bucket bucket, DateOnly occurredOn)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(bucket);

        var entry = LimitChanged.Create(
                entryId, context.Owner, bucket.BucketId, Limit, occurredOn, context.Today, new EntryInfo(null, [], EntrySource.Manual, context.GroupId), context.Now)
            .Map(changed => (JournalEntry)changed);
        return (entry, LimitRules.CheckTarget(bucket, Limit));
    }
}

/// <summary>The rules about the bucket of a limit (plan 1b B12) that <c>SetBucketLimit</c> and a raise share.</summary>
public static class LimitRules
{
    /// <summary>
    /// A user's bucket (<see cref="BudgetErrorCodes.BucketSystemBucket"/>: <c>Unallocated</c> has no limit), active
    /// (<see cref="BudgetErrorCodes.BucketArchived"/>) and, unless the limit is removed, in the limit's currency
    /// (<see cref="BudgetErrorCodes.BucketCurrencyMismatch"/>). Savings and investment buckets alike (4.6, 4.9).
    /// </summary>
    public static Result CheckTarget(Bucket bucket, Money? limit)
    {
        ArgumentNullException.ThrowIfNull(bucket);

        if (bucket.SystemRole != BucketSystemRole.None)
        {
            return Result.Fail(AppError.BusinessRule(BudgetErrorCodes.BucketSystemBucket));
        }

        if (bucket.Status == BucketStatus.Archived)
        {
            return Result.Fail(AppError.BusinessRule(BudgetErrorCodes.BucketArchived));
        }

        return limit is not null && limit.Currency != bucket.Currency
            ? Result.Fail(AppError.BusinessRule(BudgetErrorCodes.BucketCurrencyMismatch))
            : Result.Ok();
    }
}
