using System.Text;
using FinTrack.Budget.Domain.Accounts;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.State;

namespace FinTrack.Budget.Application.Tests.Histories;

/// <summary>
/// Everything observable of a <see cref="BudgetState"/> as one text, so that two states can be compared in one assertion with a readable
/// difference: balances, loans with their repayment plans, plans (definitions, pauses, waivers, contributions, standing in the state's
/// current month), each bucket's limit and <c>NetContributed</c> histories and the day its limit has been reached since, limit breaches,
/// the first overdraft and over-repayment, each account's balance on a day, and today. The same helper exists in the Domain tests (the two test projects do not reference each other).
/// </summary>
internal static class StateView
{
    public static string Describe(BudgetState state, IEnumerable<Bucket> buckets, IEnumerable<AccountId> accounts, DateOnly day)
    {
        var text = new StringBuilder();
        void Line(FormattableString line) => text.AppendLine(FormattableString.Invariant(line));

        Line($"today {state.Today:O}, current month {state.CurrentMonth}");
        foreach (var balance in state.Balances)
        {
            Line($"balance {balance}");
        }

        foreach (var loan in state.Loans)
        {
            Line($"loan {loan.LoanId} lender {loan.LenderBucketId} to {loan.ToBucketId} principal {loan.Principal} on {loan.BorrowedOn:O} repaid {loan.Repaid} closed {loan.ClosedOn:O} outstanding {loan.Outstanding} status {loan.Status}");
            foreach (var version in loan.RepaymentPlan)
            {
                Line($"  repayment plan from {version.From}: {version.Amount}");
            }
        }

        foreach (var plan in state.Plans)
        {
            Line($"plan {plan.PlanId} bucket {plan.BucketId} from {plan.ValidFrom} to {plan.ValidTo} created {plan.CreatedOn:O} contributed {plan.Contributed} capped {plan.Cap is not null}");
            foreach (var version in plan.Versions)
            {
                Line($"  version {version.EntryId} from {version.From}: {version.Amount}");
            }

            foreach (var pause in plan.Pauses)
            {
                Line($"  pause {pause.PauseId} {pause.From}..{pause.To} {pause.Mode}");
            }

            foreach (var waiver in plan.Waivers)
            {
                Line($"  waiver {waiver.Month}: {waiver.Amount}");
            }

            foreach (var contribution in plan.Contributions)
            {
                Line($"  contribution {contribution.OccurredOn:O}: {contribution.Amount}");
            }

            var standing = state.StandingOf(plan);
            Line($"  standing {standing.CurrentMonth} accrued {standing.Accrued} credit {standing.Credit} waived {standing.Waived} due {standing.DueNow} shortfall {standing.Shortfall} prepaid {standing.Prepaid} {standing.Status} active {standing.IsActive} end {standing.EffectiveEnd}");
            foreach (var period in standing.Periods)
            {
                Line($"    period {period.Month} accrued {period.Accrued} settled {period.Settled} paused {period.Paused} capped {period.CappedByLimit}");
            }
        }

        foreach (var bucket in buckets)
        {
            foreach (var limit in state.LimitsOf(bucket.BucketId))
            {
                Line($"limit {bucket.BucketId} from {limit.From:O}: {limit.Limit}");
            }

            foreach (var point in state.NetContributedOf(bucket.BucketId))
            {
                Line($"net contributed {bucket.BucketId} on {point.On:O}: {point.NetContributed}");
            }

            Line($"limit reached since {bucket.BucketId}: {state.LimitReachedSince(bucket.BucketId):O}");
        }

        foreach (var breach in state.LimitBreaches)
        {
            Line($"breach {breach}");
        }

        Line($"first overdraft {state.FirstOverdraft}");
        Line($"first over-repayment {state.FirstOverRepayment}");
        foreach (var account in accounts)
        {
            Line($"account {account} on {day:O}: {state.AccountBalanceOn(account, day)}");
        }

        return text.ToString();
    }
}
