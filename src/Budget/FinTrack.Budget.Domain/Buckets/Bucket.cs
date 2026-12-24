using System.Text;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Persistence;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FluentResults;

namespace FinTrack.Budget.Domain.Buckets;

/// <summary>
/// A bucket (ARCHITECTURE 4.1): a named pot of money in one currency. Its limit is not a field (it is replayed from the journal, 4.6);
/// home accounts, the target month and the priority are optional fields.
/// </summary>
/// <remarks>
/// <para>
/// Created with <see cref="Create"/> or <see cref="Unallocated"/>, changed with <see cref="Rename"/>,
/// <see cref="Archive"/>, <see cref="Unarchive"/>, <see cref="WithHomeAccounts"/>, <see cref="WithTargetMonth"/> and <see cref="WithPriority"/>; each
/// returns a new object. The constructor is private: the database mapping restores stored
/// buckets through it.
/// </para>
/// <para>
/// Names (plan 1a D15): 1 to <see cref="MaxNameLength"/> characters, no leading or trailing white
/// space and no control characters (<see cref="IsValidName"/>; input is checked before it reaches the
/// domain, so an invalid name here is a bug). A name is unique among the owner's active buckets,
/// compared without regard to case and Unicode form (<see cref="SameName"/>); an archived bucket frees
/// its name. The system bucket <c>Unallocated</c> has no name: the UI names it.
/// </para>
/// </remarks>
public sealed class Bucket : IMutableDocument
{
    /// <summary>The stored shape's version.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>The longest name.</summary>
    public const int MaxNameLength = 60;

    /// <summary>The best priority.</summary>
    public const int MinPriority = 1;

    /// <summary>The last priority.</summary>
    public const int MaxPriority = 99;

