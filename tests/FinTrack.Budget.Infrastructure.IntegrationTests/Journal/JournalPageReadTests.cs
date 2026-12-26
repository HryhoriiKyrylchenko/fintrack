using FinTrack.Budget.Application;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Tests.Common;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;

namespace FinTrack.Budget.Infrastructure.IntegrationTests.Journal;

/// <summary>
/// The store's reads for a page of the journal (plan 2 step 30, C19) on MongoDB, case by case; <see cref="JournalPagePropertyTests"/>
/// covers the combinations.
/// </summary>
public sealed class JournalPageReadTests(BudgetFixture fixture)
{
    private readonly JournalScenario scenario = new(fixture, BudgetFixture.NewOwner());

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    // A new entry type must not be missing from the bucket filter unnoticed: it fails here until OneOfEachType makes one, and then unless
    // JournalPageQuery has its condition (building the filter throws without one, on any journal).
    [Fact]
    public async Task TheBucketFilter_KnowsEveryEntryType()
    {
        var entries = scenario.OneOfEachType(scenario.Cushion, scenario.Holiday);
        var reversals = entries.Select(entry => scenario.Reverse(entry)).ToList();
        scenario.Deposit(scenario.Holiday, daysAgo: 1);
        await scenario.StoreAsync(Cancellation);

        entries.Concat<JournalEntry>(reversals).Select(entry => entry.GetType()).Distinct().ShouldBe(BudgetMongoMapping.JournalEntryTypes.Keys, ignoreOrder: true);
        (await IdsAsync(new JournalFilter(BucketId: scenario.Cushion.Value))).ShouldBe(NewestFirst([.. entries, .. reversals]));
    }

    [Fact]
    public async Task TheBucketFilter_FindsTheOtherSideOfATransferAndABorrow_AndNothingElse()
    {
        var entries = scenario.OneOfEachType(scenario.Cushion, scenario.Holiday);
        await scenario.StoreAsync(Cancellation);

        (await IdsAsync(new JournalFilter(BucketId: scenario.Holiday.Value))).ShouldBe(NewestFirst([.. entries.Where(entry => entry is Transfer or Borrow)]));
    }

    [Fact]
    public async Task EveryTypeFilter_FindsItsEntryAndTheReversalOfIt()
    {
        var entries = scenario.OneOfEachType(scenario.Cushion, scenario.Holiday);
        var reversalOf = entries.ToDictionary(entry => entry.Id, entry => scenario.Reverse(entry));
        await scenario.StoreAsync(Cancellation);

        foreach (var entry in entries)
        {
            (await IdsAsync(new JournalFilter(Types: new HashSet<Type> { entry.GetType() }))).ShouldBe([reversalOf[entry.Id].Id, entry.Id], entry.GetType().Name);
        }

        (await IdsAsync(new JournalFilter(Types: new HashSet<Type> { typeof(Reversal) }))).ShouldBe(NewestFirst([.. reversalOf.Values]));
        (await IdsAsync(new JournalFilter(Types: new HashSet<Type>()))).ShouldBeEmpty();
    }

    // A stage 2a observation that the C23 migration has not moved, or an entry of a newer version of the app.
    [Fact]
    public async Task AStoredTypeThatBudgetDoesNotKnow_FailsTheRead_AlsoThroughTheBucketFilter()
    {
        var deposit = scenario.Deposit(scenario.Cushion, daysAgo: 1);
        await scenario.StoreAsync(Cancellation);
        var unknown = deposit.ToBsonDocument<JournalEntry>();
        unknown["_id"] = new BsonBinaryData(Guid.CreateVersion7(), GuidRepresentation.Standard);
        unknown["type"] = "BalanceObserved";
        unknown.Remove("bucketId");
        await fixture.Raw(BudgetCollections.Journal).InsertOneAsync(unknown, cancellationToken: Cancellation);

        (await Should.ThrowAsync<BsonSerializationException>(() => PageAsync(new JournalFilter()))).Message.ShouldContain("BalanceObserved");
        (await Should.ThrowAsync<BsonSerializationException>(() => PageAsync(new JournalFilter(BucketId: scenario.Cushion.Value)))).Message.ShouldContain("BalanceObserved");
    }

