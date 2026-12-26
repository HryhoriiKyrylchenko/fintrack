using System.Collections.Concurrent;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Shared.Infrastructure.Owners;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Tests.Common;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Events;

namespace FinTrack.Budget.Infrastructure.IntegrationTests.Journal;

/// <summary>
/// The server's plans for the reads of a journal page (plan 2 step 30, C19). The store runs on a client that records its commands, and each
/// recorded <c>find</c> is sent back as <c>explain</c>, so the plans are those of the queries the store really sends.
/// </summary>
public sealed class JournalPagePlanTests(BudgetFixture fixture)
{
    private const int EntriesPerDay = 4;
    private const int Days = 100;

    private readonly JournalScenario scenario = new(fixture, BudgetFixture.NewOwner());

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EveryPage_IsReadFromTheReplayOrderIndex_WithoutASortInMemory()
    {
        var mine = await StoreJournalAsync();
        var middle = ReplayPosition.Of(scenario.Entries.First(entry => entry.OccurredOn == JournalScenario.Today.AddDays(-50)));
        var from = JournalScenario.Today.AddDays(-80);
        var to = JournalScenario.Today.AddDays(-20);
        var loan = mine.OfType<Borrow>().Single().Id;
        var plan = mine.OfType<PlanCreated>().Single().Id;
        var types = new HashSet<Type> { typeof(Deposit), typeof(PlanPaused) };
        JournalFilter[] filters =
        [
            new(),
            new(From: from, To: to),
            new(BucketId: scenario.Cushion.Value),
            new(BucketId: scenario.Holiday.Value, From: from, To: to),
            new(LoanId: loan),
            new(PlanId: plan),
            new(Types: types),
            new(Types: new HashSet<Type> { typeof(Reversal) }),
            new(scenario.Cushion.Value, loan, plan, from, to, types),
        ];

        foreach (var filter in filters)
        {
            foreach (ReplayPosition? after in new ReplayPosition?[] { null, middle })
            {
                var finds = await FindsOfAsync(store => store.GetJournalPageAsync(filter, after, 25, Cancellation));
                var winning = Plan(await ExplainAsync(finds[^1]));

                finds[^1].Contains("limit").ShouldBeTrue();
                winning.Stages.ShouldNotContain("SORT", $"{filter} after {after}: {winning}");
                winning.Stages.ShouldNotContain("COLLSCAN", $"{filter} after {after}: {winning}");
                winning.Indexes.ShouldBe(["replay_order"], $"{filter} after {after}: {winning}");
            }
        }
    }

    // The bounds of the index, and not only its order: a page far down the journal does not read what lies above it.
    [Fact]
    public async Task APageAfterACursor_StartsAtTheCursor()
    {
        await StoreJournalAsync();
        var deep = ReplayPosition.Of(ReplayOrder.Sort(scenario.Entries)[60]);

        var explained = await ExplainAsync((await FindsOfAsync(store => store.GetJournalPageAsync(new JournalFilter(), deep, 10, Cancellation)))[^1]);

        // The page and at most the rest of the cursor's day, of some 400 entries.
        explained["executionStats"]["nReturned"].ToInt32().ShouldBe(10);
        explained["executionStats"]["totalKeysExamined"].ToInt32().ShouldBeLessThanOrEqualTo(10 + (2 * EntriesPerDay) + 4);
    }

    // The same with a filter, whose own conditions could make the server use the cursor's comparison only to discard entries.
    [Fact]
    public async Task AFilteredPageAfterACursor_DoesNotReadWhatLiesAboveIt()
    {
        const int Below = 60;
        var mine = await StoreJournalAsync();
        var deep = ReplayPosition.Of(ReplayOrder.Sort(scenario.Entries)[Below]);
        JournalFilter[] filters =
        [
            new(BucketId: scenario.Cushion.Value),
            new(LoanId: mine.OfType<Borrow>().Single().Id),
            new(PlanId: mine.OfType<PlanCreated>().Single().Id),
            new(Types: new HashSet<Type> { typeof(Deposit) }),
        ];

        foreach (var filter in filters)
        {
            var explained = await ExplainAsync((await FindsOfAsync(store => store.GetJournalPageAsync(filter, deep, 10, Cancellation)))[^1]);

            // At most everything below the cursor and the rest of its day, of some 400 entries.
            explained["executionStats"]["totalKeysExamined"].ToInt32().ShouldBeInRange(1, Below + (2 * EntriesPerDay) + 4, $"{filter}: {Plan(explained)}");
        }
    }

