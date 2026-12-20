using MongoDB.Bson;

namespace FinTrack.Tools.Migrate.AccountsFromBudget;

/// <summary>
/// What moves for one owner (plan 2 C23): every <c>budget_accounts</c> document, every <c>BalanceObserved</c> in <c>budget_journal</c>,
/// and every <c>Reversal</c> whose <c>reversedEntryId</c> is one of them. Everything else in <c>budget_journal</c> remains.
/// </summary>
internal sealed class MoveSet
{
    private MoveSet(
        IReadOnlyList<BsonDocument> accounts,
        IReadOnlyList<BsonDocument> observations,
        IReadOnlyList<BsonDocument> reversals,
        IReadOnlyList<BsonDocument> remainingJournal)
    {
        Accounts = accounts;
        Observations = observations;
        Reversals = reversals;
        Journal = [.. observations, .. reversals];
        RemainingJournal = remainingJournal;
        MovedIds = accounts.Concat(Journal).Select(RawDocuments.Id).ToHashSet();
    }

    /// <summary>The accounts to move to <c>accounts_accounts</c>.</summary>
    public IReadOnlyList<BsonDocument> Accounts { get; }

    /// <summary>The observations to move to <c>accounts_journal</c>.</summary>
    public IReadOnlyList<BsonDocument> Observations { get; }

    /// <summary>The reversals of those observations, moved with them.</summary>
    public IReadOnlyList<BsonDocument> Reversals { get; }

    /// <summary>The observations and their reversals: everything to move to <c>accounts_journal</c>.</summary>
    public IReadOnlyList<BsonDocument> Journal { get; }

    /// <summary>The Budget entries that stay.</summary>
    public IReadOnlyList<BsonDocument> RemainingJournal { get; }

    /// <summary>The <c>_id</c> of every document that moves.</summary>
    public IReadOnlySet<Guid> MovedIds { get; }

    /// <summary>Whether nothing moves.</summary>
    public bool IsEmpty => Accounts.Count == 0 && Journal.Count == 0;

    /// <summary>The counts the output may show (never amounts, names or account IDs, 2.7).</summary>
    public string Counts => $"accounts {Accounts.Count}, observations {Observations.Count}, reversals {Reversals.Count}";

    public static MoveSet From(OwnerDocuments documents)
    {
        ArgumentNullException.ThrowIfNull(documents);

        var observations = documents.BudgetJournal.Where(entry => TypeOf(entry) == MigrationCollections.ObservationType).ToList();
        var observationIds = observations.Select(RawDocuments.Id).ToHashSet();
        var reversals = documents.BudgetJournal
            .Where(entry => TypeOf(entry) == MigrationCollections.ReversalType
                && RawDocuments.AsGuid(entry.GetValue(MigrationCollections.ReversedEntryElement, BsonNull.Value)) is { } reversed
                && observationIds.Contains(reversed))
            .ToList();
        var moved = observations.Concat(reversals).Select(RawDocuments.Id).ToHashSet();
        var remaining = documents.BudgetJournal.Where(entry => !moved.Contains(RawDocuments.Id(entry))).ToList();

        return new MoveSet(documents.BudgetAccounts, observations, reversals, remaining);
    }

    private static string? TypeOf(BsonDocument entry) =>
        entry.TryGetValue(MigrationCollections.TypeElement, out var type) && type.IsString ? type.AsString : null;
}
