using System.Globalization;
using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Buckets;
using FinTrack.Web.Loans;
using FinTrack.Web.Plans;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Allocations;

/// <summary>What a line of an allocation pays.</summary>
public enum AllocationTargetKind
{
    /// <summary>A contribution plan: the money goes to its bucket, linked to the plan.</summary>
    Plan,

    /// <summary>A loan to repay.</summary>
    Loan,

    /// <summary>A bucket, as a one-time contribution.</summary>
    Bucket,

    /// <summary><c>Unallocated</c> of a currency.</summary>
    Unallocated,

    /// <summary>All open loans of a lender bucket, repaid in proportion (plan 2 C13); sent as one loan line per share.</summary>
    LoansOfBucket,
}

/// <summary>
/// One thing a line of an allocation can pay (plan 1b step 18): a plan, an open loan, a bucket or <c>Unallocated</c> of the payment's
/// currency. Named twice in one allocation is <c>allocation.duplicate_line</c>, so each has a stable <see cref="Key"/>.
/// </summary>
public sealed class AllocationTarget
{
    private AllocationTarget(string key, AllocationTargetKind kind, Currency currency)
    {
        Key = key;
        Kind = kind;
        Currency = currency;
    }

    /// <summary>A stable key for a choice list: <c>plan:&lt;id&gt;</c>, <c>loan:&lt;id&gt;</c>, <c>bucket:&lt;id&gt;</c> or <c>unallocated:&lt;code&gt;</c>.</summary>
    public string Key { get; }

    /// <summary>What the line pays.</summary>
    public AllocationTargetKind Kind { get; }

    /// <summary>The currency the target is paid in.</summary>
    public Currency Currency { get; }

    /// <summary>The plan, for a plan line.</summary>
    public PlanRow? Plan { get; private init; }

    /// <summary>The loan, for a loan line.</summary>
    public LoanRow? Loan { get; private init; }

    /// <summary>The bucket, for a one-time contribution.</summary>
    public BucketDto? Bucket { get; private init; }

    /// <summary>The lender, for a line to all loans of a bucket.</summary>
    public BucketDto? Lender { get; private init; }

    /// <summary>The open loans of the lender in the payment's currency, for a line to all loans of a bucket.</summary>
    public IReadOnlyList<LoanRow> LenderLoans { get; private init; } = [];

