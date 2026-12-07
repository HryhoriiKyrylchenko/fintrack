using System.Globalization;
using FinTrack.Budget.Contracts.V1.Accounts;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Web.Entries;
using FinTrack.Web.Formatting;
using FinTrack.Web.Resources;

namespace FinTrack.Web.Accounts;

/// <summary>
/// The "Record balances" form (plan 2 step 5): one line per active account and one day. A blank line is "not recorded" and left out
/// of the command; <c>0,00</c> is an explicit zero. Each line is read with <see cref="MoneyInput"/> in the account's currency
/// (strict, never rounded); a balance is never below zero. The day is today by default, any past day may be chosen, never a later one.
/// The server's rules are checked here before anything is sent (DESIGN 9), with its own code where one exists
/// (<c>entry.date_in_future</c>) and <c>input.*</c> codes otherwise; the server still decides.
/// </summary>
/// <remarks>
/// One version 7 ID per line and one group ID are made when the form opens and stay through every edit and every submit, so a double
/// click or a retry after a lost answer writes once (invariant 13). The group ID is always sent, also with one line (the server takes
/// it either way, and requires it with several).
/// </remarks>
public sealed class RecordBalancesForm
{
    /// <summary>No line has a balance: there is nothing to record.</summary>
    public const string BalancesEmpty = "input.balances_empty";

    /// <summary>A balance below zero.</summary>
    public const string BalanceNegative = "input.balance_negative";

    private const string DateInFuture = "entry.date_in_future";

    private readonly CultureInfo culture;

    private RecordBalancesForm(IReadOnlyList<BalanceLine> lines, DateOnly today, DateOnly day, CultureInfo culture)
    {
        Lines = lines;
        Today = today;
        OccurredOn = day;
        this.culture = culture;
        GroupId = Guid.CreateVersion7();
    }

    /// <summary>The group of the entries; made once per form.</summary>
    public Guid GroupId { get; }

    /// <summary>Today in the owner's time zone: the latest day allowed.</summary>
    public DateOnly Today { get; }

    /// <summary>The day the balances were read.</summary>
    public DateOnly OccurredOn { get; set; }

    /// <summary>One line per active account, in the Api's order (oldest first).</summary>
    public IReadOnlyList<BalanceLine> Lines { get; }

    /// <summary>The note as typed; empty is no note.</summary>
    public string? Note { get; set; }

    /// <summary>
    /// A form for the active accounts among <paramref name="accounts"/> (archived ones take no balance). <paramref name="day"/> is the
    /// day to start on; today when it is missing or later than today.
    /// </summary>
    public static RecordBalancesForm Create(IReadOnlyList<AccountDto> accounts, DateOnly today, CultureInfo culture, DateOnly? day = null)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(culture);

        IReadOnlyList<BalanceLine> lines =
        [
            .. accounts.Where(account => account.Status == AccountStatus.Active).Select(account => new BalanceLine(account, Guid.CreateVersion7())),
        ];
        return new RecordBalancesForm(lines, today, day is { } asked && asked <= today ? asked : today, culture);
    }

    /// <summary>What is wrong, and the draft to confirm when nothing is.</summary>
    public BalancesCheck Check()
    {
        var lineErrors = new Dictionary<Guid, ErrorInfo>();
        var recorded = new List<RecordedBalance>();
        foreach (var line in Lines)
        {
            if (string.IsNullOrWhiteSpace(line.Text))
            {
                continue;
            }

            var parsed = MoneyInput.Parse(line.Text, line.Account.Currency, culture);
            if (parsed.IsFailed)
            {
                lineErrors[line.Account.Id] = ErrorInfo.From(parsed.Errors[0]);
            }
            else if (parsed.Value.Amount < 0m)
            {
                lineErrors[line.Account.Id] = Error(BalanceNegative);
            }
            else
            {
                recorded.Add(new RecordedBalance(line.Account, line.Id, parsed.Value));
            }
        }

        var dateError = OccurredOn > Today ? Error(DateInFuture) : null;
        var noteError = !string.IsNullOrEmpty(Note) && !EntryFormModel.IsValidNote(Note) ? Error(EntryFormModel.NoteInvalid) : null;
        var emptyError = lineErrors.Count == 0 && recorded.Count == 0 ? Error(BalancesEmpty) : null;

        if (lineErrors.Count > 0 || dateError is not null || noteError is not null || emptyError is not null)
        {
            return new BalancesCheck(lineErrors, dateError, noteError, emptyError, null);
        }

        var recordedIds = recorded.Select(balance => balance.Account.Id).ToHashSet();
        IReadOnlyList<AccountDto> notRecorded = [.. Lines.Where(line => !recordedIds.Contains(line.Account.Id)).Select(line => line.Account)];
        var draft = new BalancesDraft(OccurredOn, recorded, string.IsNullOrEmpty(Note) ? null : Note, notRecorded, GroupId);
        return new BalancesCheck(lineErrors, null, null, null, draft);
    }

    private static ErrorInfo Error(string code) => ErrorInfo.From(AppError.Validation(code));
}

/// <summary>One active account's line in the form.</summary>
public sealed class BalanceLine(AccountDto account, Guid id)
{
    /// <summary>The account.</summary>
    public AccountDto Account { get; } = account;

    /// <summary>The ID of the entry this line writes; made when the form opens.</summary>
    public Guid Id { get; } = id;

    /// <summary>The balance as typed; blank is "not recorded".</summary>
    public string? Text { get; set; }
}

/// <summary>The result of checking the form.</summary>
/// <param name="LineErrors">What is wrong with a typed balance, by account ID.</param>
/// <param name="DateError">The day is after today, or <c>null</c>.</param>
/// <param name="NoteError">The note breaks a rule, or <c>null</c>.</param>
/// <param name="EmptyError">No line has a balance (and none is wrong), or <c>null</c>.</param>
/// <param name="Draft">What to confirm; <c>null</c> while anything is wrong.</param>
public sealed record BalancesCheck(
    IReadOnlyDictionary<Guid, ErrorInfo> LineErrors,
    ErrorInfo? DateError,
    ErrorInfo? NoteError,
    ErrorInfo? EmptyError,
    BalancesDraft? Draft);

/// <summary>A balance to record: an account, the entry's ID and the amount, in the account's currency.</summary>
/// <param name="Account">The account.</param>
/// <param name="Id">The entry's ID.</param>
/// <param name="Balance">The balance, zero or above.</param>
public sealed record RecordedBalance(AccountDto Account, Guid Id, Money Balance);

/// <summary>The checked balances, shown for confirmation before they are written (DESIGN 1.6) and then sent.</summary>
/// <param name="OccurredOn">The day the balances were read.</param>
/// <param name="Recorded">The lines that will be written, in the order of the accounts.</param>
/// <param name="Note">The note, or <c>null</c>.</param>
/// <param name="NotRecorded">The active accounts left blank: their currencies cannot be reconciled until they have a balance.</param>
/// <param name="GroupId">The group ID of the form.</param>
public sealed record BalancesDraft(
    DateOnly OccurredOn,
    IReadOnlyList<RecordedBalance> Recorded,
    string? Note,
    IReadOnlyList<AccountDto> NotRecorded,
    Guid GroupId)
{
    /// <summary>The request that writes the balances.</summary>
    public RecordAccountBalancesRequest ToRequest() =>
        new(OccurredOn, [.. Recorded.Select(balance => new AccountBalanceLineRequest(balance.Id, balance.Account.Id, balance.Balance))], GroupId, Note);
}
