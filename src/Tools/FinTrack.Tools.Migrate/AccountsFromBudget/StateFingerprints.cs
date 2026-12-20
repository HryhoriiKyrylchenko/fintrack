using FinTrack.Accounts.Domain.Journal;
using FinTrack.Accounts.Domain.State;
using FinTrack.Budget.Domain.State;

namespace FinTrack.Tools.Migrate.AccountsFromBudget;

/// <summary>
/// Each context's state, derived by its own state builder (<see cref="BudgetState.Replay"/>, <see cref="AccountsState.Replay"/>) and
/// written out as lines, so the proof (plan 2 C23 (1)) compares before and after without arithmetic of its own. The lines hold amounts:
/// they are compared, never printed (2.7).
/// </summary>
internal static class StateFingerprints
{
    /// <summary>Budget's state for <paramref name="today"/>: every bucket's figures, every loan and every plan with its standing.</summary>
    public static IReadOnlyList<string> OfBudget(BudgetDocuments documents, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(documents);

        // Balances follow the order of the buckets given; the order of the read must not matter.
        var state = BudgetState.Replay(documents.Buckets.OrderBy(bucket => bucket.Id), documents.Journal, today);
        var lines = new List<string> { $"today {state.Today:yyyy-MM-dd}" };

        lines.AddRange(state.Balances.Select(balance => $"balance {balance} available {balance.Available}"));

        foreach (var loan in state.Loans)
        {
            lines.Add($"loan {loan}");
            lines.AddRange(loan.RepaymentPlan.Select(version => $"  repayment version {version}"));
            lines.Add($"  repayment standing {state.RepaymentStandingOf(loan)}");
        }

        foreach (var plan in state.Plans)
        {
            lines.Add($"plan {plan}");
            lines.AddRange(plan.Versions.Select(version => $"  version {version}"));
            lines.AddRange(plan.Pauses.Select(pause => $"  pause {pause}"));
            lines.AddRange(plan.Waivers.Select(waiver => $"  waiver {waiver}"));
            lines.AddRange(plan.Contributions.Select(contribution => $"  contribution {contribution}"));
            if (plan.Cap is { } cap)
            {
                lines.AddRange(cap.Limits.Select(limit => $"  cap limit {limit}"));
                lines.AddRange(cap.NetContributed.Select(point => $"  cap net contributed {point}"));
            }

            var standing = state.StandingOf(plan);
            lines.Add($"  standing {standing}");
            lines.AddRange(standing.Periods.Select(period => $"    period {period}"));
        }

        lines.AddRange(state.LimitBreaches.Select(breach => $"limit breach {breach}"));
        lines.Add($"first overdraft {state.FirstOverdraft}");
        lines.Add($"first over-repayment {state.FirstOverRepayment}");
        return lines;
    }

    /// <summary>
    /// Every account's balance (14.2) on every day it has an observation (reversed ones included, so a reversal shows) and its latest
    /// (<see cref="DateOnly.MaxValue"/>).
    /// </summary>
    public static IReadOnlyList<string> OfAccounts(AccountsDocuments documents)
    {
        ArgumentNullException.ThrowIfNull(documents);

        var state = AccountsState.Replay(documents.Journal);
        var observations = documents.Journal.OfType<BalanceObserved>().ToList();
        var lines = new List<string>();

        foreach (var account in documents.Accounts.OrderBy(account => account.Id))
        {
            lines.Add($"account {account.Id} {account.Currency.Code} {account.Kind} {account.Status}");
            var days = observations.Where(observed => observed.AccountId == account.AccountId).Select(observed => observed.OccurredOn).Distinct().Order();
            foreach (var day in days.Append(DateOnly.MaxValue))
            {
                lines.Add($"  on {day:yyyy-MM-dd} {Describe(state.AccountBalanceOn(account.AccountId, day))}");
            }
        }

        return lines;
    }

    private static string Describe(ObservedBalance? balance) =>
        balance is null ? "none" : $"{balance.Balance} observed {balance.ObservedOn:yyyy-MM-dd}";
}
