using System.Numerics;
using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Budget.Domain.Loans;

/// <summary>An open loan with what is still owed on it: the input of <see cref="ProportionalRepayment.Distribute"/>.</summary>
/// <param name="LoanId">The loan.</param>
/// <param name="Outstanding">Its outstanding principal, above zero.</param>
public sealed record LoanBalance(LoanId LoanId, Money Outstanding);

/// <summary>One loan's part of a payment: the output of <see cref="ProportionalRepayment.Distribute"/>.</summary>
/// <param name="LoanId">The loan.</param>
/// <param name="Amount">What it receives, from zero up to its outstanding principal.</param>
public sealed record LoanShare(LoanId LoanId, Money Amount);

/// <summary>
/// One payment spread over a lender's open loans in proportion to their outstanding principals (ARCHITECTURE 4.4, plan 2 C13; used by the allocation preview, 4.7). Pure
/// and deterministic. Plain <see cref="Money.Split"/> is not enough: it puts the whole rounding remainder on the first part, which can
/// exceed the loan (three loans of 1.00 and a payment of 2.99 would give 1.01, 0.99 and 0.99).
/// </summary>
public static class ProportionalRepayment
{
    /// <summary>
    /// The share of each loan, largest outstanding first (at equal outstanding in the order of <paramref name="loans"/>: a stable sort).
    /// Each share is the exact proportional share cut toward zero at the payment currency's precision; the minor units left over (fewer
    /// than there are loans) go one at a time to the loans in that order, skipping a loan already at its outstanding principal. The
    /// shares sum exactly to the payment and no share exceeds its loan's outstanding principal.
    /// </summary>
    /// <param name="payment">The payment, from zero up to the total outstanding.</param>
    /// <param name="loans">The open loans, in the order the state replays their borrows; at least one, each in the payment's currency.</param>
    /// <exception cref="ArgumentException">A negative payment, one above the total outstanding, no loans or an outstanding not above zero (bugs: the caller caps the payment first).</exception>
    /// <exception cref="CurrencyMismatchException">A loan in another currency than the payment (a bug).</exception>
    public static IReadOnlyList<LoanShare> Distribute(Money payment, IReadOnlyList<LoanBalance> loans)
    {
        ArgumentNullException.ThrowIfNull(payment);
        ArgumentNullException.ThrowIfNull(loans);
        if (loans.Count == 0)
        {
            throw new ArgumentException("At least one open loan is required.", nameof(loans));
        }

        foreach (var loan in loans)
        {
            ArgumentNullException.ThrowIfNull(loan);
            if (loan.Outstanding.Currency != payment.Currency)
            {
                throw new CurrencyMismatchException(payment.Currency, loan.Outstanding.Currency);
            }

            if (loan.Outstanding.Amount <= 0m)
            {
                throw new ArgumentException("An open loan has an outstanding principal above zero.", nameof(loans));
            }
        }

        if (payment.Amount < 0m)
        {
            throw new ArgumentException("A payment is never below zero.", nameof(payment));
        }

        // Whole minor units, so that the division below is exact integer arithmetic.
        var scale = 1m;
        for (var place = 0; place < payment.Currency.DecimalPlaces; place++)
        {
            scale *= 10m;
        }

        var ordered = loans.OrderByDescending(loan => loan.Outstanding.Amount).ToArray();
        var outstanding = ordered.Select(loan => Units(loan.Outstanding, scale)).ToArray();
        var total = outstanding.Aggregate(BigInteger.Zero, (sum, units) => sum + units);
        var paymentUnits = Units(payment, scale);
        if (paymentUnits > total)
        {
            throw new ArgumentException("A payment is never above the total outstanding principal.", nameof(payment));
        }

        // With the payment at most the total, every truncated share is below its loan's outstanding unless the payment is the whole
        // total (then every share is exact and nothing is left), and the truncated shares lose less than one unit each, so fewer units
        // than loans are left: one pass over the loans gives each of the first ones a unit, and the skip below never fires. It is
        // kept as C13's rule and as a guard against a bug.
        var shares = outstanding.Select(units => paymentUnits * units / total).ToArray();
        var left = paymentUnits - shares.Aggregate(BigInteger.Zero, (sum, units) => sum + units);
        while (left > 0)
        {
            var handedOut = false;
            for (var index = 0; index < shares.Length && left > 0; index++)
            {
                if (shares[index] < outstanding[index])
                {
                    shares[index] += 1;
                    left -= 1;
                    handedOut = true;
                }
            }

            if (!handedOut)
            {
                throw new InvalidOperationException("The remaining minor units of a payment found no loan to take them (a bug).");
            }
        }

        return [.. ordered.Select((loan, index) => new LoanShare(loan.LoanId, Money.From((decimal)shares[index] / scale, payment.Currency)))];
    }

    private static BigInteger Units(Money money, decimal scale) => new(money.Amount * scale);
}
