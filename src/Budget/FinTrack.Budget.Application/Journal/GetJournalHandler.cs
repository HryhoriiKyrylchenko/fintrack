using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Results;
using FluentResults;
using FluentValidation;
using Mediator;

namespace FinTrack.Budget.Application.Journal;

/// <summary>Shape checks of <see cref="GetJournal"/>: page size, period, cursor and types.</summary>
public sealed class GetJournalValidator : AbstractValidator<GetJournal>
{
    /// <summary>The <c>rule</c> when <see cref="GetJournal.From"/> is after <see cref="GetJournal.To"/> (reported at <c>to</c>).</summary>
    public const string FromNotAfterTo = "FromNotAfterTo";

    /// <summary>Creates the rules.</summary>
    public GetJournalValidator()
    {
        RuleFor(query => query.Limit).InclusiveBetween(1, GetJournal.MaxLimit);
        RuleFor(query => query.To)
            .Must((query, to) => query.From is null || to is null || query.From <= to)
            .WithErrorCode(FromNotAfterTo);
        RuleFor(query => query.Cursor)
            .Must(cursor => cursor is null || JournalCursor.TryParse(cursor, out _))
            .WithErrorCode(JournalCursor.FormatRule);

        // No filter is null, so an empty list is a mistake. An unknown member is one error at "types", like an enum property's.
        RuleFor(query => query.Types)
            .NotEmpty()
            .Must(types => types!.All(Enum.IsDefined)).WithErrorCode("EnumValidator")
            .When(query => query.Types is not null);
    }
}

/// <summary>
/// Answers <see cref="GetJournal"/> with one page read from the store (<see cref="BudgetStateLoader.LoadJournalPageAsync"/>, plan 2 C19):
/// the store filters, sorts newest first and continues after the cursor's position, so the whole journal is never read.
/// </summary>
public sealed class GetJournalHandler(BudgetStateLoader loader) : IQueryHandler<GetJournal, Result<JournalPageDto>>
{
    /// <inheritdoc />
    public async ValueTask<Result<JournalPageDto>> Handle(GetJournal query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        ReplayPosition? after = null;
        if (query.Cursor is not null)
        {
            // The validator runs first in the pipeline; a cursor that reaches here unread is a bug.
            after = JournalCursor.TryParse(query.Cursor, out var position)
                ? position
                : throw new ArgumentException("The cursor is not one GetJournal wrote.", nameof(query));
        }

        // BalanceObserved has no Domain class and adds nothing to the set: a filter that names only it is an empty set, which matches nothing.
        var types = query.Types?.Select(JournalContractMapping.DomainTypeOf).OfType<Type>().ToHashSet();
        var filter = new JournalFilter(query.BucketId, query.LoanId, query.PlanId, query.From, query.To, types);

        var loaded = await loader.LoadJournalPageAsync(filter, after, query.Limit, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult<JournalPageDto>();
        }

        var page = loaded.Value;
        if (query.BucketId is not null && page.Bucket is null)
        {
            return Result.Fail<JournalPageDto>(AppError.NotFound(BudgetErrorCodes.BucketNotFound));
        }

        if (query.LoanId is { } loanId && page.EntriesById.GetValueOrDefault(loanId) is not Borrow)
        {
            return Result.Fail<JournalPageDto>(AppError.NotFound(BudgetErrorCodes.LoanNotFound));
        }

        if (query.PlanId is { } planId && page.EntriesById.GetValueOrDefault(planId) is not PlanCreated)
        {
            return Result.Fail<JournalPageDto>(AppError.NotFound(BudgetErrorCodes.PlanNotFound));
        }

        IReadOnlyList<JournalEntryDto> entries =
            [.. page.Entries.Select(entry => JournalContractMapping.ToDto(entry, page.ReversedBy.TryGetValue(entry.Id, out var reversal) ? reversal : null, page.EntriesById))];

        return Result.Ok(new JournalPageDto(entries, page.HasMore ? JournalCursor.Encode(ReplayPosition.Of(page.Entries[^1])) : null));
    }
}
