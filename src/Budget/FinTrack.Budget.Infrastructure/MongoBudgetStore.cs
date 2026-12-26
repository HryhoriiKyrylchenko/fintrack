using FinTrack.Budget.Application;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Settings;
using FinTrack.Shared.Infrastructure.Mongo;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Persistence;
using FinTrack.Shared.Kernel.Time;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FinTrack.Budget.Infrastructure;

/// <summary>Reads Budget's documents through the owner-scoped collections, so every read is limited to the current owner.</summary>
internal sealed class MongoBudgetStore(IMongoDatabase database, IOwnerContext owner, IClock clock) : IBudgetStore
{
    // The replay order (ARCHITECTURE 4.2) as stored: "occurredOn" is yyyy-MM-dd text, which sorts by date;
    // "_id" is a standard UUID, compared by its bytes like ReplayOrder.CompareIds. The index "replay_order" serves it.
    private static readonly SortDefinition<JournalEntry> ReplaySort =
        new BsonDocumentSortDefinition<JournalEntry>(new BsonDocument { { "occurredOn", 1 }, { "recordedAt", 1 }, { "_id", 1 } });

    public async Task<OwnerSettings?> GetSettingsAsync(CancellationToken cancellationToken)
    {
        var settings = new MutableCollection<OwnerSettings>(database, BudgetCollections.Settings, owner, clock);
        var found = await settings.FindAsync(FilterDefinition<OwnerSettings>.Empty, cancellationToken: cancellationToken).ConfigureAwait(false);

        // The unique index allows at most one per owner.
        return found.SingleOrDefault();
    }

