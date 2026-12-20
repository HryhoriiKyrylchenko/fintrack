using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using FluentValidation;
using Mediator;

namespace FinTrack.Budget.Application.Loans;

/// <summary>
/// A loan's monthly repayment amount from a month on (<c>POST /api/v1/loans/{id}/repayment-plan</c>, plan 1b B13): a new version of
/// its repayment plan, written as a <c>RepaymentPlanChanged</c>. Fails, after a repeat is recognised, with
/// <see cref="BudgetErrorCodes.LoanNotFound"/> (404: no effective borrow has this ID); <see cref="BudgetErrorCodes.LoanClosed"/>,
/// <see cref="BudgetErrorCodes.BucketCurrencyMismatch"/> (422); <see cref="BudgetErrorCodes.PlanMonthsInvalid"/> (400:
/// <paramref name="From"/> before the month of the borrow); the entry's own rules (<see cref="ErrorCodes.MoneyAmountNotPositive"/>, 400;
/// <see cref="BudgetErrorCodes.EntryDateInFuture"/>, 422); and <see cref="BudgetErrorCodes.PlanPastPeriodChanged"/> (422) when it would
/// change what the plan expected by a month before the current one (invariant 6, checked by <see cref="JournalWriter"/>; a loan's
/// first version may start in the past). Repeats as for <see cref="AddDeposit"/>.
/// </summary>
/// <remarks>
/// No <see cref="BudgetErrorCodes.BucketArchived"/> check: an open loan's lender cannot be archived (B17), and a closed loan is refused
/// first.
/// </remarks>
/// <param name="Id">The entry's ID, a version 7 UUID from the client.</param>
/// <param name="LoanId">The loan: the ID of its borrow.</param>
/// <param name="Amount">The monthly amount, strictly positive, in the lender's currency.</param>
/// <param name="From">The first month of the amount.</param>
/// <param name="OccurredOn">The day the owner made the change.</param>
/// <param name="Note">An optional note.</param>
/// <param name="Tags">Tags, possibly none.</param>
public sealed record SetRepaymentPlan(
    Guid Id,
    Guid LoanId,
    Money Amount,
    YearMonth From,
    DateOnly OccurredOn,
    string? Note,
    IReadOnlyList<string> Tags) : ICommand<Result>, ILedgerCommand;

/// <summary>Shape checks: a loan ID, the amount, note and tags.</summary>
public sealed class SetRepaymentPlanValidator : AbstractValidator<SetRepaymentPlan>
{
    /// <summary>Creates the rules.</summary>
    public SetRepaymentPlanValidator()
    {
        RuleFor(command => command.LoanId).NotEmpty();
        RuleFor(command => command.Amount).NotNull();
        RuleFor(command => command.Note).EntryNote();
        RuleFor(command => command.Tags).EntryTags();
        RuleForEach(command => command.Tags).EntryTag();
    }
}

/// <summary>Writes the version through <see cref="JournalWriter"/>, whose replay holds it to invariant 6.</summary>
public sealed class SetRepaymentPlanHandler(JournalWriter writer) : ICommandHandler<SetRepaymentPlan, Result>
{
    /// <inheritdoc />
    public ValueTask<Result> Handle(SetRepaymentPlan command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        return writer.WriteAsync(
            command.Id,
            context =>
            {
                // Built from the command's loan ID; the loan is checked among the rules, after a repeat: a version repeated after it
                // and its borrow were reversed must still be recognised (invariant 13).
                var loanId = Domain.Loans.LoanId.From(command.LoanId);
                var entry = RepaymentPlanChanged.Create(
                        context.EntryId, context.Owner, loanId, command.Amount, command.From, command.OccurredOn, context.Today,
                        new EntryInfo(command.Note, command.Tags, EntrySource.Manual), context.Now)
                    .Map(changed => (JournalEntry)changed);

                return Result.Ok(new JournalDraft(entry, Rules(context.Balances.FindLoan(loanId), command)));
            },
            cancellationToken);
    }

    // A loan (an effective borrow: an unknown ID, another entry's ID or a reversed borrow is not one), open, the lender's currency,
    // and a first month not before the borrow's.
    private static Result Rules(Loan? loan, SetRepaymentPlan command)
    {
        if (loan is null)
        {
            return Result.Fail(AppError.NotFound(BudgetErrorCodes.LoanNotFound));
        }

        if (loan.Status == LoanStatus.Closed)
        {
            return Result.Fail(AppError.BusinessRule(BudgetErrorCodes.LoanClosed));
        }

        if (command.Amount.Currency != loan.Principal.Currency)
        {
            return Result.Fail(AppError.BusinessRule(BudgetErrorCodes.BucketCurrencyMismatch));
        }

        return command.From < YearMonth.FromDate(loan.BorrowedOn)
            ? Result.Fail(AppError.Validation(BudgetErrorCodes.PlanMonthsInvalid))
            : Result.Ok();
    }
}
