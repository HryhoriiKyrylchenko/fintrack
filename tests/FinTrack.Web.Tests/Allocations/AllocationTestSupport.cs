using System.Globalization;
using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Loans;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Allocations;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;
using PlanSupport = FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Allocations;

/// <summary>Invented buckets, plans, loans and previews for the allocation tests (plan 1b step 18).</summary>
internal static class AllocationTestSupport
{
    public static readonly DateOnly Today = PlanSupport.Today;

    public static readonly BucketDto Cushion = PlanSupport.Bucket("Cushion", Currency.Pln);
    public static readonly BucketDto Car = PlanSupport.Bucket("Car", Currency.Pln);
    public static readonly BucketDto Trip = PlanSupport.Bucket("Trip", Currency.Eur);
    public static readonly BucketDto Stocks = PlanSupport.Bucket("Stocks", Currency.Pln) with { Kind = BucketKind.Investment, Profile = InvestmentProfile.RealValueAssets };
    public static readonly BucketDto Old = PlanSupport.Bucket("Old", Currency.Pln) with { Status = BucketStatus.Archived };
    public static readonly BucketDto UnallocatedPln = PlanSupport.Bucket(null, Currency.Pln) with { SystemRole = BucketSystemRole.Unallocated };

    public static readonly IReadOnlyList<BucketDto> AllBuckets = [Cushion, Car, Trip, Stocks, Old, UnallocatedPln];

    public static readonly PlanDto CarPlan = PlanSupport.Plan(Car, amount: 500m, dueNow: 700m);
    public static readonly PlanDto CushionPlan = PlanSupport.Plan(Cushion, amount: 100m, dueNow: 100m);
    public static readonly PlanDto TripPlan = PlanSupport.Plan(Trip, amount: 50m, dueNow: 50m);
    public static readonly PlanDto OldPlan = PlanSupport.Plan(Old, amount: 10m, dueNow: 10m);

    public static readonly LoanDto CushionLoan = Loan(Cushion, Car, 1100m, 100m, LoanStatus.Open);
    public static readonly LoanDto CarLoan = Loan(Car, null, 400m, 0m, LoanStatus.Open);
    public static readonly LoanDto ClosedLoan = Loan(Cushion, null, 50m, 50m, LoanStatus.Closed);

    public static readonly IReadOnlyList<PlanDto> AllPlans = [CarPlan, CushionPlan, TripPlan, OldPlan];
    public static readonly IReadOnlyList<LoanDto> AllLoans = [CushionLoan, CarLoan, ClosedLoan];

    public static readonly CultureInfo English = PlanSupport.English;

    public static readonly CultureInfo Polish = PlanSupport.Polish;

    public static IStringLocalizer<SharedResource> L => PlanSupport.L;

    public static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    public static Money Eur(decimal amount) => Money.From(amount, Currency.Eur);

    public static LoanDto Loan(BucketDto lender, BucketDto? to, decimal principal, decimal repaid, LoanStatus status) =>
        new(Guid.CreateVersion7(), lender.Id, to?.Id, Money.From(principal, lender.Currency), Today.AddDays(-10), Money.From(repaid, lender.Currency),
            Money.From(principal - repaid, lender.Currency), status, status == LoanStatus.Closed ? Today.AddDays(-1) : null, null);

    /// <summary>The overview's summary of a bucket: what it holds, optionally under a limit.</summary>
    public static BucketSummaryDto Summary(BucketDto bucket, decimal available, decimal netContributed, decimal? limit = null) =>
        new(bucket.Id, bucket.Name, bucket.Currency, bucket.Kind, null, bucket.SystemRole,
            Money.From(available, bucket.Currency), Money.From(netContributed, bucket.Currency), Money.Zero(bucket.Currency), 0,
            limit is { } value ? Money.From(value, bucket.Currency) : null, limit is { } cap && netContributed >= cap)
        {
            DueByPlans = Money.Zero(bucket.Currency),
            Shortfall = Money.Zero(bucket.Currency),
        };

    /// <summary>The overview's buckets: a user bucket each, and <c>Unallocated (PLN)</c> holding <paramref name="unallocated"/>.</summary>
    public static IReadOnlyList<BucketSummaryDto> OverviewBuckets(decimal unallocated = 300m) =>
        [Summary(Cushion, 9000m, 10000m), Summary(Car, 1000m, 1000m), Summary(UnallocatedPln, unallocated, unallocated)];

    public static AllocationFormModel Model(
        IReadOnlyList<BucketSummaryDto>? overview = null,
        IReadOnlyList<PlanDto>? plans = null,
        IReadOnlyList<LoanDto>? loans = null,
        CultureInfo? culture = null) =>
        AllocationFormModel.Create(AllBuckets, overview ?? OverviewBuckets(), plans ?? AllPlans, loans ?? AllLoans, Currency.Pln, Today, culture ?? Polish);

    /// <summary>A model for new money from outside in PLN with the lines <c>(targetKey, amountText)</c>.</summary>
    public static AllocationFormModel Outside(string amount, params (string Key, string Amount)[] lines)
    {
        var model = Model();
        model.SourceKey = AllocationFormModel.OutsideKey;
        model.AmountText = amount;
        Fill(model, lines);
        return model;
    }

    public static void Fill(AllocationFormModel model, params (string Key, string Amount)[] lines)
    {
        while (model.Lines.Count < lines.Length)
        {
            model.AddLine();
        }

        for (var index = 0; index < lines.Length; index++)
        {
            model.Lines[index].TargetKey = lines[index].Key;
            model.Lines[index].AmountText = lines[index].Amount;
        }
    }

    public static string PlanKey(PlanDto plan) => $"plan:{plan.Id:D}";

    public static string LoanKey(LoanDto loan) => $"loan:{loan.Id:D}";

    public static string BucketKey(BucketDto bucket) => $"bucket:{bucket.Id:D}";

    public const string UnallocatedKey = "unallocated:PLN";

    /// <summary>The Api's line for one asked line of the draft: proposed <paramref name="proposed"/> (the request unless given), capped by <paramref name="cap"/>.</summary>
    public static AllocationPreviewLineDto Line(AllocationLineDraft asked, decimal? proposed = null, AllocationCap? cap = null) =>
        new(asked.Target.PlanId, asked.Target.LoanId, asked.Target.BucketId, asked.Target.UnallocatedCurrency, asked.Amount,
            Money.From(proposed ?? asked.Amount.Amount, asked.Amount.Currency), cap);

    public static AllocationPreviewDto Answer(Money amount, Money remainder, params AllocationPreviewLineDto[] lines) => new(amount, lines, remainder);

    /// <summary>The preview of <paramref name="draft"/> as the Api would answer it with the proposals <c>(proposed, cap)</c> per line.</summary>
    public static AllocationPreview PreviewOf(AllocationDraft draft, decimal remainder, params (decimal? Proposed, AllocationCap? Cap)[] proposals)
    {
        var lines = draft.Lines.Select((line, index) => Line(line, proposals[index].Proposed, proposals[index].Cap)).ToArray();
        return AllocationPreview.From(draft, Answer(draft.Amount, Money.From(remainder, draft.Amount.Currency), lines))!;
    }

    public static Money Of(Currency currency, decimal amount) => Money.From(amount, currency);
}
