namespace FinTrack.Accounts.Domain;

/// <summary>
/// Error codes of the Accounts context (ARCHITECTURE 14.1, plan 2 C22). A public contract: the UI maps each one to a text in its resource
/// files. Never rename or reuse a code; add a new one instead. The <c>account.*</c> codes moved here from Budget with the same strings,
/// and the entry and settings codes are the ones Budget answers with, so the Web texts stay as they are.
/// </summary>
public static class AccountsErrorCodes
{
    /// <summary>The owner has not saved settings yet (first run): there is no "today" (Budget owns the settings, ARCHITECTURE 3). No parameters.</summary>
    public const string SettingsNotFound = "settings.not_found";

    /// <summary>No account with this ID exists for the owner (plan 2 C2). No parameters.</summary>
    public const string AccountNotFound = "account.not_found";

    /// <summary>An account with this ID exists with a different definition (repeated create, invariant 13). No parameters.</summary>
    public const string AccountIdReused = "account.id_reused";

    /// <summary>An active account of the owner already has this name (compared without regard to case, plan 2 C2). No parameters.</summary>
    public const string AccountNameTaken = "account.name_taken";

    /// <summary>
    /// The account is archived: it cannot be renamed, takes no new balance, and an observation of it cannot be reversed (plan 2 step 3).
    /// No parameters.
    /// </summary>
    public const string AccountArchived = "account.archived";

    /// <summary>The account's balance today is not zero, so it cannot be archived (ARCHITECTURE 14.2, plan 2 C2). No parameters.</summary>
    public const string AccountNotEmpty = "account.not_empty";

    /// <summary>A recorded balance is not in the account's currency (plan 2 C2). No parameters.</summary>
    public const string AccountCurrencyMismatch = "account.currency_mismatch";

    /// <summary>No entry with this ID exists in the owner's Accounts journal. No parameters.</summary>
    public const string EntryNotFound = "entry.not_found";

    /// <summary>The entry has been reversed already; an entry is reversed at most once (plan 1a D3). No parameters.</summary>
    public const string EntryAlreadyReversed = "entry.already_reversed";

    /// <summary>The entry is a reversal, which cannot be reversed (plan 1a D3): record a new balance instead. No parameters.</summary>
    public const string EntryNotReversible = "entry.not_reversible";

    /// <summary>
    /// An entry with this ID exists with different content (repeated command, invariant 13); for a command that writes several entries,
    /// the stored group differs from the command's entries in any way (plan 1b B15). No parameters.
    /// </summary>
    public const string EntryIdReused = "entry.id_reused";

    /// <summary>An entry is dated after today in the owner's time zone (plan 1a D12). No parameters.</summary>
    public const string EntryDateInFuture = "entry.date_in_future";
}
