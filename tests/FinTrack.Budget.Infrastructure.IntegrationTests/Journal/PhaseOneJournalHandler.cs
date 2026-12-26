using FinTrack.Budget.Application;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Application.Tests.Journal;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Results;
using FluentResults;

namespace FinTrack.Budget.Infrastructure.IntegrationTests.Journal;

/// <summary>
/// <c>GetJournal</c> as phase 1b answered it: the whole journal loaded, then filtered, sorted and paged in memory (<see cref="InMemoryJournal"/>).
/// Kept only as the reference that the paged answer of plan 2 step 30 must equal.
/// </summary>
internal sealed class PhaseOneJournalHandler(BudgetStateLoader loader)
{
    public async Task<Result<JournalPageDto>> Handle(GetJournal query, CancellationToken cancellationToken)
    {
        ReplayPosition? after = null;
        if (query.Cursor is not null)
        {
            JournalCursor.TryParse(query.Cursor, out var position).ShouldBeTrue();
            after = position;
        }

        var snapshot = (await loader.LoadAsync(cancellationToken)).Value;
        if (query.BucketId is { } bucketId && snapshot.FindBucket(bucketId) is null)
        {
            return Result.Fail<JournalPageDto>(AppError.NotFound(BudgetErrorCodes.BucketNotFound));
        }

        var byId = snapshot.Journal.ToDictionary(entry => entry.Id);
        if (query.LoanId is { } loanId && !(byId.TryGetValue(loanId, out var opened) && opened is Borrow))
        {
            return Result.Fail<JournalPageDto>(AppError.NotFound(BudgetErrorCodes.LoanNotFound));
        }

        if (query.PlanId is { } planId && !(byId.TryGetValue(planId, out var created) && created is PlanCreated))
        {
            return Result.Fail<JournalPageDto>(AppError.NotFound(BudgetErrorCodes.PlanNotFound));
        }

        var reversedBy = snapshot.Journal.OfType<Reversal>().ToDictionary(reversal => reversal.ReversedEntryId.Value, reversal => reversal.Id);

        // The stored type names are the contract's member names (ReadContractTests pins it); an observation has no class.
        var types = query.Types is null
            ? null
            : BudgetMongoMapping.JournalEntryTypes.Where(pair => query.Types.Any(type => type.ToString() == pair.Value)).Select(pair => pair.Key).ToHashSet();
        var filter = new JournalFilter(query.BucketId, query.LoanId, query.PlanId, query.From, query.To, types);
        var page = InMemoryJournal.Page(snapshot.Journal, filter, after, query.Limit + 1).ToList();

        var hasMore = page.Count > query.Limit;
        if (hasMore)
        {
            page.RemoveAt(page.Count - 1);
        }

        IReadOnlyList<JournalEntryDto> entries =
            [.. page.Select(entry => JournalContractMapping.ToDto(entry, reversedBy.TryGetValue(entry.Id, out var reversal) ? reversal : null, byId))];

        return Result.Ok(new JournalPageDto(entries, hasMore ? JournalCursor.Encode(ReplayPosition.Of(page[^1])) : null));
    }
}
