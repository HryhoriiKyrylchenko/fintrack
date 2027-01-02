using System.Globalization;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Buckets;
using FinTrack.Web.Formatting;
using FinTrack.Web.Resources;
using FinTrack.Web.Theme;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Reports;

/// <summary>One slice of the donut.</summary>
/// <param name="Name">The bucket's name, "Unallocated" or "Other".</param>
/// <param name="Colour">Its category colour or grey.</param>
/// <param name="Amount">The amount in the reporting currency.</param>
/// <param name="Share">The share as a decimal fraction of the total.</param>
public sealed record AllocationSlice(string Name, string Colour, Money Amount, decimal Share);

/// <summary>One bucket's row of the allocation table.</summary>
/// <param name="Name">The bucket as every screen names it.</param>
/// <param name="Colour">Its category colour or grey.</param>
/// <param name="Own">What it holds, in its own currency.</param>
/// <param name="Converted">That in the reporting currency; <c>null</c> when the Api gives none.</param>
/// <param name="RateDate">The day of the rate used, if one was.</param>
/// <param name="Share">The share, or <c>null</c> without one.</param>
public sealed record AllocationRow(string Name, string Colour, Money Own, Money? Converted, DateOnly? RateDate, decimal? Share);

/// <summary>
/// The allocation between buckets as the page shows it (plan 2 step 24, C11). Amounts, conversions and shares are the Api's
/// (<see cref="AllocationSharesDto"/>). The one sum made here is that of a grouped slice ("Unallocated" of several currencies, or
/// "Other"), in decimals.
/// </summary>
public sealed class AllocationView
{
    private readonly CategoryColours colours;

    /// <summary>The view of <paramref name="report"/>.</summary>
    public AllocationView(AllocationSharesDto report)
    {
        ArgumentNullException.ThrowIfNull(report);
        Report = report;
        colours = CategoryColours.OfActive(report.Buckets.Select(bucket => (bucket.BucketId, bucket.SystemRole)));
    }

    /// <summary>The Api's report.</summary>
    public AllocationSharesDto Report { get; }

    /// <summary>Whether every bucket holds exactly nothing.</summary>
    public bool IsEmpty => Report.Buckets.All(bucket => bucket.Available.Amount == 0m);

    /// <summary>Whether a rate is missing, so there is no total and no share.</summary>
    public bool IsRateMissing => Report.Total.Amount is null;

    /// <summary>The names of the buckets below zero, which are not drawn.</summary>
    public IReadOnlyList<string> Negative(IStringLocalizer<SharedResource> localizer) =>
        [.. Report.Buckets.Where(bucket => bucket.Available.Amount < 0m).Select(bucket => Name(bucket, localizer))];

    /// <summary>
    /// The slices, in the order of the assignment: one per user bucket with a share above zero and one for <c>Unallocated</c>; from the
    /// eighth active user bucket on, the first seven and one "Other" with the rest and <c>Unallocated</c>. None without shares.
    /// </summary>
    public IReadOnlyList<AllocationSlice> Slices(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        // As many coloured slices as there are category colours; with one grey slice that is never more than DESIGN 4's eight.
        var coloured = FinTrackTheme.CategoryPalette.Count;
        var users = Report.Buckets.Where(bucket => bucket.SystemRole == BucketSystemRole.None).ToList();
        var overflows = users.Count > coloured;
        var rest = users.Skip(coloured)
            .Concat(Report.Buckets.Where(bucket => bucket.SystemRole != BucketSystemRole.None))
            .Where(IsDrawn)
            .ToList();

        var slices = users.Take(coloured)
            .Where(IsDrawn)
            .Select(bucket => new AllocationSlice(Name(bucket, localizer), colours.Of(bucket.BucketId), Converted(bucket)!, bucket.Share!.Value))
            .ToList();

        if (rest.Count > 0)
        {
            slices.Add(new AllocationSlice(
                localizer[overflows ? "Reports.Allocation.Other" : "Reports.Allocation.Unallocated"],
                FinTrackTheme.CategoryGrey,
                Money.From(rest.Sum(bucket => Converted(bucket)!.Amount), Report.ReportingCurrency),
                rest.Sum(bucket => bucket.Share!.Value)));
        }

        return slices;
    }

    /// <summary>
    /// What the donut draws, one value per slice: its share, not its amount. A share is computed before any rounding, so holdings
    /// that convert to 0.00 still have their part of the circle. <c>double</c> for drawing only.
    /// </summary>
    public IReadOnlyList<double?> DrawnValues(IStringLocalizer<SharedResource> localizer) =>
        [.. Slices(localizer).Select(slice => (double?)slice.Share)];

    /// <summary>The figures in each slice's tooltip, below its name: exact amount and share.</summary>
    public IReadOnlyList<string> Tooltips(IStringLocalizer<SharedResource> localizer, CultureInfo culture) =>
        [.. Slices(localizer).Select(slice => localizer["Reports.Allocation.Tooltip", MoneyFormatter.Format(slice.Amount, culture), Percent(slice.Share, culture)].Value)];

    /// <summary>Every bucket of the answer, each by itself.</summary>
    public IReadOnlyList<AllocationRow> Rows(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return
        [
            .. Report.Buckets.Select(bucket => new AllocationRow(
                Name(bucket, localizer),
                colours.Of(bucket.BucketId),
                bucket.Available,
                Converted(bucket),
                bucket.Conversion?.RateDate,
                bucket.Share)),
        ];
    }

    /// <summary>A share in percent, with one decimal, in the owner's locale.</summary>
    public static string Percent(decimal share, CultureInfo culture) => share.ToString("P1", culture);

    private static bool IsDrawn(AllocationShareDto bucket) => bucket.Share is > 0m;

    private static string Name(AllocationShareDto bucket, IStringLocalizer<SharedResource> localizer) =>
        BucketNames.Display(bucket.Name, bucket.Available.Currency, localizer);

    // The Api converts nothing for the reporting currency itself; without a total there is no converted figure at all.
    private Money? Converted(AllocationShareDto bucket) =>
        IsRateMissing ? null
        : bucket.Conversion?.Amount ?? (bucket.Available.Currency == Report.ReportingCurrency ? bucket.Available : null);
}