    /// <summary>The keys of the targets that cannot be in an allocation together with this one: a lender and each of its open loans.</summary>
    public IReadOnlySet<string> ConflictKeys { get; private init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The lender's ID, for a line to all loans of a bucket.</summary>
    public Guid? LoansOfBucketId => Lender?.Id;

    /// <summary>The plan's ID, for a plan line.</summary>
    public Guid? PlanId => Plan?.Plan.Id;

    /// <summary>The loan's ID, for a loan line.</summary>
    public Guid? LoanId => Loan?.Loan.Id;

    /// <summary>The bucket's ID, for a one-time contribution.</summary>
    public Guid? BucketId => Bucket?.Id;

    /// <summary>The currency of <c>Unallocated</c>, for a line to it.</summary>
    public Currency? UnallocatedCurrency => Kind == AllocationTargetKind.Unallocated ? Currency : null;

    /// <summary>The bucket that receives the money, whose limit a raise would change: a plan's bucket or the bucket itself; none for a loan or <c>Unallocated</c>.</summary>
    public Guid? ReceivingBucketId => Kind switch
    {
        AllocationTargetKind.Plan => Plan!.Plan.BucketId,
        AllocationTargetKind.Bucket => Bucket!.Id,
        _ => null,
    };

    /// <summary>The target for a plan.</summary>
    public static AllocationTarget ForPlan(PlanRow plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return new AllocationTarget(KeyOf(plan.Plan.Id, null, null, null), AllocationTargetKind.Plan, plan.Plan.Amount.Currency) { Plan = plan };
    }

    /// <summary>The target for a loan.</summary>
    public static AllocationTarget ForLoan(LoanRow loan)
    {
        ArgumentNullException.ThrowIfNull(loan);
        return new AllocationTarget(KeyOf(null, loan.Loan.Id, null, null), AllocationTargetKind.Loan, loan.Loan.Principal.Currency)
        {
            Loan = loan,
            ConflictKeys = new HashSet<string>(StringComparer.Ordinal) { LenderKey(loan.Loan.LenderBucketId) },
        };
    }

    /// <summary>The target for all open loans of <paramref name="lender"/> (<paramref name="loans"/>, in the lender's currency).</summary>
    public static AllocationTarget ForLender(BucketDto lender, IReadOnlyList<LoanRow> loans)
    {
        ArgumentNullException.ThrowIfNull(lender);
        ArgumentNullException.ThrowIfNull(loans);
        return new AllocationTarget(LenderKey(lender.Id), AllocationTargetKind.LoansOfBucket, lender.Currency)
        {
            Lender = lender,
            LenderLoans = loans,
            ConflictKeys = loans.Select(loan => KeyOf(null, loan.Loan.Id, null, null)).ToHashSet(StringComparer.Ordinal),
        };
    }

    /// <summary>The key of the target "all loans of the bucket <paramref name="lenderId"/>".</summary>
    public static string LenderKey(Guid lenderId) => $"lender:{lenderId:D}";

    /// <summary>The target for a bucket of the owner.</summary>
    public static AllocationTarget ForBucket(BucketDto bucket)
    {
        ArgumentNullException.ThrowIfNull(bucket);
        return new AllocationTarget(KeyOf(null, null, bucket.Id, null), AllocationTargetKind.Bucket, bucket.Currency) { Bucket = bucket };
    }

    /// <summary>The target <c>Unallocated</c> of <paramref name="currency"/>.</summary>
    public static AllocationTarget ForUnallocated(Currency currency)
    {
        ArgumentNullException.ThrowIfNull(currency);
        return new AllocationTarget(KeyOf(null, null, null, currency), AllocationTargetKind.Unallocated, currency);
    }

    /// <summary>The key of the one target an Api line names (exactly one of the five is set).</summary>
    public static string KeyOf(Guid? planId, Guid? loanId, Guid? bucketId, Currency? unallocated, Guid? loansOfBucketId = null)
    {
        if (loansOfBucketId is { } lender)
        {
            return LenderKey(lender);
        }

        if (planId is { } plan)
        {
            return $"plan:{plan:D}";
        }

        if (loanId is { } loan)
        {
            return $"loan:{loan:D}";
        }

        return bucketId is { } bucket ? $"bucket:{bucket:D}" : $"unallocated:{unallocated?.Code}";
    }

    /// <summary>The target in words: "Plan: Holiday: 500,00 PLN a month from ...", "Loan: ...", "One-time: Holiday (PLN)" or "Unallocated (PLN)".</summary>
    public string Describe(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);

        return Kind switch
        {
            AllocationTargetKind.Plan => localizer["Allocation.Target.Plan", Plan!.Describe(localizer, culture)],
            AllocationTargetKind.Loan => localizer["Allocation.Target.Loan", Loan!.Describe(localizer, culture)],
            AllocationTargetKind.Bucket => localizer["Allocation.Target.Bucket", BucketNames.Display(Bucket!, localizer), Currency.Code],
            AllocationTargetKind.LoansOfBucket => localizer["Allocation.Target.LoansOfBucket", BucketNames.Display(Lender!, localizer), Currency.Code],
            _ => BucketNames.Display(null, Currency, localizer),
        };
    }

    /// <summary>The key of the target an Api preview line names.</summary>
    internal static string KeyOf(AllocationPreviewLineDto line) => KeyOf(line.PlanId, line.LoanId, line.BucketId, line.Unallocated, line.LoansOfBucketId);
}
