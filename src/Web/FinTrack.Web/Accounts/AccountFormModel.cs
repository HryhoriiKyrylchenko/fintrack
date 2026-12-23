using FinTrack.Accounts.Contracts.V1;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Api;

namespace FinTrack.Web.Accounts;

/// <summary>
/// The values of the account dialog (create and edit). The name rules are the server's, as for buckets (1 to 60 characters,
/// no surrounding white space, no control characters), checked here so the owner sees the reason before sending; a name is never
/// trimmed or corrected. Uniqueness among active accounts is the server's to judge (<c>account.name_taken</c>). Currency and kind
/// are chosen at creation only; the purpose can be changed later (plan 2 C24). An edit sends only what changed.
/// </summary>
/// <remarks>A new account gets its version 7 ID when the form opens, and every submit of that form sends it: a double click writes one account.</remarks>
public sealed class AccountFormModel
{
    /// <summary>Resource key: the name is empty or only spaces.</summary>
    public const string NameRequired = "Accounts.Name.Required";

    /// <summary>Resource key: the name is longer than <see cref="MaxNameLength"/>.</summary>
    public const string NameTooLong = "Accounts.Name.TooLong";

    /// <summary>Resource key: the name starts or ends with a space.</summary>
    public const string NameSpaces = "Accounts.Name.Spaces";

    /// <summary>Resource key: the name has a tab, a line break or another control character.</summary>
    public const string NameControlCharacters = "Accounts.Name.ControlCharacters";

    /// <summary>The longest name, as the server allows it.</summary>
    public const int MaxNameLength = 60;

    private string? currentName;
    private AccountPurpose currentPurpose;
    private bool nameUnknown;
    private bool purposeUnknown;

    private AccountFormModel(Guid id, string name, Currency currency, AccountKind kind, string? currentName, AccountPurpose purpose = AccountPurpose.Savings)
    {
        Id = id;
        Name = name;
        Currency = currency;
        Kind = kind;
        this.currentName = currentName;
        Purpose = purpose;
        currentPurpose = purpose;
    }

    /// <summary>The currencies an account can have in phase 2 (as buckets).</summary>
    public static IReadOnlyList<Currency> Currencies { get; } = [Currency.Pln, Currency.Eur, Currency.Usd];

    /// <summary>The new account's ID, or the account being renamed.</summary>
    public Guid Id { get; }

    /// <summary>Whether the form edits an existing account; only the name and the purpose can change then.</summary>
    public bool IsEdit => currentName is not null;

    /// <summary>The name as typed.</summary>
    public string Name { get; set; }

    /// <summary>The currency of a new account.</summary>
    public Currency Currency { get; set; }

    /// <summary>The kind of a new account.</summary>
    public AccountKind Kind { get; set; }

    /// <summary>What the account is for.</summary>
    public AccountPurpose Purpose { get; set; }

    /// <summary>Whether a write was sent, so the list may be out of date even when the dialog is cancelled.</summary>
    public bool SentAnything { get; private set; }

    /// <summary>The new name once an edit saved it, or <c>null</c>.</summary>
    public string? SavedName { get; private set; }

    /// <summary>Whether the name was saved and then the purpose was refused: the dialog tells the owner so.</summary>
    public bool NameSavedWithoutPurpose { get; private set; }

    /// <summary>The resource key of what is wrong with the name, or <c>null</c>.</summary>
    public string? NameError => Name switch
    {
        null or { Length: 0 } => NameRequired,
        _ when string.IsNullOrWhiteSpace(Name) => NameRequired,
        { Length: > MaxNameLength } => NameTooLong,
        _ when char.IsWhiteSpace(Name[0]) || char.IsWhiteSpace(Name[^1]) => NameSpaces,
        _ when Name.Any(char.IsControl) => NameControlCharacters,
        _ => null,
    };

    /// <summary>Whether the values can be sent: valid, and for an edit, with another name or purpose than the account has.</summary>
    public bool CanSubmit => NameError is null && (!IsEdit || NameChanged || PurposeChanged);

    // After a failed call the saved value is unknown (the answer may be lost after the write), so it is sent again.
    private bool NameChanged => nameUnknown || !string.Equals(Name, currentName, StringComparison.Ordinal);

    private bool PurposeChanged => purposeUnknown || Purpose != currentPurpose;

    /// <summary>A form for a new bank account in <paramref name="reportingCurrency"/>, with a new client ID.</summary>
    public static AccountFormModel ForCreate(Currency reportingCurrency)
    {
        ArgumentNullException.ThrowIfNull(reportingCurrency);
        return new AccountFormModel(Guid.CreateVersion7(), string.Empty, reportingCurrency, AccountKind.Bank, currentName: null);
    }

    /// <summary>A form that edits <paramref name="account"/>.</summary>
    public static AccountFormModel ForEdit(AccountDto account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return new AccountFormModel(account.Id, account.Name, account.Currency, account.Kind, account.Name, account.Purpose);
    }

    /// <summary>The request that creates the account.</summary>
    public CreateAccountRequest ToCreateRequest() => new(Id, Name, Currency, Kind, Purpose);

    /// <summary>The request that renames the account.</summary>
    public RenameAccountRequest ToRenameRequest() => new(Name);

    /// <summary>
    /// Creates the account, or saves what changed: the name first, then the purpose. A failure of the second call leaves the name
    /// saved, and another save sends only the purpose. A value whose call failed is sent again even when it was changed back.
    /// </summary>
    public async Task<ApiResult> SaveAsync(AccountsClient client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        SentAnything = true;
        if (!IsEdit)
        {
            return await client.CreateAsync(ToCreateRequest(), cancellationToken).ConfigureAwait(false);
        }

        if (NameChanged)
        {
            var renamed = await client.RenameAsync(Id, ToRenameRequest(), cancellationToken).ConfigureAwait(false);
            nameUnknown = !renamed.IsSuccess;
            if (nameUnknown)
            {
                return renamed;
            }

            currentName = SavedName = Name;
        }

        if (PurposeChanged)
        {
            var set = await client.SetPurposeAsync(Id, new SetAccountPurposeRequest(Purpose), cancellationToken).ConfigureAwait(false);
            purposeUnknown = !set.IsSuccess;
            if (purposeUnknown)
            {
                NameSavedWithoutPurpose = SavedName is not null;
                return set;
            }

            currentPurpose = Purpose;
        }

        NameSavedWithoutPurpose = false;
        return ApiResult.Success;
    }
}
