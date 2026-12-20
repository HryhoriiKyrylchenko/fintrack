using FinTrack.Accounts.Application;
using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Accounts.Infrastructure;
using FinTrack.Budget.Application;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Settings;
using FinTrack.Budget.Infrastructure;
using FinTrack.Shared.Infrastructure.Ledger;

namespace FinTrack.Tools.Migrate.AccountsFromBudget;

/// <summary>The collections and stored names the migration reads and writes (plan 2 C22, C23).</summary>
internal static class MigrationCollections
{
    /// <summary>Stage 2a's accounts in Budget. Budget no longer names this collection (step 17), so the tool does.</summary>
    public const string BudgetAccounts = "budget_accounts";

    /// <summary>The stored type name of an observation (ARCHITECTURE 4.2), in both journals.</summary>
    public const string ObservationType = "BalanceObserved";

    /// <summary>The stored type name of a reversal, in both journals.</summary>
    public const string ReversalType = "Reversal";

    public const string TypeElement = "type";
    public const string IdElement = "_id";
    public const string OwnerElement = "ownerId";
    public const string GroupElement = "groupId";
    public const string AccountElement = "accountId";
    public const string ReversedEntryElement = "reversedEntryId";
    public const string VersionElement = "version";
    public const string UpdatedAtElement = "updatedAt";

    public static readonly string BudgetHeads = LedgerCollections.HeadsCollection(BudgetLedger.Name);

    public static readonly string AccountsHeads = LedgerCollections.HeadsCollection(AccountsLedger.Name);

    /// <summary>
    /// Both ledgers' document collections, as <c>AddBudget</c> and <c>AddAccounts</c> register them: the ledger's index initializer creates
    /// the collections and the ledger indexes before the first transaction, and <c>MongoLedger</c> reads each head with its own mapping in
    /// the proof.
    /// </summary>
    public static LedgerCollections Ledgers() => new([
        new LedgerDocuments(BudgetLedger.Name)
            .Mutable<OwnerSettings>(BudgetCollections.Settings)
            .Mutable<Bucket>(BudgetCollections.Buckets)
            .AppendOnly<JournalEntry>(BudgetCollections.Journal),
        new LedgerDocuments(AccountsLedger.Name)
            .Mutable<Account>(AccountsCollections.Accounts)
            .AppendOnly<AccountsJournalEntry>(AccountsCollections.Journal),
    ]);
}
