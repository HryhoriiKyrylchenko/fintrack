using System.Reflection;

namespace FinTrack.Accounts.Domain.Tests;

/// <summary>
/// The codes moved from Budget with their strings unchanged (plan 2 C22), so the answers and the Web texts stay as they are. Pinned here
/// as text, so a renamed constant or a changed string fails.
/// </summary>
public class AccountsErrorCodesTests
{
    [Fact]
    public void TheCodes_AreTheStringsBudgetAnsweredWith() =>
        typeof(AccountsErrorCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral)
            .ToDictionary(field => field.Name, field => (string)field.GetRawConstantValue()!)
            .ShouldBe(new Dictionary<string, string>
            {
                [nameof(AccountsErrorCodes.SettingsNotFound)] = "settings.not_found",
                [nameof(AccountsErrorCodes.AccountNotFound)] = "account.not_found",
                [nameof(AccountsErrorCodes.AccountIdReused)] = "account.id_reused",
                [nameof(AccountsErrorCodes.AccountNameTaken)] = "account.name_taken",
                [nameof(AccountsErrorCodes.AccountArchived)] = "account.archived",
                [nameof(AccountsErrorCodes.AccountNotEmpty)] = "account.not_empty",
                [nameof(AccountsErrorCodes.AccountCurrencyMismatch)] = "account.currency_mismatch",
                [nameof(AccountsErrorCodes.EntryNotFound)] = "entry.not_found",
                [nameof(AccountsErrorCodes.EntryAlreadyReversed)] = "entry.already_reversed",
                [nameof(AccountsErrorCodes.EntryNotReversible)] = "entry.not_reversible",
                [nameof(AccountsErrorCodes.EntryIdReused)] = "entry.id_reused",
                [nameof(AccountsErrorCodes.EntryDateInFuture)] = "entry.date_in_future",
            }, ignoreOrder: true);
}
