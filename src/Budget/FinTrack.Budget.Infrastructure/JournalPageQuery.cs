using System.Globalization;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Shared.Kernel.Journal;
using MongoDB.Bson;

namespace FinTrack.Budget.Infrastructure;

/// <summary>
/// The conditions of the journal page's query (plan 2 C19), written on the stored elements and values of <see cref="BudgetMongoMapping"/>.
/// They hold only the filter; the owner is added by the collection, as for every read.
/// </summary>
internal static class JournalPageQuery
{
    /// <summary>The element with the entry's ID.</summary>
    public const string Id = "_id";

    /// <summary>The element of a reversal with the ID of the entry it cancels; no other type has it.</summary>
    public const string ReversedEntryId = "reversedEntryId";

    private const string OccurredOn = "occurredOn";
    private const string RecordedAt = "recordedAt";
    private const string BucketId = "bucketId";
    private const string FromBucketId = "fromBucketId";
    private const string ToBucketId = "toBucketId";
    private const string LenderBucketId = "lenderBucketId";
    private const string LoanId = "loanId";
    private const string PlanId = "planId";
    private const string PauseId = "pauseId";

    /// <summary>Newest first: the reverse of the replay order, which the index <c>replay_order</c> serves read backwards.</summary>
    public static BsonDocument NewestFirst { get; } = new() { { OccurredOn, -1 }, { RecordedAt, -1 }, { Id, -1 } };

    /// <summary>
    /// The part of the replay order that a page is read from: the period, and only positions before <paramref name="after"/>. The date
    /// bound that follows from the position is stated beside the comparison although the comparison implies it: the index read can then start
    /// at the cursor's day even if the server uses the comparison only to discard entries. It changes no result, and for the pages tested
    /// MongoDB 9.0 reads nothing above the cursor without it either.
    /// </summary>
    public static BsonDocument Range(DateOnly? from, DateOnly? to, ReplayPosition? after)
    {
        var last = after is { } cursor && (to is null || cursor.OccurredOn < to) ? cursor.OccurredOn : to;
        var dates = new BsonDocument();
        if (from is { } first)
        {
            dates.Add("$gte", Date(first));
        }

        if (last is { } end)
        {
            dates.Add("$lte", Date(end));
        }

        var range = dates.ElementCount == 0 ? Everything() : new BsonDocument(OccurredOn, dates);
        if (after is not { } position)
        {
            return range;
        }

        // Before the position in the order (date, recorded time, ID).
        var day = Date(position.OccurredOn);
        var instant = new BsonDateTime(position.RecordedAt.ToUnixTimeMilliseconds());
        range.Add("$or", new BsonArray
        {
            new BsonDocument(OccurredOn, new BsonDocument("$lt", day)),
            new BsonDocument { { OccurredOn, day }, { RecordedAt, new BsonDocument("$lt", instant) } },
            new BsonDocument { { OccurredOn, day }, { RecordedAt, instant }, { Id, new BsonDocument("$lt", Uuid(position.Id)) } },
        });
        return range;
    }

    /// <summary>The borrows whose lender is the bucket.</summary>
    public static BsonDocument LoansLentBy(Guid bucketId) =>
        new() { { BudgetMongoMapping.TypeElement, NameOf(typeof(Borrow)) }, { LenderBucketId, Uuid(bucketId) } };

    /// <summary>The creations of the bucket's plans.</summary>
    public static BsonDocument PlansOf(Guid bucketId) =>
        new() { { BudgetMongoMapping.TypeElement, NameOf(typeof(PlanCreated)) }, { BucketId, Uuid(bucketId) } };

    /// <summary>The creations of the plans' pauses.</summary>
    public static BsonDocument PausesOf(IEnumerable<Guid> planIds) =>
        new() { { BudgetMongoMapping.TypeElement, NameOf(typeof(PlanPaused)) }, { PlanId, In(planIds) } };

    /// <summary>
    /// The entries, other than reversals, that move money of the bucket, or define one of its plans or its limit, or the repayment plan of a
    /// loan it lent. An entry of a plan, a pause or a loan names only that, so the bucket's own are passed in.
    /// </summary>
    /// <remarks>
    /// One condition per entry type, so that a type cannot be left out unnoticed: a mapped type without a case here throws. A stored type
    /// that is not mapped at all matches every bucket, so that reading it fails, as it does wherever the journal is read.
    /// </remarks>
    /// <exception cref="InvalidOperationException">A mapped entry type has no condition (a bug).</exception>
    public static BsonDocument TouchesBucket(Guid bucketId, IReadOnlyCollection<Guid> loansLent, IReadOnlyCollection<Guid> plans, IReadOnlyCollection<Guid> pauses)
    {
        var bucket = Uuid(bucketId);
        var conditions = new BsonArray();
        foreach (var (type, name) in BudgetMongoMapping.JournalEntryTypes)
        {
            if (type != typeof(Reversal))
            {
                conditions.Add(All(new BsonDocument(BudgetMongoMapping.TypeElement, name), TouchesBucket(type, bucket, loansLent, plans, pauses)));
            }
        }

        conditions.Add(new BsonDocument(BudgetMongoMapping.TypeElement, new BsonDocument("$nin", new BsonArray(BudgetMongoMapping.JournalEntryTypes.Values))));
        return new BsonDocument("$or", conditions);
    }

