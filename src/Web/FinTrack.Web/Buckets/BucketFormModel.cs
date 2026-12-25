using System.Globalization;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Api;

namespace FinTrack.Web.Buckets;

/// <summary>
/// The values of the create and edit dialog. The name rules are the server's (ARCHITECTURE 4.1: 1 to 60
/// characters, no surrounding white space, no control characters), checked here so the owner sees the reason
/// before sending; a name is never trimmed or corrected. Uniqueness is the server's to judge
/// (<c>bucket.name_taken</c>), because it compares without case and Unicode form against every active bucket. The priority (plan 2
/// C14) is optional; it is a second request, sent only when it changed. <c>Unallocated</c> cannot be renamed: its dialog has the
/// priority only.
/// </summary>
/// <remarks>
/// A new bucket gets its version 7 ID when the form opens, and every submit of that form sends it: a double
/// click or a retry after a lost answer creates one bucket (invariant 13).
/// </remarks>
public sealed class BucketFormModel
{
    /// <summary>Resource key: the name is empty or only spaces.</summary>
    public const string NameRequired = "Buckets.Name.Required";

    /// <summary>Resource key: the name is longer than <see cref="MaxNameLength"/>.</summary>
    public const string NameTooLong = "Buckets.Name.TooLong";

    /// <summary>Resource key: the name starts or ends with a space.</summary>
    public const string NameSpaces = "Buckets.Name.Spaces";

    /// <summary>Resource key: the name has a tab, a line break or another control character.</summary>
    public const string NameControlCharacters = "Buckets.Name.ControlCharacters";

    /// <summary>Resource key: an investment bucket has no profile chosen.</summary>
    public const string ProfileRequired = "Buckets.Profile.Required";

    /// <summary>Resource key: the priority is not empty and not a whole number from 1 to 99.</summary>
    public const string PriorityInvalid = "Buckets.Priority.Invalid";

    /// <summary>The longest name, as the server allows it.</summary>
    public const int MaxNameLength = 60;

    private const int MinPriority = 1;
    private const int MaxPriority = 99;

    private readonly bool isSystem;
    private string? currentName;
    private int? currentPriority;
    private bool nameUnknown;
    private bool priorityUnknown;

    private BucketFormModel(
        Guid id, string name, Currency currency, BucketKind kind, InvestmentProfile? profile, string? currentName, bool isSystem = false, int? priority = null)
    {
        this.isSystem = isSystem;
        currentPriority = priority;
        PriorityText = priority?.ToString(CultureInfo.InvariantCulture);
        Id = id;
        Name = name;
        Currency = currency;
        Kind = kind;
        Profile = profile;
        this.currentName = currentName;
    }

    /// <summary>The currencies a bucket can have in phase 1a.</summary>
    public static IReadOnlyList<Currency> Currencies { get; } = [Currency.Pln, Currency.Eur, Currency.Usd];

    /// <summary>The new bucket's ID, or the bucket being edited.</summary>
    public Guid Id { get; }

    /// <summary>
    /// Whether the bucket exists (an edit, or a new bucket that was created while its priority was refused): only the name and the
    /// priority can change then.
    /// </summary>
    public bool IsEdit => currentName is not null;

    /// <summary>Whether the name can be changed: not for <c>Unallocated</c>.</summary>
    public bool CanChangeName => !isSystem;

    /// <summary>The name as typed.</summary>
    public string Name { get; set; }

    /// <summary>The currency of a new bucket.</summary>
    public Currency Currency { get; set; }

    /// <summary>Savings or investment.</summary>
    public BucketKind Kind { get; set; }

    /// <summary>The profile of an investment bucket; ignored for a savings bucket.</summary>
    public InvestmentProfile? Profile { get; set; }

    /// <summary>The priority as typed; empty is none.</summary>
    public string? PriorityText { get; set; }

    /// <summary>Whether a write was sent, so the list may be out of date even when the dialog is cancelled.</summary>
    public bool SentAnything { get; private set; }

    /// <summary>The name once this form created or renamed the bucket, or <c>null</c>.</summary>
    public string? SavedName { get; private set; }

    /// <summary>Whether this form created the bucket.</summary>
    public bool CreatedHere { get; private set; }

    /// <summary>Whether the bucket was created or renamed and then the priority could not be confirmed: the dialog tells the owner so.</summary>
    public bool SavedWithoutPriority { get; private set; }