    // The mapping restores stored documents through this constructor; its parameter names match the properties.
    private Bucket(
        Guid id,
        OwnerId ownerId,
        int schemaVersion,
        long version,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        string? name,
        Currency currency,
        BucketKind kind,
        InvestmentProfile? profile,
        BucketStatus status,
        BucketSystemRole systemRole,
        IReadOnlyList<Guid>? homeAccountIds,
        YearMonth? targetMonth,
        int? priority)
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
        Profile = profile;
        Status = status;
        SystemRole = systemRole;
        HomeAccountIds = homeAccountIds ?? [];
        TargetMonth = targetMonth;
        Priority = priority;
    }

    /// <inheritdoc />
    public Guid Id { get; }

    /// <summary>The identifier as its own type.</summary>
    public BucketId BucketId => BucketId.From(Id);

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

    /// <summary>The name; <c>null</c> only for a system bucket.</summary>
    public string? Name { get; }

    /// <summary>Every amount in this bucket is in this currency.</summary>
    public Currency Currency { get; }

    /// <summary>Savings or investment.</summary>
    public BucketKind Kind { get; }

    /// <summary>The profile of an investment bucket; <c>null</c> for a savings bucket.</summary>
    public InvestmentProfile? Profile { get; }

    /// <summary>Active or archived.</summary>
    public BucketStatus Status { get; }

    /// <summary>Whether the system created and protects this bucket.</summary>
    public BucketSystemRole SystemRole { get; }

    /// <summary>
    /// The accounts of the Accounts context where this bucket's money is (plan 2 C24), in ascending order of ID, without duplicates; empty
    /// when none is named. Plain GUIDs: Domain does not reference <c>Accounts.Contracts</c>. A document field, not a replayed figure: it has no history.
    /// </summary>
    public IReadOnlyList<Guid> HomeAccountIds { get; }

    /// <summary>
    /// The month by which the bucket's goal is to be reached (plan 2 C16), or <c>null</c> without one. The goal's amount is the limit, so
    /// there is no second amount. A document field, not a replayed figure. It stays when the limit is removed or reached and when the
    /// bucket is renamed, archived or unarchived.
    /// </summary>
    public YearMonth? TargetMonth { get; }

    /// <summary>
    /// The bucket's priority for the allocation preview, <see cref="MinPriority"/> (first) to <see cref="MaxPriority"/> (plan 2 C14), or
    /// <c>null</c> without one. A document field that shapes only a proposal: no replayed figure reads it. Several buckets may share one.
    /// </summary>
    public int? Priority { get; }

    /// <summary>
    /// Whether the priority may be set or cleared (plan 2 C14): fails with <see cref="BudgetErrorCodes.BucketArchived"/> for an archived
    /// bucket. Every other bucket may have one, <c>Unallocated</c> and investment buckets included.
    /// </summary>
    public Result EnsureCanSetPriority() =>
        Status == BucketStatus.Archived
            ? Result.Fail(AppError.BusinessRule(BudgetErrorCodes.BucketArchived))
            : Result.Ok();

    /// <summary>
    /// The same bucket with this priority (<c>null</c> clears it); this very object when it is unchanged, so the caller writes nothing.
    /// Identity and version are kept. The caller has checked <see cref="EnsureCanSetPriority"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The priority is out of bounds (a bug: input is validated first).</exception>
    public Bucket WithPriority(int? priority)
    {
        if (priority is < MinPriority or > MaxPriority)
        {
            throw new ArgumentOutOfRangeException(nameof(priority), priority, $"A priority is {MinPriority} to {MaxPriority}.");
        }

        return priority == Priority
            ? this
            : new Bucket(Id, OwnerId, SchemaVersion, Version, CreatedAt, UpdatedAt, Name, Currency, Kind, Profile, Status, SystemRole, HomeAccountIds, TargetMonth, priority);
    }

    /// <summary>
    /// Whether the goal may be set to <paramref name="targetMonth"/> or cleared (<c>null</c>) (plan 2 C16): fails, in this order, with
    /// <see cref="BudgetErrorCodes.BucketArchived"/> and then, only when setting, with <see cref="BudgetErrorCodes.GoalMonthPast"/> (before
    /// <paramref name="currentMonth"/>) and <see cref="BudgetErrorCodes.GoalLimitRequired"/> (no limit in force today).
    /// </summary>
    public Result EnsureCanSetGoal(YearMonth? targetMonth, YearMonth currentMonth, bool hasLimit)
    {
        if (Status == BucketStatus.Archived)
        {
            return Result.Fail(AppError.BusinessRule(BudgetErrorCodes.BucketArchived));
        }

        if (targetMonth is not { } month)
        {
            return Result.Ok();
        }

        if (month < currentMonth)
        {
            return Result.Fail(AppError.BusinessRule(BudgetErrorCodes.GoalMonthPast));
        }

        return hasLimit ? Result.Ok() : Result.Fail(AppError.BusinessRule(BudgetErrorCodes.GoalLimitRequired));
    }

    /// <summary>
    /// The same bucket with this target month (<c>null</c> clears it); this very object when it is unchanged, so the caller writes
    /// nothing. Identity and version are kept. The caller has checked <see cref="EnsureCanSetGoal"/>.
    /// </summary>
    public Bucket WithTargetMonth(YearMonth? targetMonth) =>
        targetMonth == TargetMonth
            ? this
            : new Bucket(Id, OwnerId, SchemaVersion, Version, CreatedAt, UpdatedAt, Name, Currency, Kind, Profile, Status, SystemRole, HomeAccountIds, targetMonth, Priority);

    /// <summary>
    /// Whether this bucket may name home accounts (plan 2 C24): fails, in this order, with <see cref="BudgetErrorCodes.BucketArchived"/> and
    /// with <see cref="BudgetErrorCodes.BucketHomeAccountsNotAllowed"/> for an investment bucket (savings buckets and <c>Unallocated</c> are allowed).
    /// </summary>
    public Result EnsureCanHaveHomeAccounts()
    {
        if (Status == BucketStatus.Archived)
        {
            return Result.Fail(AppError.BusinessRule(BudgetErrorCodes.BucketArchived));
        }

        return Kind == BucketKind.Investment
            ? Result.Fail(AppError.BusinessRule(BudgetErrorCodes.BucketHomeAccountsNotAllowed))
            : Result.Ok();
    }

    /// <summary>
    /// The same bucket with these home accounts (a set: stored in ascending order of ID, so the order given and repeats do not matter); this
    /// very object when the set is unchanged, so the caller writes nothing. Identity and version are kept. The caller has checked
    /// <see cref="EnsureCanHaveHomeAccounts"/> and the accounts.
    /// </summary>
    public Bucket WithHomeAccounts(IEnumerable<Guid> accountIds)
    {
        ArgumentNullException.ThrowIfNull(accountIds);
        var set = accountIds.Distinct().Order().ToArray();
        return set.SequenceEqual(HomeAccountIds)
            ? this
            : new Bucket(Id, OwnerId, SchemaVersion, Version, CreatedAt, UpdatedAt, Name, Currency, Kind, Profile, Status, SystemRole, set, TargetMonth, Priority);
    }

    /// <summary>
    /// A new bucket of the user (version 0, not stored yet). Fails with
    /// <see cref="BudgetErrorCodes.BucketNameTaken"/> when an active bucket of
    /// <paramref name="ownersBuckets"/> has the same name.
    /// </summary>
    /// <exception cref="ArgumentException">The name is invalid, or the profile does not fit the kind (bugs: input is validated first).</exception>
    public static Result<Bucket> Create(
        BucketId id,
        OwnerId ownerId,
        string name,
        Currency currency,
        BucketKind kind,
        InvestmentProfile? profile,
        IEnumerable<Bucket> ownersBuckets)
    {
        ArgumentNullException.ThrowIfNull(currency);
        EnsureValidName(name);

        if ((kind == BucketKind.Investment) != (profile is not null))
        {
            throw new ArgumentException("An investment bucket has a profile; a savings bucket has none.", nameof(profile));
        }

        return NameTaken(name, ownersBuckets, except: null)
            ? Result.Fail<Bucket>(AppError.BusinessRule(BudgetErrorCodes.BucketNameTaken))
            : Result.Ok(new Bucket(id.Value, ownerId, CurrentSchemaVersion, version: 0, default, default, name, currency, kind, profile, BucketStatus.Active, BucketSystemRole.None, [], targetMonth: null, priority: null));
    }

    /// <summary>The system bucket <c>Unallocated</c> for <paramref name="currency"/> (version 0): savings, no name.</summary>
    public static Bucket Unallocated(BucketId id, OwnerId ownerId, Currency currency)
    {
        ArgumentNullException.ThrowIfNull(currency);
        return new Bucket(id.Value, ownerId, CurrentSchemaVersion, version: 0, default, default, name: null, currency, BucketKind.Savings, profile: null, BucketStatus.Active, BucketSystemRole.Unallocated, [], targetMonth: null, priority: null);
    }

    /// <summary>Whether <paramref name="name"/> may be a bucket's name (length, no surrounding white space, no control characters).</summary>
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
    /// The same bucket with a new name; identity and version are kept, so the ledger replaces the
    /// stored version. Fails with <see cref="BudgetErrorCodes.BucketSystemBucket"/>,
    /// <see cref="BudgetErrorCodes.BucketArchived"/> or <see cref="BudgetErrorCodes.BucketNameTaken"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The name is invalid (a bug: input is validated first).</exception>
    public Result<Bucket> Rename(string name, IEnumerable<Bucket> ownersBuckets)
    {
        EnsureValidName(name);

        if (SystemRole != BucketSystemRole.None)
        {
            return Result.Fail<Bucket>(AppError.BusinessRule(BudgetErrorCodes.BucketSystemBucket));
        }

        if (Status == BucketStatus.Archived)
        {
            return Result.Fail<Bucket>(AppError.BusinessRule(BudgetErrorCodes.BucketArchived));
        }

        return NameTaken(name, ownersBuckets, except: Id)
            ? Result.Fail<Bucket>(AppError.BusinessRule(BudgetErrorCodes.BucketNameTaken))
            : Result.Ok(new Bucket(Id, OwnerId, SchemaVersion, Version, CreatedAt, UpdatedAt, name, Currency, Kind, Profile, Status, SystemRole, HomeAccountIds, TargetMonth, Priority));
    }

    /// <summary>
    /// The same bucket, archived (ARCHITECTURE 4.1, invariant 8, plan 1b B17): it frees its name and accepts no new
    /// entries. Fails, in this order, with <see cref="BudgetErrorCodes.BucketSystemBucket"/> for a system bucket, with
    /// <see cref="BudgetErrorCodes.BucketHasOpenLoan"/> while it lends to an open loan, with
    /// <see cref="BudgetErrorCodes.BucketHasActivePlan"/> while one of its plans is active, and with
    /// <see cref="BudgetErrorCodes.BucketNotEmpty"/> while its <c>NetContributed</c> is not zero (<c>Available</c> alone
    /// would miss a lender whose money is all lent out). Identity and version are kept.
    /// </summary>
    /// <param name="balance">This bucket's balance, from the state builder.</param>
    /// <param name="lendsToAnOpenLoan">Whether the bucket is the lender of a loan that is open today, from the state builder.</param>
    /// <param name="hasActivePlan">Whether a plan of the bucket is active this month (it still accrues, or has money due), from the state builder.</param>
    /// <exception cref="ArgumentException">The balance is another bucket's (a bug).</exception>
    public Result<Bucket> Archive(BucketBalance balance, bool lendsToAnOpenLoan, bool hasActivePlan)
    {
        ArgumentNullException.ThrowIfNull(balance);
        if (balance.BucketId != BucketId)
        {
            throw new ArgumentException("The balance belongs to another bucket.", nameof(balance));
        }

        if (SystemRole != BucketSystemRole.None)
        {
            return Result.Fail<Bucket>(AppError.BusinessRule(BudgetErrorCodes.BucketSystemBucket));
        }

        if (lendsToAnOpenLoan)
        {
            return Result.Fail<Bucket>(AppError.BusinessRule(BudgetErrorCodes.BucketHasOpenLoan));
        }

        if (hasActivePlan)
        {
            return Result.Fail<Bucket>(AppError.BusinessRule(BudgetErrorCodes.BucketHasActivePlan));
        }

        return balance.NetContributed.Amount != 0m
            ? Result.Fail<Bucket>(AppError.BusinessRule(BudgetErrorCodes.BucketNotEmpty))
            : Result.Ok(new Bucket(Id, OwnerId, SchemaVersion, Version, CreatedAt, UpdatedAt, Name, Currency, Kind, Profile, BucketStatus.Archived, SystemRole, HomeAccountIds, TargetMonth, Priority));
    }

    /// <summary>
    /// The same bucket, active again (ARCHITECTURE 4.1, plan 1b B23), with its identity, name and history. An
    /// archived bucket is always empty, lends to no open loan and has no active plan, and nothing was written to
    /// it while archived, so no replayed figure changes. Fails with <see cref="BudgetErrorCodes.BucketSystemBucket"/>
    /// for a system bucket (never archived) and with <see cref="BudgetErrorCodes.BucketNameTaken"/> when an active
    /// bucket of <paramref name="ownersBuckets"/> now has its name (archiving freed it). An active bucket is
    /// returned unchanged. Identity and version are kept.
    /// </summary>
    public Result<Bucket> Unarchive(IEnumerable<Bucket> ownersBuckets)
    {
        if (SystemRole != BucketSystemRole.None)
        {
            return Result.Fail<Bucket>(AppError.BusinessRule(BudgetErrorCodes.BucketSystemBucket));
        }

        if (Status == BucketStatus.Active)
        {
            return Result.Ok(this);
        }

        return NameTaken(Name!, ownersBuckets, except: Id)
            ? Result.Fail<Bucket>(AppError.BusinessRule(BudgetErrorCodes.BucketNameTaken))
            : Result.Ok(new Bucket(Id, OwnerId, SchemaVersion, Version, CreatedAt, UpdatedAt, Name, Currency, Kind, Profile, BucketStatus.Active, SystemRole, HomeAccountIds, TargetMonth, Priority));
    }

    /// <summary>
    /// Whether this bucket is exactly what <see cref="Create"/> would make from these values; a repeated
    /// create with the same ID is then harmless (invariant 13). The name is compared exactly.
    /// </summary>
    public bool HasDefinition(string name, Currency currency, BucketKind kind, InvestmentProfile? profile) =>
        string.Equals(Name, name, StringComparison.Ordinal)
        && Currency == currency
        && Kind == kind
        && Profile == profile;

    private static bool NameTaken(string name, IEnumerable<Bucket> ownersBuckets, Guid? except)
    {
        ArgumentNullException.ThrowIfNull(ownersBuckets);
        return ownersBuckets.Any(bucket => bucket.Id != except && bucket.Status == BucketStatus.Active && SameName(bucket.Name, name));
    }

    private static void EnsureValidName(string? name)
    {
        if (!IsValidName(name))
        {
            throw new ArgumentException($"A bucket name has 1 to {MaxNameLength} characters, no surrounding white space and no control characters.", nameof(name));
        }
    }
}
