// Copy of FinTrack.Budget.Domain.Tests.Accounts.StoredAccounts; step 17 deletes the Budget original.
using System.Reflection;
using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Tests.Common;

namespace FinTrack.Accounts.Domain.Tests.Accounts;

/// <summary>Builds accounts as the database returns them, through the private constructor, as the mapping does. Tests only.</summary>
internal static class StoredAccounts
{
    public static Account Restore(
        AccountId id,
        OwnerId ownerId,
        string name,
        Currency currency,
        AccountKind kind,
        AccountStatus status,
        long version = 1)
    {
        var constructor = typeof(Account).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        return (Account)constructor.Invoke(
        [
            id.Value, ownerId, Account.CurrentSchemaVersion, version, FakeClock.DefaultStart, FakeClock.DefaultStart,
            name, currency, kind, status,
        ]);
    }
}
