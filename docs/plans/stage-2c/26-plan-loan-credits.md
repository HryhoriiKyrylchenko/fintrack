# Step 26. Plans and loans paid in another currency, back end (C)

Status: todo. Branch: `stage-2c/26-plan-loan-credits`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E9](decisions.md#e9), [E10](decisions.md#e10).

- **Agent:** `ledger` on Opus
- **Depends on:** 24b
- **Goal:** a payment in another currency counts with the amount that the owner confirmed, for good.

## What we do (tests first)

**Slice 1: Domain and Application.**
1. `Deposit.planAmount`, `Deposit.paidAmount`, `Transfer.planAmount`; codes `plan.amount_required`, `plan.amount_not_allowed`. `BudgetState` hands the credit to `PlanSchedule`, which does not change.
2. `Repayment.principal` may differ from `toAmount` when the currencies differ; `BudgetState` applies E10. Invariant 4 in the loan's currency.
3. Several plans of a bucket in different currencies, as long as the bucket never had a limit (then step 27b). No contract changes for it: `PlanDto` carries its currency, and `dues` of step 21 now has more than one element, which the screens of step 23 already show.
4. The exceptions of step 24, item 5, that end with step 26 go.

**Slice 2: storage, Api, contracts, reports.** Optional elements, written only when set, with raw-BSON tests. The Journal and plan versus actual show the original and the credit.

**Model test:** credits at random rates; the independent model keeps the credit, not a rate. The check of step 24 that no query throws now also meets buckets with plans in several currencies and lenders repaid in another one.

## Edge cases to test

A backdated payment with a credit; changing or removing the display currency; a credit of zero; a credit with the same currency; the last part of a loan paid in yen; the lender's figures after a loan repaid half in PLN, half in EUR; reversing such a repayment; a waiver between two such payments; `paidAmount` in the same currency as `amount` (refused, `validation.failed`).

## Done when

- Property test: a plan paid in random currencies has the same schedule as one paid with the credits in its own currency.
- Property test: a cross-currency repayment leaves `Available` in the loan's currency unchanged and never makes a figure of the lender negative.
- A test with a rate provider that throws: none of these commands asks for a rate (from step 27b on: for a bucket without a limit).
- Browser look: a bucket with a PLN and a EUR plan, created through the Api, on the overview and on Plans.
