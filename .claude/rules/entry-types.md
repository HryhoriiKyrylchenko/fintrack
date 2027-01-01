---
paths:
  - "src/Budget/**/Journal/**"
  - "src/Accounts/**/Journal/**"
---

# What a new journal entry type touches

The one list, for `ledger` (which builds it) and `code-reviewer` (which checks it: a missing place is MAJOR). How a slice is built, in which order, is in `.claude/agents/ledger.md`. A place marked "throws" refuses an unknown type at run time, so a test finds it that writes the type, reads the journal with and without a bucket filter, and reverses the entry (some places run only then); the others stay silent.

## In both contexts

- **Domain:** a `sealed class` (not a record) with a static `Create(...)` returning `Result<T>`, every rule of the entry itself in it, a private constructor for the mapping, and `HasSameContent` over every field of its own (silent when one is missing).
- **Storage:** a stable name in the mapping's `JournalEntryTypes` (guard test) and its own map method: explicit element names, `MapOptional` only for fields optional by design. A raw-BSON test of the exact shape, with the strict-reading cases.
- **Error codes:** in the context's error code class, with the text `Error.<code>` in `SharedResource.resx`.
- **Command:** its validator, registered by hand (guard test in the Api tests), a thin function, and the model test with its coverage check (accepted and refused). In `StateKeepsChangingTests` too.

## Budget

- `BudgetState.Apply` (throws). A type that moves no money implements `IDefinitionEntry` (silent: without it, invariant 6 is not checked). A type that changes a plan or contributes to one also needs its case in the switch of `BudgetState` that builds the plans (silent).
- `JournalEntryDependencies`: whether other entries depend on the new type (`entry.has_dependents`; throws). If the new type refers to a loan, a plan or a pause, it also belongs in the list of what depends on that one (silent: the loan or plan could be reversed under it).
- `ReverseEntry`: the buckets it touches (`bucket.archived`; throws).
- `JournalContractMapping`: the DTO, `ReferenceOf` and `DomainTypeOf` (throws), with the new member of `JournalEntryType` and the new fields of `JournalEntryDto` in `Contracts`, last and with a default.
- `JournalPageQuery.TouchesBucket` in Infrastructure: the journal's bucket filter (throws). An entry of a plan or a loan also belongs in `BelongsToPlan` or `BelongsToLoan` (silent).
- **The reports,** for a type that moves money (all silent: the balance counts the entry, and the report does not show it): the switch in `GetMonthlyReportHandler`, `MovementsOf` in `GetBucketHistoryHandler`, and `FirstEntryMonth` in `GetNetWorthHistoryHandler`. Decide in which line the type counts; a new line is a new field in `Contracts`.
- `BudgetMongoMapping`, validators in `AddBudget`, codes in `BudgetErrorCodes`, the command in `BudgetModelTests`.
- Web: `JournalRow` (its line, its amount and sign, and `IsDefinitionType` for a type that moves no money) and the texts `Journal.Type.<type>` and `Journal.TheType.<type>` in `SharedResource.resx`.

## Accounts

- `AccountsState.Replay` (throws). It leaves reversals and reversed entries out.
- `ReverseBalanceObservation`: whether the type can be reversed, and the archived account (`account.archived`; throws).
- `GetAccountBalanceHistoryHandler`: it picks `BalanceObserved` only (silent). Decide whether the new type belongs in an account's history.
- `AccountsMongoMapping`, validators in `AddAccounts`, codes in `AccountsErrorCodes`, the command in `AccountsModelTests`.
- Budget reads accounts through `GetAccounts` and `GetAccountBalancesOn`: check whether the new type changes what they answer.