    // The whole order decides at a page border: the date, then the instant, then the ID's bytes.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public async Task EntriesOfOneDayAndOneInstant_AreReadOnce_AcrossPageBorders(int limit)
    {
        var instant = FakeClock.DefaultStart;
        for (var count = 0; count < 4; count++)
        {
            scenario.Deposit(scenario.Cushion, daysAgo: 3, instant);
            scenario.Deposit(scenario.Cushion, daysAgo: 3, instant.AddMilliseconds(1));
            scenario.Deposit(scenario.Cushion, daysAgo: 4, instant);
        }

        await scenario.StoreAsync(Cancellation);

        (await WalkAsync(new JournalFilter(), limit)).ShouldBe(NewestFirst(scenario.Entries));
    }

    [Fact]
    public async Task EntriesAddedBetweenPages_AppearWhereTheirDatePutsThem_AndNothingIsRepeatedOrSkipped()
    {
        var newest = scenario.Deposit(scenario.Cushion, daysAgo: 1);
        var border = scenario.Deposit(scenario.Cushion, daysAgo: 5);
        var sameDay = scenario.Deposit(scenario.Cushion, daysAgo: 5, border.RecordedAt.AddSeconds(-10));
        var oldest = scenario.Deposit(scenario.Cushion, daysAgo: 9);
        await scenario.StoreAsync(Cancellation);
        var first = await PageAsync(new JournalFilter(), limit: 2);

        // Newer than the page read, on the border's day but recorded later, backdated between what is left, and a reversal of the oldest.
        scenario.Deposit(scenario.Cushion, daysAgo: 0);
        scenario.Deposit(scenario.Cushion, daysAgo: 5);
        var backdated = scenario.Deposit(scenario.Cushion, daysAgo: 7);
        scenario.Reverse(oldest);
        await scenario.StoreAsync(Cancellation);
        var second = await PageAsync(new JournalFilter(), ReplayPosition.Of(first[^1]), limit: 10);

        first.Select(entry => entry.Id).ShouldBe([newest.Id, border.Id]);
        second.Select(entry => entry.Id).ShouldBe([sameDay.Id, backdated.Id, oldest.Id]);
    }

    [Fact]
    public async Task AReversal_IsInThePeriodByItsOwnDate_AndFollowsAnEntryOutsideIt()
    {
        var old = scenario.Deposit(scenario.Cushion, daysAgo: 100);
        var plan = scenario.Plan(scenario.Cushion, daysAgo: 99);
        var undoDeposit = scenario.Reverse(old, daysAgo: 2);
        var undoPlan = scenario.Reverse(plan, daysAgo: 1);
        await scenario.StoreAsync(Cancellation);
        var from = JournalScenario.Today.AddDays(-10);

        (await IdsAsync(new JournalFilter(BucketId: scenario.Cushion.Value, From: from))).ShouldBe([undoPlan.Id, undoDeposit.Id]);
        (await IdsAsync(new JournalFilter(PlanId: plan.Id, From: from))).ShouldBe([undoPlan.Id]);
        (await IdsAsync(new JournalFilter(Types: new HashSet<Type> { typeof(Deposit) }, From: from))).ShouldBe([undoDeposit.Id]);
        (await IdsAsync(new JournalFilter(BucketId: scenario.Cushion.Value, To: from))).ShouldBe([plan.Id, old.Id]);
    }

    [Fact]
    public async Task ACursor_AndAPeriod_BothBoundThePage()
    {
        var entries = Enumerable.Range(1, 9).Select(day => scenario.Deposit(scenario.Cushion, daysAgo: day)).ToList();
        await scenario.StoreAsync(Cancellation);
        var period = new JournalFilter(From: JournalScenario.Today.AddDays(-7), To: JournalScenario.Today.AddDays(-4));

        // A cursor inside the period, after its end and before its start (a client may change the filter and keep the cursor).
        (await PageAsync(period, ReplayPosition.Of(entries[4]))).Select(entry => entry.Id).ShouldBe([entries[5].Id, entries[6].Id]);
        (await PageAsync(period, ReplayPosition.Of(entries[0]))).Select(entry => entry.Id).ShouldBe([.. entries[3..7].Select(entry => entry.Id)]);
        (await PageAsync(period, ReplayPosition.Of(entries[8]))).ShouldBeEmpty();
    }

