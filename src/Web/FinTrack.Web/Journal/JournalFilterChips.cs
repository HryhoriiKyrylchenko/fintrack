using System.Globalization;
using FinTrack.Web.Loans;
using FinTrack.Web.Plans;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Journal;

/// <summary>The removable chips that show a plan or a loan filter of the Journal, named as the Plans and Loans screens name them.</summary>
public static class JournalFilterChips
{
    /// <summary>The chip of a plan filter; a generic name when the plan could not be read.</summary>
    public static string PlanChip(PlanRow? plan, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);
        return localizer["Journal.Filter.PlanChip", plan?.Describe(localizer, culture) ?? localizer["Journal.Filter.PlanGeneric"].Value];
    }

    /// <summary>The chip of a loan filter; a generic name when the loan could not be read.</summary>
    public static string LoanChip(LoanRow? loan, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);
        return localizer["Journal.Filter.LoanChip", loan?.Describe(localizer, culture) ?? localizer["Journal.Filter.LoanGeneric"].Value];
    }
}
