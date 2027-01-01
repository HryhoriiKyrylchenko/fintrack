# Step 29. Web: pay a plan or a loan in another currency; limits (C)

Status: todo. Branch: `stage-2c/29-web-plan-loan-payments`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E9](decisions.md#e9), [E10](decisions.md#e10), [E11](decisions.md#e11) (a missing rate), [E12](decisions.md#e12).

- **Agent:** `frontend-implementer`
- **Depends on:** 25, 27b
- **Goal:** the owner sees what a payment counts for before saving it, and is asked for a missing rate without having to know it.

Between steps 27b and 29 the screens do not say that a last known rate was used, show only the text of `limit.rate_needed`, and offer no raise for a bucket with several currencies. Nothing that worked before is worse: until step 27b such a bucket cannot exist, and there is no real data.

## What we do (tests first)

1. *Add entry*, deposit and transfer with a plan in another currency: "Counts as 430.00 PLN for *Car, monthly*", with the rate, its date, and both editable (`ConversionInput`). Without an official rate for the day it is proposed with the last known one, and the form says so. The summary repeats it, and saving confirms it.
2. The choice: *Keep in EUR* or *Convert into PLN*. Converting a deposit offers an account in the plan's currency, asks what arrived and records what was paid; converting a transfer uses the fields of step 25.
3. Repay: the same for a loan, capped at the outstanding principal, with "This closes the loan".
4. Journal, plan page and the plan report: the original and the credit. CSV columns.
5. Bucket card, plan page and limit dialog: progress, what the month asks and the goal, with the date of today's rates. A plan whose current month depends on a rate says "at 1 EUR = 3.80 PLN (5 Apr 2027); this can change until the month ends". A finished month in the plan's periods names the rate of its last day, "at 1 EUR = 3.85 PLN (30 Apr 2027)"; a preliminary one adds "The official rate is missing; this can still change".
6. `RateQuestion` (one component) in *Add entry*, the limit dialog and the plan dialog, from `GetEntryRates` as soon as bucket, account and date are known. Per pair: nothing for `Official`; for `LastKnown` an **optional** field that names that rate and its date, only when the entry is checked against the limit; a required field for `None`. It says that the limit needs the rate, warns as in E11, and the summary names the rate that will be used. A rate typed for the credit of the same pair is offered here too. `limit.rate_needed` from the server opens the same question. For an exchange between the two currencies it offers the rate of the amounts.
   The Journal's entry shows a typed rate.
7. *Raise the limit* (`LimitRaiseOffer`) for a bucket with several currencies or a deposit in another one: the new limit is in the limit's currency, from all `amounts` and the deposit at the rates that the check will use (`GetEntryRates`, or the typed ones), rounded up. The owner can raise it further. Until this step such a deposit is refused without an offer.

## Edge cases to test

No rate at all: the credit is typed. Only a last known one: the credit is proposed from it. The optional rate field is filled, then emptied again. The date is changed to a day that has a rate: the field goes, and its value is not sent. A date in the past: the suggestion follows it. The payment is more than the plan's due (prepayment). Switching between keep and convert loses no typed amount. Yen.

## Done when

- Browser test: 2,000.00 EUR into a bucket near its limit in PLN; the offered raise is in PLN, and with it the deposit is saved.
- Browser test with the rates switched off and none stored: a deposit in EUR into a bucket with a limit in PLN must have a rate; with 4.30 typed it is saved. The next one leaves the field empty, the form names 4.30 with its date, and it is saved.
- Browser test: a repayment in EUR to a lender with only PLN and a limit in PLN, without any known rate: the form asks for the rate before saving, and the Api never answers `limit.rate_needed`.
- Browser test: the example of step 27 (4.00, then 3.80): the plan asks 500.00 PLN for the current month only, with the rate's date, and shows no shortfall.
- Browser test: 100.00 EUR kept, counting as 430.00 PLN; the plan shows it as paid and the bucket 100.00 EUR.
- Browser test: a loan in PLN closed with EUR; Loans, Journal and the lender's card agree.
- 360 and 1280 px, light and dark.