    [Fact]
    public async Task ThePagesReversals_AreReadFromTheReversalIndex()
    {
        await StoreJournalAsync();
        var page = scenario.Entries.Take(50).Select(entry => entry.Id).ToList();

        var explained = await ExplainAsync((await FindsOfAsync(store => store.GetReversalsOfAsync(page, Cancellation))).ShouldHaveSingleItem());

        Plan(explained).Indexes.ShouldBe(["reversed_entry"]);
        explained["executionStats"]["totalDocsExamined"].ToInt32().ShouldBe(explained["executionStats"]["nReturned"].ToInt32());
    }

    // What the reversals cancel is looked up from the reversals alone, and then by ID.
    [Fact]
    public async Task TheReversalsOfAFilteredPage_AreFoundWithoutReadingTheJournal()
    {
        await StoreJournalAsync();

        var finds = await FindsOfAsync(store => store.GetJournalPageAsync(new JournalFilter(Types: new HashSet<Type> { typeof(Deposit) }), null, 25, Cancellation));

        finds.Count.ShouldBe(3);
        Plan(await ExplainAsync(finds[0])).Indexes.ShouldBe(["reversed_entry"]);
        Plan(await ExplainAsync(finds[1])).Indexes.ShouldBe(["_id_"]);
    }

    // A hundred days with entries in two buckets, one of every type, and a reversal every tenth day.
    private async Task<IReadOnlyList<JournalEntry>> StoreJournalAsync()
    {
        for (var day = Days; day > 0; day--)
        {
            for (var count = 0; count < EntriesPerDay; count++)
            {
                var deposit = scenario.Deposit(count % 2 == 0 ? scenario.Cushion : scenario.Holiday, day);
                if (count == 0 && day % 10 == 0)
                {
                    scenario.Reverse(deposit, day - 1);
                }
            }
        }

        var mine = scenario.OneOfEachType(scenario.Cushion, scenario.Holiday);
        await scenario.StoreAsync(Cancellation);
        return mine;
    }

    // The find commands the store sends while it answers, in order.
    private async Task<IReadOnlyList<BsonDocument>> FindsOfAsync<TAnswer>(Func<MongoBudgetStore, Task<TAnswer>> read)
    {
        var finds = new ConcurrentQueue<BsonDocument>();
        var settings = fixture.Services.GetRequiredService<IMongoClient>().Settings.Clone();
        settings.ClusterConfigurator = cluster => cluster.Subscribe<CommandStartedEvent>(started =>
        {
            if (started.CommandName == "find")
            {
                finds.Enqueue(started.Command.DeepClone().AsBsonDocument);
            }
        });
        using var client = new MongoClient(settings);
        var owner = new ScopedOwnerContext();
        owner.Set(scenario.Owner);

        await read(new MongoBudgetStore(client.GetDatabase(fixture.DatabaseName), owner, new FakeClock()));
        return [.. finds];
    }

    private async Task<BsonDocument> ExplainAsync(BsonDocument find)
    {
        // The command as sent, without what belongs to its session.
        string[] own = ["find", "filter", "sort", "projection", "limit"];
        var command = new BsonDocument(find.Where(element => own.Contains(element.Name)));
        return await fixture.Database.RunCommandAsync<BsonDocument>(new BsonDocument { { "explain", command }, { "verbosity", "executionStats" } }, cancellationToken: Cancellation);
    }

    private static WinningPlan Plan(BsonDocument explained)
    {
        var stages = new List<string>();
        var indexes = new SortedSet<string>(StringComparer.Ordinal);
        Collect(explained["queryPlanner"]["winningPlan"]);
        return new WinningPlan(stages, [.. indexes]);

        void Collect(BsonValue value)
        {
            switch (value)
            {
                case BsonDocument document:
                    if (document.TryGetValue("stage", out var stage))
                    {
                        stages.Add(stage.AsString);
                    }

                    if (document.TryGetValue("indexName", out var index))
                    {
                        indexes.Add(index.AsString);
                    }

                    foreach (var element in document)
                    {
                        Collect(element.Value);
                    }

                    break;
                case BsonArray array:
                    foreach (var item in array)
                    {
                        Collect(item);
                    }

                    break;
            }
        }
    }

    private sealed record WinningPlan(IReadOnlyList<string> Stages, IReadOnlyList<string> Indexes)
    {
        public override string ToString() => $"{string.Join(" < ", Stages)} on {string.Join(", ", Indexes)}";
    }
}
