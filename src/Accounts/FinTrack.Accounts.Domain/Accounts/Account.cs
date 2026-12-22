using System.Text;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Persistence;
using FinTrack.Shared.Kernel.Results;
using FluentResults;

namespace FinTrack.Accounts.Domain.Accounts;

/// <summary>
/// An account (ARCHITECTURE 14.2, plan 2 C2, C22): where money physically is, a bank account or cash, in one currency. A mutable document
/// like a bucket: its name and kind change no replayed figure. Its balance is never a field: each balance the owner reads from the bank
/// is a <c>BalanceObserved</c> journal entry, and the balance on a day is derived by replay (<c>AccountsState.AccountBalanceOn</c>).
/// </summary>
/// <remarks>
/// <para>
/// Created with <see cref="Create"/>, changed with <see cref="Rename"/>, <see cref="SetPurpose"/>, <see cref="Archive"/> and <see cref="Unarchive"/>; each returns a
/// new object. Currency and kind are fixed at creation; only the name and the purpose change. The constructor is private: the database mapping
/// restores stored accounts through it.
/// </para>
/// <para>
/// Names follow the bucket rules of Budget (<see cref="IsValidName"/>, a copy: input is checked before it reaches the domain, so an
/// invalid name here is a bug) and are unique among the owner's active accounts, compared without regard to case and Unicode form
/// (<see cref="SameName"/>); an archived account frees its name.
/// </para>
/// </remarks>
public sealed class Account : IMutableDocument
{
    /// <summary>The stored shape's version.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>The longest name, as for Budget's buckets.</summary>
    public const int MaxNameLength = 60;

    // The mapping restores stored documents through this constructor; its parameter names match the properties.
    private Account(
        Guid id,
        OwnerId ownerId,
        int schemaVersion,
        long version,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        string name,
        Currency currency,
        AccountKind kind,
        AccountStatus status,
        AccountPurpose purpose)
    {
        Id = id;
        OwnerId = ownerId;
        SchemaVersion = schemaVersion;
        Version = version;
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
        Name = name;
        Currency = currency;
        Kind = kind;
        Status = status;
        Purpose = purpose;
    }

    /// <inheritdoc />
    public Guid Id { get; }

    /// <summary>The identifier as its own type.</summary>
    public AccountId AccountId => AccountId.From(Id);

    /// <inheritdoc />
    public OwnerId OwnerId { get; }

    /// <inheritdoc />
    public int SchemaVersion { get; }

    /// <inheritdoc />
    public long Version { get; }

    /// <inheritdoc />
    public DateTimeOffset CreatedAt { get; }

    /// <inheritdoc />
    public DateTimeOffset UpdatedAt { get; }

    /// <summary>The name.</summary>
    public string Name { get; }

    /// <summary>Every balance of the account is in this currency.</summary>
    public Currency Currency { get; }

    /// <summary>A bank account, cash or another place.</summary>
    public AccountKind Kind { get; }

    /// <summary>Active or archived.</summary>
    public AccountStatus Status { get; }

    /// <summary>What the account is for (plan 2 C24): savings, or day-to-day spending. Stored only when <see cref="AccountPurpose.Spending"/>.</summary>
    public AccountPurpose Purpose { get; }

    /// <summary>
    /// A new account (version 0, not stored yet). Fails with <see cref="AccountsErrorCodes.AccountNameTaken"/> when an active account of
    /// <paramref name="ownersAccounts"/> has the same name.
    /// </summary>
    /// <exception cref="ArgumentException">The name is invalid (a bug: input is validated first).</exception>
    public static Result<Account> Create(AccountId id, OwnerId ownerId, string name, Currency currency, AccountKind kind, IEnumerable<Account> ownersAccounts, AccountPurpose purpose)
    {
        ArgumentNullException.ThrowIfNull(currency);
        EnsureValidName(name);

        return NameTaken(name, ownersAccounts, except: null)
            ? Result.Fail<Account>(AppError.BusinessRule(AccountsErrorCodes.AccountNameTaken))
            : Result.Ok(new Account(id.Value, ownerId, CurrentSchemaVersion, version: 0, default, default, name, currency, kind, AccountStatus.Active, purpose));
    }

    /// <summary>Whether <paramref name="name"/> may be an account's name: 1 to <see cref="MaxNameLength"/> characters, no surrounding white space, no control characters.</summary>
    public static bool IsValidName(string? name) =>
        name is { Length: > 0 and <= MaxNameLength }
        && !char.IsWhiteSpace(name[0])
        && !char.IsWhiteSpace(name[^1])
        && !name.Any(char.IsControl);

