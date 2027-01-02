using System.Globalization;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Buckets;
using FinTrack.Web.Forms;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Loans;

/// <summary>
/// "Repay all loans of &lt;bucket&gt;" on the Loans screen (plan 2 step 13, C13): one action per active lender with two or more open
/// loans (one loan has Repay). It opens the allocation form with that lender's line, the sum of the Api's outstanding amounts as the
/// payment and new money from outside the app; the owner may change everything there. The Web app computes no share: the proposal is the Api's.
/// </summary>
/// <param name="Lender">The lender bucket.</param>
/// <param name="Total">What its open loans still owe together (the sum of the Api's outstanding amounts, one currency).</param>
public sealed record RepayAllAction(BucketDto Lender, Money Total)
{
    /// <summary>The allocation form with the lender's line: <c>allocate?lender=&lt;id&gt;&amp;amount=&lt;invariant decimal&gt;&amp;source=outside</c>.</summary>
    public FormLink Href =>
        new FormLink($"allocate?lender={Lender.Id:D}&amount={Total.Amount.ToString(CultureInfo.InvariantCulture)}&source=outside");

    /// <summary>The button's text: "Repay all loans of Cushion".</summary>
    public string Text(IStringLocalizer<SharedResource> localizer) => localizer["Loans.RepayAll", BucketNames.Display(Lender, localizer)];

    /// <summary>The button's accessible name, with the total.</summary>
    public string NamedText(IStringLocalizer<SharedResource> localizer, CultureInfo culture) =>
        localizer["Loans.RepayAllNamed", BucketNames.Display(Lender, localizer), Formatting.MoneyFormatter.Format(Total, culture)];

    /// <summary>The actions for <paramref name="rows"/>, one per active lender with at least two open loans, in the order their first loans appear.</summary>
    public static IReadOnlyList<RepayAllAction> For(IReadOnlyList<LoanRow> rows, IReadOnlyDictionary<Guid, BucketDto> buckets)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(buckets);

        var actions = new List<RepayAllAction>();
        foreach (var group in rows.Where(row => row.IsOpen).GroupBy(row => row.Loan.LenderBucketId))
        {
            var loans = group.ToList();
            if (loans.Count < 2 || !buckets.TryGetValue(group.Key, out var lender) || lender.Status != BucketStatus.Active)
            {
                continue;
            }

            var total = loans.Skip(1).Aggregate(loans[0].Loan.Outstanding, (sum, row) => sum + row.Loan.Outstanding);
            actions.Add(new RepayAllAction(lender, total));
        }

        return actions;
    }
}
