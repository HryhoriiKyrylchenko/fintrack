using MongoDB.Bson;

namespace FinTrack.Tools.Migrate.AccountsFromBudget;

/// <summary>The outcome of one check, as printed: its name, whether it passed and, when it failed, a count (never amounts, names or IDs).</summary>
internal sealed record CheckOutcome(string Name, bool Passed, string? Detail = null);

/// <summary>What the Accounts collections hold for the owner before the migration.</summary>
internal enum TargetState
{
    /// <summary>Nothing: no account, no entry, no head.</summary>
    Empty,

    /// <summary>
    /// Exactly the documents to move, byte for byte: a repeated run after a crash between the inserts and the deletes. The transaction makes
    /// that impossible, but the check still covers it (C23); the run then only deletes on the Budget side and keeps the Accounts head.
    /// </summary>
    ExactlyTheMovedDocuments,

    /// <summary>Anything else: the owner is refused.</summary>
    Other,
}

/// <summary>The closure checks and what they read.</summary>
/// <param name="Checks">Every check's outcome, in the order printed.</param>
/// <param name="Target">What the Accounts collections hold for the owner.</param>
/// <param name="Budget">The remaining Budget documents read with Budget's mapping, or <c>null</c> when they failed to read.</param>
/// <param name="Source">The documents to move read with the Accounts mapping, or <c>null</c> when they failed to read.</param>
internal sealed record Closure(IReadOnlyList<CheckOutcome> Checks, TargetState Target, BudgetDocuments? Budget, AccountsDocuments? Source)
{
    public bool Passed => Checks.All(check => check.Passed);
}

/// <summary>
/// The closure of the documents to move (plan 2 C23), checked before anything is written; for an owner that fails any check nothing is
/// written. Besides C23's four checks, the owner needs Budget's ledger head (its version is raised), and every document must pass strict
/// reading with the mapping of the context that will hold it, so a document no mapping reads is never moved.
/// </summary>
internal static class ClosureChecks
{
    /// <summary>The refusal when <c>accounts_*</c> already hold other documents for the owner (the window of step 17, C23).</summary>
    public const string WindowExplanation =
        "accounts_accounts, accounts_journal or accounts_ledger_heads already hold documents of this owner that are not the ones to move. " +
        "This happens when accounts were created with the new build (POST /v1/accounts) before this migration ran: the window between plan 2 " +
        "steps 17 and 18. The way back: restore the backup (scripts/backup-local.ps1 -Restore <folder>), or remove the accounts created in " +
        "the window (and their entries and the owner's accounts_ledger_heads document), then run again.";

    public static Closure Run(OwnerDocuments documents, MoveSet set)
    {
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(set);

        var target = TargetOf(documents, set);
        var checks = new List<CheckOutcome>
        {
            NoRemainingReference(documents, set),
            GroupsHoldOnlyMovedEntries(set),
            ObservationsNameMovedAccounts(set),
            new("the Accounts collections hold nothing for the owner, or exactly the documents to move", target != TargetState.Other,
                target == TargetState.Other ? WindowExplanation : null),
            new("Budget's ledger head exists", documents.BudgetHead is not null, documents.BudgetHead is null ? "no head in budget_ledger_heads" : null),
        };

        AccountsDocuments? source = null;
        checks.Add(Check("every document to move passes strict reading with the Accounts mapping", () => source = StrictReading.Accounts(set.Accounts, set.Journal)));

        BudgetDocuments? budget = null;
        checks.Add(Check("every remaining Budget document passes strict reading with Budget's mapping",
            () => budget = StrictReading.Budget(documents.Settings, documents.Buckets, set.RemainingJournal)));

        return new Closure(checks, target, budget, source);
    }

    /// <summary>Runs <paramref name="check"/>; an exception fails it with its type only (its message may quote a stored value).</summary>
    public static CheckOutcome Check(string name, Action check)
    {
        ArgumentNullException.ThrowIfNull(check);
        try
        {
            check();
            return new CheckOutcome(name, true);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new CheckOutcome(name, false, exception.GetType().Name);
        }
    }

    /// <summary>
    /// Runs the comparison <paramref name="equal"/>: <c>false</c> fails it with the detail "not equal"; an exception fails it with its type
    /// only (its message may quote a stored value).
    /// </summary>
    public static CheckOutcome Equal(string name, Func<bool> equal)
    {
        ArgumentNullException.ThrowIfNull(equal);
        try
        {
            return equal() ? new CheckOutcome(name, true) : new CheckOutcome(name, false, "not equal");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new CheckOutcome(name, false, exception.GetType().Name);
        }
    }

    // No remaining Budget document (entry, bucket, settings) holds a moved ID anywhere but in its own _id and ownerId.
    private static CheckOutcome NoRemainingReference(OwnerDocuments documents, MoveSet set)
    {
        var referencing = set.RemainingJournal.Concat(documents.Buckets).Concat(documents.Settings)
            .Count(document => RawDocuments.ReferencedIds(document).Any(set.MovedIds.Contains));

        return new CheckOutcome("no remaining Budget document references a moved ID", referencing == 0,
            referencing == 0 ? null : $"{referencing} document(s) reference a moved ID");
    }

    // Every group (groupId) of a moved entry holds only moved entries.
    private static CheckOutcome GroupsHoldOnlyMovedEntries(MoveSet set)
    {
        var groups = set.Journal.Select(GroupOf).OfType<Guid>().ToHashSet();
        var mixed = set.RemainingJournal.Count(entry => GroupOf(entry) is { } group && groups.Contains(group));

        return new CheckOutcome("every group of a moved entry holds only moved entries", mixed == 0,
            mixed == 0 ? null : $"{mixed} remaining entr(ies) share a group with a moved entry");
    }

    // Every moved observation's account is among the moved accounts.
    private static CheckOutcome ObservationsNameMovedAccounts(MoveSet set)
    {
        var accounts = set.Accounts.Select(RawDocuments.Id).ToHashSet();
        var orphans = set.Observations.Count(observed =>
            RawDocuments.AsGuid(observed.GetValue(MigrationCollections.AccountElement, BsonNull.Value)) is not { } account || !accounts.Contains(account));

        return new CheckOutcome("every moved observation's account is among the moved accounts", orphans == 0,
            orphans == 0 ? null : $"{orphans} observation(s) name an account that does not move");
    }

    private static TargetState TargetOf(OwnerDocuments documents, MoveSet set)
    {
        if (documents.TargetAccounts.Count == 0 && documents.TargetJournal.Count == 0 && documents.AccountsHead is null)
        {
            return TargetState.Empty;
        }

        return !set.IsEmpty
            && RawDocuments.SameDocuments(documents.TargetAccounts, set.Accounts)
            && RawDocuments.SameDocuments(documents.TargetJournal, set.Journal)
                ? TargetState.ExactlyTheMovedDocuments
                : TargetState.Other;
    }

    private static Guid? GroupOf(BsonDocument entry) =>
        RawDocuments.AsGuid(entry.GetValue(MigrationCollections.GroupElement, BsonNull.Value));
}
