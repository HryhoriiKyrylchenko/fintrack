using System.Globalization;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Web.Formatting;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Accounts;

/// <summary>One account as the Accounts tab shows it: its name, its kind, its latest balance, and what the owner can do with it.</summary>
/// <param name="Account">The account, as the Api lists it.</param>
public sealed record AccountRow(AccountDto Account)
{
    /// <summary>The code of the refusal to archive an account whose latest balance is not zero.</summary>
    public const string NotEmptyCode = "account.not_empty";

    /// <summary>Whether the account is archived.</summary>
    public bool IsArchived => Account.Status == AccountStatus.Archived;

    /// <summary>Whether the account can be edited (name, purpose): not archived.</summary>
    public bool CanEdit => !IsArchived;

    /// <summary>Whether archiving can be offered; the server still decides (<c>account.not_empty</c>).</summary>
    public bool CanArchive => !IsArchived;

    /// <summary>Whether unarchiving can be offered; the server still refuses a name that an active account now has (<c>account.name_taken</c>).</summary>
    public bool CanUnarchive => IsArchived;

    /// <summary>Whether a balance was ever recorded for the account.</summary>
    public bool HasBalance => Account.LatestBalance is not null;

    /// <summary>Whether the latest recorded balance is above zero: such an account cannot be archived.</summary>
    public bool ArchiveBlocked => Account.LatestBalance is { } balance && balance.Amount != 0m;

    /// <summary>Why archiving would be refused (the latest balance is not zero), so the dialog says it before sending; <c>null</c> when archiving may be tried.</summary>
    public ErrorInfo? ArchiveBlockedError => ArchiveBlocked ? ErrorInfo.From(AppError.BusinessRule(NotEmptyCode)) : null;

    /// <summary>The resource key of the account's kind.</summary>
    public string KindKey => "Accounts.Kind." + Account.Kind;

    /// <summary>The resource key of the account's purpose.</summary>
    public string PurposeKey => "Accounts.Purpose." + Account.Purpose;

    /// <summary>The rows for <paramref name="accounts"/>, in their order.</summary>
    public static IReadOnlyList<AccountRow> From(IReadOnlyList<AccountDto> accounts)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        return [.. accounts.Select(account => new AccountRow(account))];
    }

    /// <summary>"PLN 100.00 on 11/15/2026", or "No balance yet".</summary>
    public string BalanceText(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);

        return Account is { LatestBalance: { } balance, LatestBalanceOn: { } day }
            ? localizer["Accounts.BalanceOn", MoneyFormatter.Format(balance, culture), day.ToString("d", culture)]
            : localizer["Accounts.NoBalanceYet"];
    }

    /// <summary>The hint under a balance field: the last recorded balance and its day, or that none was recorded yet.</summary>
    public string LastRecordedHint(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return HasBalance ? localizer["Balances.LastHint", BalanceText(localizer, culture)] : localizer["Balances.NoneYet"];
    }

    /// <summary>The resource key of the archive or unarchive dialog's text: one for an account with a recorded balance, one for an account without.</summary>
    public string DialogTextKey(bool unarchive) => (unarchive ? "Accounts.UnarchiveText" : "Accounts.ArchiveText") + (HasBalance ? string.Empty : ".NoBalance");

    /// <summary>The archive or unarchive dialog's text, naming the account and, when there is one, its latest balance.</summary>
    public string DialogText(IStringLocalizer<SharedResource> localizer, CultureInfo culture, bool unarchive)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return HasBalance ? localizer[DialogTextKey(unarchive), Account.Name, BalanceText(localizer, culture)] : localizer[DialogTextKey(unarchive), Account.Name];
    }

    /// <summary>The name of the account <paramref name="accountId"/> among <paramref name="accounts"/>, or the "Unknown account" text.</summary>
    public static string NameOf(IReadOnlyDictionary<Guid, AccountDto> accounts, Guid? accountId, IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(localizer);

        return accountId is { } id && accounts.TryGetValue(id, out var account) ? account.Name : localizer["Accounts.Unknown"];
    }
}