    /// <summary>The loan's borrow, its repayments and its repayment-plan versions.</summary>
    public static BsonDocument BelongsToLoan(Guid loanId) => Any(
        new BsonDocument { { Id, Uuid(loanId) }, { BudgetMongoMapping.TypeElement, NameOf(typeof(Borrow)) } },
        new BsonDocument(LoanId, Uuid(loanId)));

    /// <summary>The plan's creation, everything that names the plan (its changes, pauses and waivers, linked deposits and transfers) and the changes of its pauses.</summary>
    public static BsonDocument BelongsToPlan(Guid planId, IReadOnlyCollection<Guid> pauses) => Any(
        new BsonDocument { { Id, Uuid(planId) }, { BudgetMongoMapping.TypeElement, NameOf(typeof(PlanCreated)) } },
        new BsonDocument(PlanId, Uuid(planId)),
        new BsonDocument(PauseId, In(pauses)));

    /// <summary>The entries whose own type is one of <paramref name="types"/>.</summary>
    public static BsonDocument OfTypes(IEnumerable<Type> types) =>
        new(BudgetMongoMapping.TypeElement, new BsonDocument("$in", new BsonArray(types.Select(NameOf))));

    /// <summary>The entries with one of <paramref name="ids"/>.</summary>
    public static BsonDocument WithIds(IEnumerable<Guid> ids) => new(Id, In(ids));

    /// <summary>Every reversal; in this form the index <c>reversed_entry</c>, which holds only reversals, can serve it.</summary>
    public static BsonDocument Reversals() => new(ReversedEntryId, new BsonDocument("$exists", true));

    /// <summary>The reversals of the entries with <paramref name="entryIds"/>.</summary>
    public static BsonDocument ReversalsOf(IEnumerable<Guid> entryIds) => new(ReversedEntryId, In(entryIds));

    /// <summary>No condition.</summary>
    public static BsonDocument Everything() => [];

    /// <summary>All of <paramref name="conditions"/>, possibly none.</summary>
    public static BsonDocument All(params IReadOnlyCollection<BsonDocument> conditions) =>
        conditions.Count == 0 ? Everything() : new BsonDocument("$and", new BsonArray(conditions));

    /// <summary>At least one of <paramref name="conditions"/>.</summary>
    public static BsonDocument Any(params IReadOnlyCollection<BsonDocument> conditions) => new("$or", new BsonArray(conditions));

    private static BsonDocument TouchesBucket(Type type, BsonValue bucket, IReadOnlyCollection<Guid> loansLent, IReadOnlyCollection<Guid> plans, IReadOnlyCollection<Guid> pauses)
    {
        if (type.IsSubclassOf(typeof(SingleBucketEntry)) || type == typeof(PlanCreated) || type == typeof(LimitChanged))
        {
            return new BsonDocument(BucketId, bucket);
        }

        if (type == typeof(Transfer))
        {
            return Any(new BsonDocument(FromBucketId, bucket), new BsonDocument(ToBucketId, bucket));
        }

        if (type == typeof(Borrow))
        {
            return Any(new BsonDocument(LenderBucketId, bucket), new BsonDocument(ToBucketId, bucket));
        }

        if (type == typeof(Repayment))
        {
            return Any(new BsonDocument(FromBucketId, bucket), new BsonDocument(LoanId, In(loansLent)));
        }

        if (type == typeof(RepaymentPlanChanged))
        {
            return new BsonDocument(LoanId, In(loansLent));
        }

        if (type == typeof(PlanAmountChanged) || type == typeof(PlanEndChanged) || type == typeof(PlanPaused) || type == typeof(ShortfallWaived))
        {
            return new BsonDocument(PlanId, In(plans));
        }

        if (type == typeof(PlanPauseChanged))
        {
            return new BsonDocument(PauseId, In(pauses));
        }

        throw new InvalidOperationException($"The journal's bucket filter has no condition for the entry type {type.Name}.");
    }

    private static BsonDocument In(IEnumerable<Guid> ids) => new("$in", new BsonArray(ids.Select(Uuid)));

    private static string NameOf(Type type) => BudgetMongoMapping.JournalEntryTypes[type];

    private static BsonString Date(DateOnly date) => new(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    private static BsonBinaryData Uuid(Guid value) => new(value, GuidRepresentation.Standard);
}
