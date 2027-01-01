# Step 25. Web: exchanges inside and between buckets (C)

Status: todo. Branch: `stage-2c/25-web-conversions`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E8](decisions.md#e8), [E18](decisions.md#e18), [E20](decisions.md#e20) (texts).

- **Agent:** `frontend-implementer`
- **Depends on:** 24b
- **Goal:** the owner exchanges money wherever it moves, with a suggested rate and full control over the amounts.

## What we do (tests first)

1. `ConversionInput` (plain class, E8): left amount, fee, rate, arriving amount. Property tests: the shown amounts always satisfy the server's rule; typing the same value again changes nothing; no result has more decimals than its currency.
2. `ConversionFields`: both amounts, rate with its date, fee. Shown only when the two accounts have different currencies. `Move`, `Transfer`, `Borrow` into a bucket.
3. The suggestion is loaded for the entry's date and again when the date or an account changes, unless the owner typed the rate or both amounts. From the last known rate: "No official rate for this day. Proposed with the last known one of 9 Jan 2027." Without any: "No rate is known. Type both amounts."
4. The warning above 10 % difference from the suggestion.
5. The Journal row and the messages show both amounts.
6. A spend in a currency that the bucket lacks: the refusal offers *Exchange inside this bucket*, which opens a move with the bucket filled in.

## Edge cases to test

PLN to JPY and back; a fee; a weekend date; offline with and without a stored rate; an amount that rounds to zero; the German format with a comma; changing the account after typing the rate.

## Done when

- Browser test: 400.00 PLN to EUR with the suggested rate, then with a typed arriving amount; the Journal shows both amounts and the overview both currencies.
- Browser test with the rates switched off: both amounts typed, saved.
- 360 and 1280 px, light and dark.
