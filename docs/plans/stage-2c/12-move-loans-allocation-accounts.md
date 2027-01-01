# Step 12. Move between accounts; accounts on loans and allocation (C)

Status: todo. Branch: `stage-2c/12-move-loans-allocation-accounts`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E5](decisions.md#e5), [E13](decisions.md#e13) (the source account only).

- **Agent:** `ledger` on Opus
- **Depends on:** 11
- **Goal:** every entry that moves money can name its accounts, and money can move inside a bucket.

## What we do (tests first)

**Slice 1: Domain and Application.**
1. One Domain function for the amounts of two-sided entries (positive, fee, same-currency equality, rate). `Transfer` uses it with its codes unchanged.
2. `Move`: `AddMove`, `POST /v1/journal/moves`. Codes `move.same_account`, `move.fee_exceeds_amount`, `move.amounts_inconsistent`. Not checked against a limit, never a contribution. Follow `.claude/rules/entry-types.md`.
3. `Borrow` and `Repayment` with accounts, `toAmount`, fee and rate (E5). In this step the currencies of both sides are still equal, so `principal` equals `toAmount` for a repayment. A borrow into a bucket is still checked against its limit, now with what arrives.
4. `AllocatePayment` and `PreviewAllocation` take the payment's account; every line's entry names it on both sides. The preview checks what the **chosen place** holds today, no longer the whole bucket (`Lacks` in `PreviewAllocationHandler`): `bucket.insufficient_funds` with `accountId`. An investment bucket is not checked, as today.

**Slice 2: storage, Api, contracts, journal mapping and filters.** Raw-BSON tests for `Move` and the two loan types; optional elements for old shapes.

**Model test:** `Move` joins the kinds with an accepted and a refused step; borrow, repayment and allocation name accounts.

## Edge cases to test

A payment from a bucket that holds enough, but not in the chosen account: refused by the preview and by the command, with the same code. A move with a fee lowers the bucket by exactly the fee. A move of more than the place holds. A move in an archived bucket, in `Unallocated`, in an investment bucket. A repayment from outside into an account. A fee on a borrow: the debt is the whole principal. A repeat of a group with accounts.

## Done when

- Property test: a move without a fee changes no figure of the bucket except its places.
- Property test: an allocation from a bucket lowers exactly one place, by the payment.
- The end-to-end suite is green with the Web app unchanged.