    [Fact]
    public async Task EntriesByIdAndReversals_AreFoundWhateverTheirDate_AndMissingOnesAreLeftOut()
    {
        var kept = scenario.Deposit(scenario.Cushion, daysAgo: 1);
        var mistake = scenario.Deposit(scenario.Cushion, daysAgo: 200);
        var undo = scenario.Reverse(mistake);
        await scenario.StoreAsync(Cancellation);
        await using var scope = fixture.ScopeFor(scenario.Owner);
        var store = scope.ServiceProvider.GetRequiredService<IBudgetStore>();

        (await store.GetEntriesAsync([mistake.Id, undo.Id, Guid.CreateVersion7()], Cancellation)).Select(entry => entry.Id).ShouldBe([mistake.Id, undo.Id], ignoreOrder: true);
        (await store.GetReversalsOfAsync([kept.Id, mistake.Id, undo.Id], Cancellation)).ShouldHaveSingleItem().Id.ShouldBe(undo.Id);
    }

    // Invariant 12 for every read of the page. The other owner's entries name the first owner's bucket, loan, plan and entries, which the
    // app never writes: if one read left the owner out, these would lead it to them.
    [Fact]
    public async Task NoRead_CrossesOwners()
    {
        var mine = scenario.OneOfEachType(scenario.Cushion, scenario.Holiday);
        var undone = scenario.Deposit(scenario.Cushion, daysAgo: 3);
        await scenario.StoreAsync(Cancellation);
        var borrow = mine.OfType<Borrow>().Single();
        var plan = mine.OfType<PlanCreated>().Single();

        var other = new JournalScenario(fixture, BudgetFixture.NewOwner());
        other.OneOfEachType(scenario.Cushion, scenario.Holiday);
        other.Deposit(scenario.Cushion, daysAgo: 2, plan: plan.PlanId);
        var foreignReversal = other.Reverse(undone);
        await other.StoreAsync(Cancellation);

        JournalFilter[] filters =
        [
            new(),
            new(BucketId: scenario.Cushion.Value),
            new(LoanId: borrow.Id),
            new(PlanId: plan.Id),
            new(Types: new HashSet<Type> { typeof(Deposit) }),
            new(Types: new HashSet<Type> { typeof(Reversal) }),
        ];
        foreach (var filter in filters)
        {
            (await PageAsync(filter)).ShouldAllBe(entry => entry.OwnerId == scenario.Owner);
            (await PageAsync(filter, owner: other.Owner)).ShouldAllBe(entry => entry.OwnerId == other.Owner);
        }

        // The other owner's reversal follows no entry: the one it names is not that owner's.
        (await PageAsync(new JournalFilter(BucketId: scenario.Cushion.Value), owner: other.Owner)).ShouldNotContain(entry => entry.Id == foreignReversal.Id);
        (await PageAsync(new JournalFilter(LoanId: borrow.Id), owner: other.Owner)).ShouldBeEmpty();

        await using var myScope = fixture.ScopeFor(scenario.Owner);
        await using var otherScope = fixture.ScopeFor(other.Owner);
        (await myScope.ServiceProvider.GetRequiredService<IBudgetStore>().GetReversalsOfAsync([undone.Id], Cancellation)).ShouldBeEmpty();
        (await otherScope.ServiceProvider.GetRequiredService<IBudgetStore>().GetEntriesAsync([undone.Id, borrow.Id, plan.Id], Cancellation)).ShouldBeEmpty();
    }

    private async Task<IReadOnlyList<JournalEntry>> PageAsync(JournalFilter filter, ReplayPosition? after = null, int limit = 100, OwnerId? owner = null)
    {
        await using var scope = fixture.ScopeFor(owner ?? scenario.Owner);
        return await scope.ServiceProvider.GetRequiredService<IBudgetStore>().GetJournalPageAsync(filter, after, limit, Cancellation);
    }

    private async Task<IReadOnlyList<Guid>> IdsAsync(JournalFilter filter) => [.. (await PageAsync(filter)).Select(entry => entry.Id)];

    private async Task<IReadOnlyList<Guid>> WalkAsync(JournalFilter filter, int limit)
    {
        var ids = new List<Guid>();
        ReplayPosition? after = null;
        while (true)
        {
            var page = await PageAsync(filter, after, limit);
            page.Count.ShouldBeLessThanOrEqualTo(limit);
            if (page.Count == 0)
            {
                return ids;
            }

            ids.AddRange(page.Select(entry => entry.Id));

            // An entry read twice fails here; without this check a cursor that does not move on would never end the loop.
            ids.ShouldBeUnique();
            after = ReplayPosition.Of(page[^1]);
        }
    }

    private static IReadOnlyList<Guid> NewestFirst(IEnumerable<JournalEntry> entries) => [.. ReplayOrder.Sort(entries).Reverse().Select(entry => entry.Id)];
}
