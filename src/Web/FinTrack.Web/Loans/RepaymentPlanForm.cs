using System.Globalization;
using FinTrack.Budget.Contracts.V1.Loans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Api;
using FinTrack.Web.Entries;
using FinTrack.Web.Formatting;
using FinTrack.Web.Plans;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Loans;

/// <summary>
/// The values of the "Repayment plan" dialog (plan 1b step 15, B13): an amount a month in the loan's currency from a month on (a new
/// version of the loan's repayment plan). The amount is prefilled with the plan in force and the first month is the current one; the
/// first month may be earlier only down to the month of the borrow (<c>plan.months_invalid</c>). The same amount from the current
/// month again is refused before sending (<c>input.repayment_plan_unchanged</c>); a change that would alter a month already past
/// (<c>plan.past_period_changed</c>) and a closed loan (<c>loan.closed</c>) are the server's to refuse. The date is today.
/// </summary>
/// <remarks>One version 7 ID per form (invariant 13): every submit of the dialog sends it, so a double click writes once.</remarks>
public sealed class RepaymentPlanForm
{
    /// <summary>The name of the amount field, for its message.</summary>
    public const string AmountField = PlanField.Amount;

    /// <summary>The name of the first-month field, for its message.</summary>
    public const string FromField = PlanField.From;

    /// <summary>The name of the note field, for its message.</summary>
    public const string NoteField = PlanField.Note;

    /// <summary>The amount and month are the repayment plan already in force.</summary>
    public const string RepaymentPlanUnchanged = "input.repayment_plan_unchanged";

    private readonly CultureInfo culture;

    /// <summary>A form for <paramref name="row"/>'s loan.</summary>
    public RepaymentPlanForm(LoanRow row, DateOnly today, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(culture);

        Row = row;
        this.culture = culture;
        Today = today;
        CurrentMonth = YearMonth.FromDate(today);
        BorrowMonth = YearMonth.FromDate(row.Loan.BorrowedOn);
        From = CurrentMonth;
        AmountText = row.Loan.RepaymentPlan is { } plan ? MoneyInput.Edit(plan.Amount, culture) : null;
    }

    /// <summary>The loan.</summary>
    public LoanRow Row { get; }

    /// <summary>The entry's client ID, fixed for the life of the form.</summary>
    public Guid Id { get; } = Guid.CreateVersion7();

    /// <summary>Today in the owner's time zone: the entry's date.</summary>
    public DateOnly Today { get; }

    /// <summary>The month of <see cref="Today"/>: the default first month.</summary>
    public YearMonth CurrentMonth { get; }

    /// <summary>The month of the borrow: the earliest first month.</summary>
    public YearMonth BorrowMonth { get; }

    /// <summary>The amount a month as typed.</summary>
    public string? AmountText { get; set; }

    /// <summary>The first month of the amount.</summary>
    public YearMonth From { get; set; }

    /// <summary>The optional note.</summary>
    public string? Note { get; set; }

    /// <summary>What is wrong, by field; empty when the form can be sent.</summary>
    public IReadOnlyDictionary<string, ErrorInfo> Errors => Check().Errors;

    /// <summary>Whether the form can be sent.</summary>
    public bool IsValid => Errors.Count == 0;

    /// <summary>Checks the form: every error by field, or the request.</summary>
    public PlanFormCheck<SetRepaymentPlanRequest> Check()
    {
        var errors = new Dictionary<string, ErrorInfo>(StringComparer.Ordinal);
        var currency = Row.Loan.Principal.Currency;
        Money? amount = null;

        var parsed = MoneyInput.Parse(AmountText, currency, culture);
        if (parsed.IsFailed)
        {
            errors[AmountField] = ErrorInfo.From(parsed.Errors[0]);
        }
        else if (parsed.Value.Amount <= 0m)
        {
            errors[AmountField] = Error(ErrorCodes.MoneyAmountNotPositive);
        }
        else
        {
            amount = parsed.Value;
        }

        if (From < BorrowMonth)
        {
            errors[FromField] = Error(PlanCodes.MonthsInvalid);
        }

        if (amount is { } typed && From == CurrentMonth && Row.Loan.RepaymentPlan is { } inForce && inForce.From <= CurrentMonth && inForce.Amount == typed)
        {
            errors[AmountField] = Error(RepaymentPlanUnchanged);
        }

        string? note = null;
        if (!string.IsNullOrEmpty(Note))
        {
            note = Note;
            if (!EntryFormModel.IsValidNote(Note))
            {
                errors[NoteField] = Error(EntryFormModel.NoteInvalid);
            }
        }

        return errors.Count == 0 && amount is { } money
            ? new PlanFormCheck<SetRepaymentPlanRequest>(errors, new SetRepaymentPlanRequest(Id, money, From, Today, note))
            : new PlanFormCheck<SetRepaymentPlanRequest>(errors, null);
    }

    /// <summary>The request to send; every call builds the same one, with the same ID.</summary>
    /// <exception cref="InvalidOperationException">The form is not valid (a bug: the dialog sends only a valid form).</exception>
    public SetRepaymentPlanRequest ToRequest() => Check().Request ?? throw new InvalidOperationException("The form is not valid.");

    /// <summary>The lines of the summary shown before the write; only for a valid form.</summary>
    public IReadOnlyList<SummaryLine> Summary(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        var request = ToRequest();
        List<SummaryLine> lines =
        [
            new("Loans.Plan.Summary.Loan", Row.Describe(localizer, culture)),
            new("Loans.Plan.Summary.Amount", MoneyFormatter.Format(request.Amount, culture)),
            new("Loans.Plan.Summary.From", MonthText.Format(request.From, culture)),
        ];

        if (request.Note is { } note)
        {
            lines.Add(new SummaryLine("Loans.Plan.Summary.Note", note));
        }

        return lines;
    }

    /// <summary>Sends the form's request; only for a valid form.</summary>
    public Task<ApiResult> SendAsync(LoansClient client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.SetRepaymentPlanAsync(Row.Loan.Id, ToRequest(), cancellationToken);
    }

    private static ErrorInfo Error(string code) => ErrorInfo.From(AppError.Validation(code));
}
