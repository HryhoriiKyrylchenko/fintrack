using System.Text.Json;
using CsCheck;
using FinTrack.Budget.Application;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Tests.State;
using FinTrack.Shared.Kernel.Json;
using FinTrack.Tests.Common;
using FluentResults;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FinTrack.Budget.Infrastructure.IntegrationTests.Journal;

/// <summary>
/// The journal page read from MongoDB (plan 2 step 30, C19) equals the answer of the handler it replaced
/// (<see cref="PhaseOneJournalHandler"/>, everything in memory): for generated journals of every entry type with reversals, any
/// combination of the filters, any page size, and page by page through the cursor.
/// </summary>
public sealed class JournalPagePropertyTests(BudgetFixture fixture)
{
    // The numbers are interpreted against the journal: a pick below the count of its kind names one, any other leaves the filter out.
    private sealed record Ask(int Bucket, int Loan, int Plan, int FromBack, int ToBack, JournalEntryType[]? Types, int Limit);

    private static readonly Gen<Ask> Asks = Gen.Select(
        Gen.Int[0, 5], Gen.Int[0, 11], Gen.Int[0, 11], Gen.Int[0, 400], Gen.Int[0, 400],
        Gen.Frequency((1, Gen.Const((JournalEntryType[]?)null)), (2, Gen.Enum<JournalEntryType>().Array[1, 6].Select(types => (JournalEntryType[]?)types))),
        Gen.Frequency((3, Gen.Int[1, 8]), (1, Gen.Int[20, GetJournal.MaxLimit])),
        (bucket, loan, plan, fromBack, toBack, types, limit) => new Ask(bucket, loan, plan, fromBack, toBack, types, limit));

    // One thread: the histories share their owner, whose journal is emptied after each.
    [Fact]
    public async Task ThePagedAnswer_IsTheInMemoryAnswer_ForAnyJournalAndAnyFilter()
    {
        await fixture.Raw(BudgetCollections.Buckets).InsertManyAsync(MonthEndHistories.OwnerBuckets.Select(bucket => bucket.ToBsonDocument<Bucket>()), cancellationToken: Cancellation);

        await Gen.Select(MonthEndHistories.Histories, Asks.Array[4]).SampleAsync(
            async (operations, asks) =>
            {
                var journal = MonthEndHistories.Build(operations);
                try
                {
                    await StoreAsync(journal);
                    foreach (var ask in asks)
                    {
                        await CheckEveryPageAsync(Interpret(ask, journal));
                    }
                }
                finally
                {
                    await fixture.Raw(BudgetCollections.Journal).DeleteManyAsync(new BsonDocument("ownerId", Uuid(MonthEndHistories.Owner.Value)), CancellationToken.None);
                }
            },
            threads: 1);
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static GetJournal Interpret(Ask ask, List<JournalEntry> journal)
    {
        var loans = journal.OfType<Borrow>().ToList();
        var plans = journal.OfType<PlanCreated>().ToList();
        DateOnly? from = ask.FromBack <= 240 ? MonthEndHistories.Today.AddDays(-ask.FromBack) : null;
        DateOnly? to = ask.ToBack <= 240 ? MonthEndHistories.Today.AddDays(-ask.ToBack) : null;
        if (from > to)
        {
            (from, to) = (to, from);
        }

        return new GetJournal(
            ask.Bucket < MonthEndHistories.OwnerBuckets.Length ? MonthEndHistories.OwnerBuckets[ask.Bucket].Id : null,
            from,
            to,
            ask.Limit,
            Cursor: null,
            ask.Loan < loans.Count ? loans[ask.Loan].Id : null,
            ask.Plan < plans.Count ? plans[ask.Plan].Id : null,
            ask.Types);
    }

    private async Task CheckEveryPageAsync(GetJournal first)
    {
        await using var scope = fixture.ScopeFor(MonthEndHistories.Owner);
        var loader = scope.ServiceProvider.GetRequiredService<BudgetStateLoader>();
        var query = first;
        do
        {
            var expected = await new PhaseOneJournalHandler(loader).Handle(query, Cancellation);
            var actual = await new GetJournalHandler(loader).Handle(query, Cancellation);

            Text(actual).ShouldBe(Text(expected), $"{query} types {string.Join(',', query.Types ?? [])}");
            query = query with { Cursor = actual.Value.NextCursor };
        }
        while (query.Cursor is not null);
    }

    // The whole answer, every field of every entry, as the Api writes it.
    private static string Text(Result<JournalPageDto> result) =>
        result.IsSuccess ? JsonSerializer.Serialize(result.Value, FinTrackJson.Options) : string.Join(',', result.Errors.Select(error => error.Message));

    // Written straight into the collection, with nine dates and ten entries to an instant, so that ties in date and instant are common and
    // fall on page borders. The generator's own dates and instants hardly ever tie.
    private async Task StoreAsync(List<JournalEntry> journal)
    {
        if (journal.Count == 0)
        {
            return;
        }

        var documents = journal.Select((entry, index) =>
        {
            var document = entry.ToBsonDocument<JournalEntry>();
            var daysBack = MonthEndHistories.Today.DayNumber - entry.OccurredOn.DayNumber;
            document["occurredOn"] = MonthEndHistories.Today.AddDays(-(daysBack / 30 * 30)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            document["recordedAt"] = new BsonDateTime(FakeClock.DefaultStart.AddSeconds(index - (index % 10)).UtcDateTime);
            return document;
        });
        await fixture.Raw(BudgetCollections.Journal).InsertManyAsync(documents, cancellationToken: Cancellation);
    }

    private static BsonBinaryData Uuid(Guid value) => new(value, GuidRepresentation.Standard);
}
