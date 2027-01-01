# Step 30. Web: allocation across currencies (C)

Status: todo. Branch: `stage-2c/30-web-allocation-currencies`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E13](decisions.md#e13), [E11](decisions.md#e11) (a missing rate).

- **Agent:** `frontend-implementer`
- **Depends on:** 28, 29
- **Goal:** the allocation screens show and confirm amounts and credits side by side.

## What we do (tests first)

1. Targets in every currency; the rates used, with their dates, in one place, each editable; a changed rate previews again.
2. Per line the amount in the payment's currency and, when it differs, the credit. The total stays in the payment's currency.
3. The payment's date goes to the preview; changing it previews again. `RateQuestion` from the answer's `limitRates`: optional for a last known rate, required without any, for **every** pair in it, also one that came from automatic mode, a lender or the remainder's bucket. When the owner sends the remainder elsewhere, the preview runs again before the confirmation. The same `typedRates` go to the preview and the write.
4. Credits from a last known rate say so, with its date. Lines without any rate and `skipped` targets with their reason and a rate field.
5. The confirmation lists both amounts; the message says how many lines were saved.
6. Shares of a proportional repayment with their credits. *Repay all* for a lender with loans in several currencies: one button, which names the outstanding amount per currency and opens the form without an amount, because the owner chooses the payment's currency.
7. `AllocationRaiseOffer` as `LimitRaiseOffer` in step 29.

## Edge cases to test

A tie across currencies; a limit raise in a third currency; 50 lines; a rate typed with a comma; the preview is out of date after a rate changed ("Preview again").

## Done when

- Browser test with the source down and an older rate stored: an allocation in automatic mode names that rate and its date before it is confirmed.
- Browser test: 200.00 EUR split over a plan in PLN, a loan in EUR and `Unallocated`; the sums and credits on the confirmation equal those in the Journal.
- Browser test: automatic mode with one currency without any known rate shows the skipped target and allocates the rest.
- 360 and 1280 px, light and dark.
