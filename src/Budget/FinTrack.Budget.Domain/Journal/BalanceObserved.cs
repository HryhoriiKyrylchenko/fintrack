using FinTrack.Budget.Domain.Accounts;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FluentResults;

namespace FinTrack.Budget.Domain.Journal;

/// <summary>
/// The balance an account held on a day, as read from the bank or counted (ARCHITECTURE 4.2, 4.8, type name <c>BalanceObserved</c>,
/// plan 2 C2). It records a state, not a movement: it moves no money, so invariants 1 and 4 are untouched, and it is not a definition
/// entry, so invariant 6 does not apply. A mistake is corrected by a reversal; nothing refers to an observation, so it has no dependents.
/// </summary>
/// <remarks>
/// <para>
/// The balance is zero or above (the one exception to "every amount in an entry is above zero", contradiction 1 of plan 2) and in the
/// account's currency. An account's balance on a day is its latest effective observation dated on or before that day, the later in replay
/// order of several on one day (<c>BudgetState.AccountBalanceOn</c>).
/// </para>
/// <para>Whether the account belongs to the owner and is active is checked by the caller against the state.</para>
/// </remarks>
public sealed class BalanceObserved : JournalEntry
{
    /// <summary>The stored shape's version.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>The <c>rule</c> of a <c>validation.failed</c> for a balance below zero, at <c>balance</c>.</summary>
    public const string NotNegative = "NotNegative";

    // The mapping restores stored entries through this constructor; its parameter names match the properties.
    private BalanceObserved(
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
        AccountId accountId,
        Money balance)
        : base(id, ownerId, schemaVersion, recordedAt, occurredOn, note, tags, groupId, source, externalId)
    {
        AccountId = accountId;
        Balance = balance;
    }

    /// <summary>The account.</summary>
    public AccountId AccountId { get; }

    /// <summary>What the account held, zero or above, in its currency.</summary>
    public Money Balance { get; }

    /// <summary>
    /// A new observation of <paramref name="account"/>. Fails, reporting every broken rule, with <see cref="ErrorCodes.ValidationFailed"/>
    /// (400, field <c>balance</c>, rule <see cref="NotNegative"/>) for a balance below zero, <see cref="BudgetErrorCodes.AccountCurrencyMismatch"/>
    /// (422) for a balance in another currency, and <see cref="BudgetErrorCodes.EntryDateInFuture"/> (422) for a day after today.
    /// </summary>
    /// <param name="id">The client-generated ID.</param>
    /// <param name="ownerId">The owner.</param>
    /// <param name="account">The account the balance was read for.</param>
    /// <param name="balance">The balance.</param>
    /// <param name="occurredOn">The day the balance was read.</param>
    /// <param name="today">Today in the owner's time zone.</param>
    /// <param name="info">Note, tags, source and group.</param>
    /// <param name="recordedAt">Now, from the clock.</param>
    public static Result<BalanceObserved> Create(
        JournalEntryId id,
        OwnerId ownerId,
        Account account,
        Money balance,
        DateOnly occurredOn,
        DateOnly today,
        EntryInfo info,
        DateTimeOffset recordedAt)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(balance);
        ArgumentNullException.ThrowIfNull(info);

        var errors = new List<IError>();
        if (balance.Amount < 0m)
        {
            errors.Add(AppError.Validation(ErrorCodes.ValidationFailed, ("field", "balance"), ("rule", NotNegative)));
        }

        if (balance.Currency != account.Currency)
        {
            errors.Add(AppError.BusinessRule(BudgetErrorCodes.AccountCurrencyMismatch));
        }

        if (occurredOn > today)
        {
            errors.Add(AppError.BusinessRule(BudgetErrorCodes.EntryDateInFuture));
        }

        return errors.Count > 0
            ? Result.Fail<BalanceObserved>(errors)
            : Result.Ok(new BalanceObserved(id.Value, ownerId, CurrentSchemaVersion, recordedAt, occurredOn, info.Note, info.Tags, info.GroupId, info.Source, externalId: null,
                account.AccountId, balance));
    }

    /// <inheritdoc />
    public override bool HasSameContent(JournalEntry other) =>
        HasSameCommonContent(other)
        && other is BalanceObserved observed
        && AccountId == observed.AccountId
        && Balance == observed.Balance;
}