    /// <summary>Whether two names count as the same: compared without regard to case, after Unicode normalisation (NFC).</summary>
    public static bool SameName(string? first, string? second) =>
        first is not null
        && second is not null
        && string.Equals(first.Normalize(NormalizationForm.FormC), second.Normalize(NormalizationForm.FormC), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The same account with a new name; identity and version are kept, so the ledger replaces the stored version. Fails with
    /// <see cref="AccountsErrorCodes.AccountArchived"/> or <see cref="AccountsErrorCodes.AccountNameTaken"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The name is invalid (a bug: input is validated first).</exception>
    public Result<Account> Rename(string name, IEnumerable<Account> ownersAccounts)
    {
        EnsureValidName(name);

        if (Status == AccountStatus.Archived)
        {
            return Result.Fail<Account>(AppError.BusinessRule(AccountsErrorCodes.AccountArchived));
        }

        return NameTaken(name, ownersAccounts, except: Id)
            ? Result.Fail<Account>(AppError.BusinessRule(AccountsErrorCodes.AccountNameTaken))
            : Result.Ok(new Account(Id, OwnerId, SchemaVersion, Version, CreatedAt, UpdatedAt, name, Currency, Kind, Status, Purpose));
    }

    /// <summary>
    /// The same account, archived (ARCHITECTURE 14.2): it frees its name and accepts no new balance. Only when its balance today is zero
    /// or it has none; otherwise it fails with <see cref="AccountsErrorCodes.AccountNotEmpty"/>. An archived account is returned
    /// unchanged. Identity and version are kept.
    /// </summary>
    /// <param name="balanceToday">The account's balance today (its latest effective observation dated on or before today), from the state builder, or <c>null</c> without one.</param>
    /// <exception cref="ArgumentException">The balance is in another currency than the account's (a bug).</exception>
    public Result<Account> Archive(Money? balanceToday)
    {
        if (balanceToday is not null && balanceToday.Currency != Currency)
        {
            throw new ArgumentException("The balance is in another currency than the account's.", nameof(balanceToday));
        }

        if (Status == AccountStatus.Archived)
        {
            return Result.Ok(this);
        }

        return balanceToday is { Amount: not 0m }
            ? Result.Fail<Account>(AppError.BusinessRule(AccountsErrorCodes.AccountNotEmpty))
            : Result.Ok(new Account(Id, OwnerId, SchemaVersion, Version, CreatedAt, UpdatedAt, Name, Currency, Kind, AccountStatus.Archived, Purpose));
    }

    /// <summary>
    /// The same account, active again, with its identity, name and history. Fails with <see cref="AccountsErrorCodes.AccountNameTaken"/>
    /// when an active account of <paramref name="ownersAccounts"/> now has its name (archiving freed it). An active account is returned
    /// unchanged. Identity and version are kept.
    /// </summary>
    public Result<Account> Unarchive(IEnumerable<Account> ownersAccounts)
    {
        if (Status == AccountStatus.Active)
        {
            return Result.Ok(this);
        }

        return NameTaken(Name, ownersAccounts, except: Id)
            ? Result.Fail<Account>(AppError.BusinessRule(AccountsErrorCodes.AccountNameTaken))
            : Result.Ok(new Account(Id, OwnerId, SchemaVersion, Version, CreatedAt, UpdatedAt, Name, Currency, Kind, AccountStatus.Active, Purpose));
    }

    /// <summary>
    /// Whether this account is exactly what <see cref="Create"/> would make from these values; a repeated create with the same ID is then
    /// harmless (invariant 13). The name is compared exactly.
    /// </summary>
    public bool HasDefinition(string name, Currency currency, AccountKind kind, AccountPurpose purpose) =>
        string.Equals(Name, name, StringComparison.Ordinal)
        && Currency == currency
        && Kind == kind
        && Purpose == purpose;

    /// <summary>
    /// The same account with another purpose (plan 2 C24); identity and version are kept, so the ledger replaces the stored version. An
    /// archived account is refused with <see cref="AccountsErrorCodes.AccountArchived"/>. The same purpose returns the account itself.
    /// </summary>
    public Result<Account> SetPurpose(AccountPurpose purpose)
    {
        if (Status == AccountStatus.Archived)
        {
            return Result.Fail<Account>(AppError.BusinessRule(AccountsErrorCodes.AccountArchived));
        }

        return Purpose == purpose
            ? Result.Ok(this)
            : Result.Ok(new Account(Id, OwnerId, SchemaVersion, Version, CreatedAt, UpdatedAt, Name, Currency, Kind, Status, purpose));
    }

    private static bool NameTaken(string name, IEnumerable<Account> ownersAccounts, Guid? except)
    {
        ArgumentNullException.ThrowIfNull(ownersAccounts);
        return ownersAccounts.Any(account => account.Id != except && account.Status == AccountStatus.Active && SameName(account.Name, name));
    }

    private static void EnsureValidName(string? name)
    {
        if (!IsValidName(name))
        {
            throw new ArgumentException($"An account name has 1 to {MaxNameLength} characters, no surrounding white space and no control characters.", nameof(name));
        }
    }
}