    /// <summary>The resource key of what is wrong with the name, or <c>null</c>; always <c>null</c> when it cannot be changed.</summary>
    public string? NameError => !CanChangeName ? null : Name switch
    {
        null or { Length: 0 } => NameRequired,
        _ when string.IsNullOrWhiteSpace(Name) => NameRequired,
        { Length: > MaxNameLength } => NameTooLong,
        _ when char.IsWhiteSpace(Name[0]) || char.IsWhiteSpace(Name[^1]) => NameSpaces,
        _ when Name.Any(char.IsControl) => NameControlCharacters,
        _ => null,
    };

    /// <summary>The resource key of what is wrong with the profile, or <c>null</c>.</summary>
    public string? ProfileError => !IsEdit && Kind == BucketKind.Investment && Profile is null ? ProfileRequired : null;

    /// <summary>The resource key of what is wrong with the priority, or <c>null</c>.</summary>
    public string? PriorityError => !string.IsNullOrEmpty(PriorityText) && ParsedPriority is null ? PriorityInvalid : null;

    // Digits only, never trimmed or rounded; null for empty and for anything that is not 1 to 99.
    private int? ParsedPriority =>
        int.TryParse(PriorityText, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value is >= MinPriority and <= MaxPriority
            ? value
            : null;

    // After a failed call the saved value is unknown (the answer may be lost after the write), so it is sent again.
    private bool NameChanged => CanChangeName && (nameUnknown || !string.Equals(Name, currentName, StringComparison.Ordinal));

    private bool PriorityChanged => priorityUnknown || ParsedPriority != currentPriority;

    /// <summary>Whether the values can be sent: valid, and for an edit, with another name or priority than the bucket has.</summary>
    public bool CanSubmit =>
        NameError is null
        && ProfileError is null
        && PriorityError is null
        && (!IsEdit || NameChanged || PriorityChanged);

    /// <summary>A form for a new bucket in <paramref name="reportingCurrency"/>, with a new client ID.</summary>
    public static BucketFormModel ForCreate(Currency reportingCurrency)
    {
        ArgumentNullException.ThrowIfNull(reportingCurrency);
        return new BucketFormModel(Guid.CreateVersion7(), string.Empty, reportingCurrency, BucketKind.Savings, profile: null, currentName: null);
    }

    /// <summary>A form that edits <paramref name="bucket"/>; for a system bucket only the priority.</summary>
    public static BucketFormModel ForEdit(BucketDto bucket)
    {
        ArgumentNullException.ThrowIfNull(bucket);

        var system = bucket.SystemRole != BucketSystemRole.None;
        var name = system ? string.Empty : bucket.Name ?? string.Empty;
        return new BucketFormModel(bucket.Id, name, bucket.Currency, bucket.Kind, bucket.Profile, name, system, bucket.Priority);
    }

    /// <summary>The request that creates the bucket.</summary>
    public CreateBucketRequest ToCreateRequest() =>
        new(Id, Name, Currency, Kind, Kind == BucketKind.Investment ? Profile : null);

    /// <summary>The request that renames the bucket.</summary>
    public RenameBucketRequest ToRenameRequest() => new(Name);

    /// <summary>The request that sets or clears the priority.</summary>
    public SetBucketPriorityRequest ToPriorityRequest() => new(ParsedPriority);

    /// <summary>
    /// Creates the bucket or saves what changed: the bucket or its name first, then the priority. A failure of the second call leaves
    /// the first saved, and another save sends only what is still missing, for the same bucket ID. A value whose call failed is sent
    /// again even when it was changed back.
    /// </summary>
    /// <exception cref="InvalidOperationException">A value is invalid (a bug: the dialog submits only a valid form).</exception>
    public async Task<ApiResult> SaveAsync(BucketsClient client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        if (NameError is not null || ProfileError is not null || PriorityError is not null)
        {
            throw new InvalidOperationException("The form has an invalid value.");
        }

        SentAnything = true;
        SavedWithoutPriority = false;
        if (!IsEdit)
        {
            var created = await client.CreateAsync(ToCreateRequest(), cancellationToken).ConfigureAwait(false);
            if (!created.IsSuccess)
            {
                return created;
            }

            CreatedHere = true;
            currentName = SavedName = Name;
        }
        else if (NameChanged)
        {
            var renamed = await client.RenameAsync(Id, ToRenameRequest(), cancellationToken).ConfigureAwait(false);
            nameUnknown = !renamed.IsSuccess;
            if (nameUnknown)
            {
                return renamed;
            }

            currentName = SavedName = Name;
        }

        if (PriorityChanged)
        {
            var set = await client.SetPriorityAsync(Id, ToPriorityRequest(), cancellationToken).ConfigureAwait(false);
            priorityUnknown = !set.IsSuccess;
            if (priorityUnknown)
            {
                SavedWithoutPriority = SavedName is not null;
                return set;
            }

            currentPriority = ParsedPriority;
        }

        return ApiResult.Success;
    }
}
