using FinTrack.Budget.Domain.Buckets;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FluentResults;

namespace FinTrack.Budget.Domain.Journal;

/// <summary>
/// A bucket's limit from its date on (ARCHITECTURE 4.6, type name <c>LimitChanged</c>, plan 1b B1, B12): sets, raises or lowers
/// it, or removes it when <see cref="Limit"/> is <c>null</c>. Moves no money; a definition entry (invariant 6: a change that would
/// alter what a plan accrued in a month before the current one is refused).
/// </summary>
/// <remarks>
/// <para>
/// The limit in force on a day is the latest <c>LimitChanged</c> dated on or before it, the later in replay order of several dated
/// that day; it is compared with the bucket's <c>NetContributed</c>, never <c>Available</c>. Lowering it below
/// <c>NetContributed</c> is allowed: the goal counts as reached.
/// </para>
/// <para>
/// Whether the bucket exists, is an active user's bucket (not <c>Unallocated</c>) and has the limit's currency is checked by the
/// caller against the state.
/// </para>
/// </remarks>
public sealed class LimitChanged : JournalEntry, IDefinitionEntry
{
    /// <summary>The stored shape's version.</summary>
    public const int CurrentSchemaVersion = 1;

    // The mapping restores stored entries through this constructor; its parameter names match the properties.
    private LimitChanged(
        Guid id,
        OwnerId ownerId,
        int schemaVersion,
        DateTimeOffset recordedAt,
        DateOnly occurredOn,
        string? note,
        IReadOnlyList<string> tags,
        Guid? groupId,
        EntrySource source,
        string? externalId,
        BucketId bucketId,
        Money? limit)
        : base(id, ownerId, schemaVersion, recordedAt, occurredOn, note, tags, groupId, source, externalId)
    {
        BucketId = bucketId;
        Limit = limit;
    }

    /// <summary>The bucket.</summary>
    public BucketId BucketId { get; }

    /// <summary>The new limit, above zero, in the bucket's currency; <c>null</c> removes the limit.</summary>
    public Money? Limit { get; }

    /// <summary>
    /// A new limit, or its removal. Fails, reporting every broken rule, with <see cref="ErrorCodes.MoneyAmountNotPositive"/> (400) or
    /// <see cref="BudgetErrorCodes.EntryDateInFuture"/> (422).
    /// </summary>
    /// <param name="id">The client-generated ID.</param>
    /// <param name="ownerId">The owner.</param>
    /// <param name="bucketId">The bucket.</param>
    /// <param name="limit">The limit, or <c>null</c> to remove it.</param>
    /// <param name="occurredOn">The day the limit applies from.</param>
    /// <param name="today">Today in the owner's time zone.</param>
    /// <param name="info">Note, tags, source and group.</param>
    /// <param name="recordedAt">Now, from the clock.</param>
    public static Result<LimitChanged> Create(
        JournalEntryId id,
        OwnerId ownerId,
        BucketId bucketId,
        Money? limit,
        DateOnly occurredOn,
        DateOnly today,
        EntryInfo info,
        DateTimeOffset recordedAt)
    {
        ArgumentNullException.ThrowIfNull(info);

        var errors = new List<IError>();
        if (limit is { Amount: <= 0m })
        {
            errors.Add(AppError.Validation(ErrorCodes.MoneyAmountNotPositive));
        }

        if (occurredOn > today)
        {
            errors.Add(AppError.BusinessRule(BudgetErrorCodes.EntryDateInFuture));
        }

        return errors.Count > 0
            ? Result.Fail<LimitChanged>(errors)
            : Result.Ok(new LimitChanged(id.Value, ownerId, CurrentSchemaVersion, recordedAt, occurredOn, info.Note, info.Tags, info.GroupId, info.Source, externalId: null,
                bucketId, limit));
    }

    /// <inheritdoc />
    public override bool HasSameContent(JournalEntry other) =>
        HasSameCommonContent(other)
        && other is LimitChanged changed
        && BucketId == changed.BucketId
        && Limit == changed.Limit;
}
