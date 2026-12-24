using FinTrack.Budget.Contracts.V1.Settings;
using Model = FinTrack.Budget.Domain.Settings;

namespace FinTrack.Budget.Application.Settings;

/// <summary>
/// Converts between the V1 contract's settings enum and the domain's, member by member: the two are separate on purpose (Contracts may
/// not reference Domain), and a new member must be mapped deliberately (an unmapped one throws, which is a bug).
/// </summary>
internal static class SettingsContractMapping
{
    public static Model.RemainderPolicy ToDomain(RemainderPolicy policy) => policy switch
    {
        RemainderPolicy.Ask => Model.RemainderPolicy.Ask,
        RemainderPolicy.ExtraDeposit => Model.RemainderPolicy.ExtraDeposit,
        RemainderPolicy.RepayLoan => Model.RemainderPolicy.RepayLoan,
        RemainderPolicy.Prepay => Model.RemainderPolicy.Prepay,
        _ => throw new ArgumentOutOfRangeException(nameof(policy), policy, "Unknown remainder policy."),
    };

    public static RemainderPolicy ToContract(Model.RemainderPolicy policy) => policy switch
    {
        Model.RemainderPolicy.Ask => RemainderPolicy.Ask,
        Model.RemainderPolicy.ExtraDeposit => RemainderPolicy.ExtraDeposit,
        Model.RemainderPolicy.RepayLoan => RemainderPolicy.RepayLoan,
        Model.RemainderPolicy.Prepay => RemainderPolicy.Prepay,
        _ => throw new ArgumentOutOfRangeException(nameof(policy), policy, "Unknown remainder policy."),
    };
}
