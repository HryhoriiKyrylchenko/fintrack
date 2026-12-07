using FinTrack.Budget.Contracts.V1.Accounts;
using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Web.Accounts;

/// <summary>
/// The values of the account dialog (create and rename). The name rules are the server's, as for buckets (1 to 60 characters,
/// no surrounding white space, no control characters), checked here so the owner sees the reason before sending; a name is never
/// trimmed or corrected. Uniqueness among active accounts is the server's to judge (<c>account.name_taken</c>). Currency and kind
/// are chosen at creation only.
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

    private readonly string? currentName;

    private AccountFormModel(Guid id, string name, Currency currency, AccountKind kind, string? currentName)
    {
        Id = id;
        Name = name;
        Currency = currency;
        Kind = kind;
        this.currentName = currentName;
    }

    /// <summary>The currencies an account can have in phase 2 (as buckets).</summary>
    public static IReadOnlyList<Currency> Currencies { get; } = [Currency.Pln, Currency.Eur, Currency.Usd];

    /// <summary>The new account's ID, or the account being renamed.</summary>
    public Guid Id { get; }

    /// <summary>Whether the form renames an existing account; only the name can change then.</summary>
    public bool IsRename => currentName is not null;

    /// <summary>The name as typed.</summary>
    public string Name { get; set; }

    /// <summary>The currency of a new account.</summary>
    public Currency Currency { get; set; }

    /// <summary>The kind of a new account.</summary>
    public AccountKind Kind { get; set; }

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

    /// <summary>Whether the values can be sent: valid, and for a rename, different from the current name.</summary>
    public bool CanSubmit => NameError is null && (!IsRename || !string.Equals(Name, currentName, StringComparison.Ordinal));

    /// <summary>A form for a new bank account in <paramref name="reportingCurrency"/>, with a new client ID.</summary>
    public static AccountFormModel ForCreate(Currency reportingCurrency)
    {
        ArgumentNullException.ThrowIfNull(reportingCurrency);
        return new AccountFormModel(Guid.CreateVersion7(), string.Empty, reportingCurrency, AccountKind.Bank, currentName: null);
    }

    /// <summary>A form that renames <paramref name="account"/>.</summary>
    public static AccountFormModel ForRename(AccountDto account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return new AccountFormModel(account.Id, account.Name, account.Currency, account.Kind, account.Name);
    }

    /// <summary>The request that creates the account.</summary>
    public CreateAccountRequest ToCreateRequest() => new(Id, Name, Currency, Kind);

    /// <summary>The request that renames the account.</summary>
    public RenameAccountRequest ToRenameRequest() => new(Name);
}
