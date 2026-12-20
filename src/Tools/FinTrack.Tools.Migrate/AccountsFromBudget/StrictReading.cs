using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Settings;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;

namespace FinTrack.Tools.Migrate.AccountsFromBudget;

/// <summary>Budget's documents of one owner, read with Budget's mapping.</summary>
internal sealed record BudgetDocuments(OwnerSettings? Settings, IReadOnlyList<Bucket> Buckets, IReadOnlyList<JournalEntry> Journal);

/// <summary>Accounts documents of one owner, read with the Accounts mapping.</summary>
internal sealed record AccountsDocuments(IReadOnlyList<Account> Accounts, IReadOnlyList<AccountsJournalEntry> Journal);

/// <summary>
/// Reads raw documents with each context's own mapping, which is strict (ARCHITECTURE 2.2): a missing required element, an unknown
/// element, an unknown type name or a value outside the format throws. Both mappings live in this process: a <c>type</c> value is resolved
/// among the types of the nominal root, so a <c>Reversal</c> read as Budget's <see cref="JournalEntry"/> is Budget's type and read as an
/// <see cref="AccountsJournalEntry"/> is the Accounts type.
/// </summary>
internal static class StrictReading
{
    public static BudgetDocuments Budget(IEnumerable<BsonDocument> settings, IEnumerable<BsonDocument> buckets, IEnumerable<BsonDocument> journal) => new(
        settings.Select(document => BsonSerializer.Deserialize<OwnerSettings>(document)).SingleOrDefault(),
        [.. buckets.Select(document => BsonSerializer.Deserialize<Bucket>(document))],
        [.. journal.Select(document => BsonSerializer.Deserialize<JournalEntry>(document))]);

    public static AccountsDocuments Accounts(IEnumerable<BsonDocument> accounts, IEnumerable<BsonDocument> journal) => new(
        [.. accounts.Select(document => BsonSerializer.Deserialize<Account>(document))],
        [.. journal.Select(document => BsonSerializer.Deserialize<AccountsJournalEntry>(document))]);
}
