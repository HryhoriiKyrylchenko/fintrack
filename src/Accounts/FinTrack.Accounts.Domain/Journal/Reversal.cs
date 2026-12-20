using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Results;
using FluentResults;

namespace FinTrack.Accounts.Domain.Journal;

/// <summary>
/// Cancels exactly one earlier entry of the Accounts journal (ARCHITECTURE 4.2, 14.2, type name <c>Reversal</c>, plan 1a D3): the state
/// builder then treats the reversed entry as if it never happened, at its original date. Its date is the day of the correction.
/// </summary>
/// <remarks>
/// Any entry except a reversal can be reversed, once; a reversal cannot be reversed (to redo, record a new balance). Whether the entry
/// exists and may be reversed is checked by the caller against the state.
/// </remarks>
public sealed class Reversal : AccountsJournalEntry
{
    /// <summary>The stored shape's version.</summary>
    public const int CurrentSchemaVersion = 1;

    // The mapping restores stored entries through this constructor; its parameter names match the properties.
    private Reversal(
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
        JournalEntryId reversedEntryId)
        : base(id, ownerId, schemaVersion, recordedAt, occurredOn, note, tags, groupId, source, externalId) =>
        ReversedEntryId = reversedEntryId;

    /// <summary>The entry this reversal cancels.</summary>
    public JournalEntryId ReversedEntryId { get; }

    /// <summary>A new reversal. Fails with <see cref="AccountsErrorCodes.EntryDateInFuture"/> when dated after <paramref name="today"/>.</summary>
    /// <param name="id">The client-generated ID.</param>
    /// <param name="ownerId">The owner.</param>
    /// <param name="reversedEntryId">The entry to cancel.</param>
    /// <param name="occurredOn">The day of the correction.</param>
    /// <param name="today">Today in the owner's time zone.</param>
    /// <param name="info">Note, tags and source.</param>
    /// <param name="recordedAt">Now, from the clock.</param>
    public static Result<Reversal> Create(
        JournalEntryId id,
        OwnerId ownerId,
        JournalEntryId reversedEntryId,
        DateOnly occurredOn,
        DateOnly today,
        EntryInfo info,
        DateTimeOffset recordedAt)
    {
        ArgumentNullException.ThrowIfNull(info);

        return occurredOn > today
            ? Result.Fail<Reversal>(AppError.BusinessRule(AccountsErrorCodes.EntryDateInFuture))
            : Result.Ok(new Reversal(id.Value, ownerId, CurrentSchemaVersion, recordedAt, occurredOn, info.Note, info.Tags, info.GroupId, info.Source, externalId: null, reversedEntryId));
    }

    /// <inheritdoc />
    public override bool HasSameContent(AccountsJournalEntry other) =>
        HasSameCommonContent(other)
        && other is Reversal reversal
        && ReversedEntryId == reversal.ReversedEntryId;
}