    public async Task<IReadOnlyList<Bucket>> GetBucketsAsync(CancellationToken cancellationToken)
    {
        var buckets = new MutableCollection<Bucket>(database, BudgetCollections.Buckets, owner, clock);
        return await buckets.FindAsync(FilterDefinition<Bucket>.Empty, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<JournalEntry>> GetJournalAsync(CancellationToken cancellationToken) =>
        Journal().FindAsync(FilterDefinition<JournalEntry>.Empty, ReplaySort, cancellationToken: cancellationToken);

    // Conditions that depend on other entries (a bucket's plans, what a reversal cancels) are read first, as IDs only; the page itself is
    // then one range read on "replay_order". At most four waits in a row: the loans, the plans and the reversed entries together, then the
    // plans' pauses, then which reversed entries match, then the page. The caller checks the ledger version around all of them, so no read
    // may outlive this method: reads that run at the same time are awaited with Task.WhenAll, also when one fails. They use no session,
    // which could not run them at the same time. The loans, the plans and the pauses have no index of their own: the server scans the
    // owner's entries for each and returns only the IDs (plan 2 step 30 has the timing).
    public async Task<IReadOnlyList<JournalEntry>> GetJournalPageAsync(JournalFilter filter, ReplayPosition? after, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        if (filter.Types is { Count: 0 })
        {
            return [];
        }

        var journal = Journal();
        var matching = await MatchingAsync(journal, filter, cancellationToken).ConfigureAwait(false);
        var page = JournalPageQuery.All(JournalPageQuery.Range(filter.From, filter.To, after), matching);
        return await journal.FindAsync(
            new BsonDocumentFilterDefinition<JournalEntry>(page),
            new BsonDocumentSortDefinition<JournalEntry>(JournalPageQuery.NewestFirst),
            limit: limit,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<JournalEntry>> GetEntriesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        Journal().FindAsync(new BsonDocumentFilterDefinition<JournalEntry>(JournalPageQuery.WithIds(ids)), cancellationToken: cancellationToken);

    public async Task<IReadOnlyList<Reversal>> GetReversalsOfAsync(IReadOnlyCollection<Guid> entryIds, CancellationToken cancellationToken)
    {
        var filter = new BsonDocumentFilterDefinition<JournalEntry>(JournalPageQuery.ReversalsOf(entryIds));
        var found = await Journal().FindAsync(filter, cancellationToken: cancellationToken).ConfigureAwait(false);
        return [.. found.Cast<Reversal>()];
    }

    private AppendOnlyCollection<JournalEntry> Journal() => new(database, BudgetCollections.Journal, owner);

    // Everything in the filter but the dates, which are a reversal's own; the rest it takes from the entry it cancels.
    private static async Task<BsonDocument> MatchingAsync(AppendOnlyCollection<JournalEntry> journal, JournalFilter filter, CancellationToken cancellationToken)
    {
        // With Reversal among the types every reversal passes the type filter, whatever it cancels.
        var everyReversalsType = filter.Types is null || filter.Types.Contains(typeof(Reversal));
        var ofTypes = filter.Types is null ? null : JournalPageQuery.OfTypes(filter.Types);

        // Without a bucket, a loan or a plan, and with every reversal passing the type filter, no other entry decides.
        var namesSubject = filter.BucketId is not null || filter.LoanId is not null || filter.PlanId is not null;
        if (!namesSubject && everyReversalsType)
        {
            return ofTypes ?? JournalPageQuery.Everything();
        }

        var reversedRead = FindIdsAsync(journal, JournalPageQuery.Reversals(), JournalPageQuery.ReversedEntryId, cancellationToken);
        var subjectsRead = SubjectConditionsAsync(journal, filter, cancellationToken);
        await Task.WhenAll(reversedRead, subjectsRead).ConfigureAwait(false);
        var reversed = await reversedRead.ConfigureAwait(false);
        var subjects = await subjectsRead.ConfigureAwait(false);

        // Entries that match by themselves. No reversal is among them: it has none of the elements that name a bucket, a loan or a plan.
        var entries = JournalPageQuery.All(ofTypes is null ? subjects : [.. subjects, ofTypes]);

        if (reversed.Count == 0)
        {
            return entries;
        }

        var passing = JournalPageQuery.All(
            JournalPageQuery.WithIds(reversed),
            everyReversalsType ? JournalPageQuery.All(subjects) : entries);
        var followed = await FindIdsAsync(journal, passing, JournalPageQuery.Id, cancellationToken).ConfigureAwait(false);
        return followed.Count == 0 ? entries : JournalPageQuery.Any(entries, JournalPageQuery.ReversalsOf(followed));
    }

    // One condition for each of the bucket, the loan and the plan that the filter names, in this order; their reads run at the same time.
    private static async Task<IReadOnlyList<BsonDocument>> SubjectConditionsAsync(AppendOnlyCollection<JournalEntry> journal, JournalFilter filter, CancellationToken cancellationToken)
    {
        var reads = new List<Task<BsonDocument>>();
        if (filter.BucketId is { } bucketId)
        {
            reads.Add(BucketConditionAsync(journal, bucketId, cancellationToken));
        }

        if (filter.LoanId is { } loanId)
        {
            // Needs no read.
            reads.Add(Task.FromResult(JournalPageQuery.BelongsToLoan(loanId)));
        }

        if (filter.PlanId is { } planId)
        {
            reads.Add(PlanConditionAsync(journal, planId, cancellationToken));
        }

        return await Task.WhenAll(reads).ConfigureAwait(false);
    }

    private static async Task<BsonDocument> BucketConditionAsync(AppendOnlyCollection<JournalEntry> journal, Guid bucketId, CancellationToken cancellationToken)
    {
        var loansRead = FindIdsAsync(journal, JournalPageQuery.LoansLentBy(bucketId), JournalPageQuery.Id, cancellationToken);
        var plansRead = FindIdsAsync(journal, JournalPageQuery.PlansOf(bucketId), JournalPageQuery.Id, cancellationToken);
        await Task.WhenAll(loansRead, plansRead).ConfigureAwait(false);
        var loans = await loansRead.ConfigureAwait(false);
        var plans = await plansRead.ConfigureAwait(false);

        var pauses = plans.Count == 0 ? [] : await FindIdsAsync(journal, JournalPageQuery.PausesOf(plans), JournalPageQuery.Id, cancellationToken).ConfigureAwait(false);
        return JournalPageQuery.TouchesBucket(bucketId, loans, plans, pauses);
    }

    private static async Task<BsonDocument> PlanConditionAsync(AppendOnlyCollection<JournalEntry> journal, Guid planId, CancellationToken cancellationToken)
    {
        var pauses = await FindIdsAsync(journal, JournalPageQuery.PausesOf([planId]), JournalPageQuery.Id, cancellationToken).ConfigureAwait(false);
        return JournalPageQuery.BelongsToPlan(planId, pauses);
    }

    // The collection's method is async, so a failed read is reported by its task and never thrown past another read that is running.
    private static Task<IReadOnlyList<Guid>> FindIdsAsync(AppendOnlyCollection<JournalEntry> journal, BsonDocument filter, string elementName, CancellationToken cancellationToken) =>
        journal.FindIdsAsync(new BsonDocumentFilterDefinition<JournalEntry>(filter), elementName, cancellationToken: cancellationToken);
}
