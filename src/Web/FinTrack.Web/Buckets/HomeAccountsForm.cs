using FinTrack.Accounts.Contracts.V1;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Web.Api;

namespace FinTrack.Web.Buckets;

/// <summary>
/// The values of the "Home accounts" dialog (plan 2 C24): the accounts where a bucket's money is. The active accounts in the bucket's
/// currency are offered, at most <see cref="MaxAccounts"/> can be selected, and an empty selection clears them. A home account that
/// was archived later is listed apart and left out of the request, since the server refuses it: saving removes it.
/// </summary>
public sealed class HomeAccountsForm
{
    /// <summary>The most home accounts one bucket can have, as the server allows.</summary>
    public const int MaxAccounts = 10;

    private readonly HashSet<Guid> selected;
    private bool outcomeUnknown;

    /// <summary>A form for <paramref name="bucket"/> over the owner's <paramref name="accounts"/>, archived ones included.</summary>
    public HomeAccountsForm(BucketDto bucket, IReadOnlyList<AccountDto> accounts)
    {
        ArgumentNullException.ThrowIfNull(bucket);
        ArgumentNullException.ThrowIfNull(accounts);

        Bucket = bucket;
        Choices = [.. accounts.Where(account => account.Status == AccountStatus.Active && account.Currency == bucket.Currency)];
        ArchivedHomes = [.. accounts.Where(account => account.Status == AccountStatus.Archived && bucket.HomeAccountIds.Contains(account.Id))];
        selected = [.. Choices.Select(account => account.Id).Where(bucket.HomeAccountIds.Contains)];
    }

    /// <summary>The bucket.</summary>
    public BucketDto Bucket { get; }

    /// <summary>The accounts that can be selected, in the Api's order.</summary>
    public IReadOnlyList<AccountDto> Choices { get; }

    /// <summary>The bucket's home accounts that are archived now: saving removes them.</summary>
    public IReadOnlyList<AccountDto> ArchivedHomes { get; }

    /// <summary>Whether no further account can be selected.</summary>
    public bool IsFull => selected.Count >= MaxAccounts;

    /// <summary>
    /// Whether saving can change the bucket's set. After a failed save the saved set is unknown (the answer may be lost after the write), so
    /// any selection can be sent again, also the one the dialog opened with; the server ignores an unchanged set.
    /// </summary>
    public bool CanSubmit => outcomeUnknown || !selected.SetEquals(Bucket.HomeAccountIds);

    /// <summary>Whether a save was sent, so the list may be out of date even when the dialog is cancelled.</summary>
    public bool SentAnything { get; private set; }

    /// <summary>Whether the account is selected.</summary>
    public bool IsSelected(Guid accountId) => selected.Contains(accountId);

    /// <summary>Whether the account's box can be changed: a selected one always, another while fewer than the maximum are selected.</summary>
    public bool CanSelect(Guid accountId) => IsSelected(accountId) || !IsFull;

    /// <summary>Selects or unselects an offered account; beyond the maximum nothing is added.</summary>
    public void Select(Guid accountId, bool value)
    {
        if (!value)
        {
            selected.Remove(accountId);
        }
        else if (CanSelect(accountId) && Choices.Any(account => account.Id == accountId))
        {
            selected.Add(accountId);
        }
    }

    /// <summary>The request to send: the selected accounts, in the order they are offered.</summary>
    public SetBucketHomeAccountsRequest ToRequest() => new([.. Choices.Select(account => account.Id).Where(selected.Contains)]);

    /// <summary>Sends the selection.</summary>
    public async Task<ApiResult> SendAsync(BucketsClient client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        SentAnything = true;
        outcomeUnknown = true;
        var result = await client.SetHomeAccountsAsync(Bucket.Id, ToRequest(), cancellationToken).ConfigureAwait(false);
        outcomeUnknown = !result.IsSuccess;
        return result;
    }
}
