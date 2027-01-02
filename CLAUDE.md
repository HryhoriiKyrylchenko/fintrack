# CLAUDE.md

Guidance for Claude Code in this repository. It loads in every session and subagent, so it holds only what every task needs. The rest loads on demand:

| Where | What | Loaded |
|---|---|---|
| `.claude/rules/backend.md`, `web.md`, `tests.md`, `entry-types.md` | conventions per area; what a new journal entry type touches | automatically, when files under `src/` or `tests/` are read; read the file yourself if it is not in your context |
| `.claude/rules/shell.md` | shell, dotnet and file-editing pitfalls | always |
| `.claude/agents/orchestrator.md`, `.claude/skills/run-plan-step` | running a plan step up to an open pull request: agents, models, escalation, when to ask; the phases | main session `claude --agent orchestrator`, then `/run-plan-step <step>` (only the developer starts it) |
| `.claude/skills/finish-step`, `fix-bug`, `e2e-run`, `mutation-testing` | "done means"; finding and fixing a bug; end-to-end runs and screenshots on a throwaway database; Stryker and replay timing | skill |
| `.claude/settings.json`, `.claude/hooks/` | deny rules; the gates: a push needs `scripts/dev/verify.ps1` and an approval by `code-reviewer` on exactly this content (skill `finish-step`), subagents do not write with git, and only the developer merges; hooks that block known-wrong commands (any command on the real `fintrack` database or a restored copy of it, the Api started without a `fintrack_e2e_*` one) and flag CRLF, BOM and invisible characters after an edit | always (enforced, not read) |
| `docs/ARCHITECTURE.md` | the specification; read the sections a task touches | on demand |
| `docs/DECISIONS.md` | the decision log (why a rule exists) | design questions only |
| `docs/CONVENTIONS.md` | versions and packages, CI, rare commands, solution layout | adding a package or project |
| `docs/DESIGN.md` | UI rules and tokens | Web work |
| `docs/plans/stage-<phase>-plan.md` + `stage-<phase>/NN-*.md` | the stage index and one file per step | plan steps: read the step file, not the whole plan |

## Project

FinTrack (internal working name) is a personal finance tracker: budget planning with buckets, contribution plans and self-loans, plus investment buckets (crypto first, then stocks/ETFs). Manual entry first, read-only imports later. Serverless, runs entirely on a local machine, cloud optional. Public open-source repository, AGPL-3.0.

**`docs/ARCHITECTURE.md` is the specification.** If a task conflicts with it, stop and say so instead of guessing. When a decision changes, update it and add a row to `docs/DECISIONS.md` in the same change.

## Communication

- Everything in English: conversation, code, identifiers, comments, commit messages, docs.
- Keep replies short and lead with the result. Ask at most one question at a time, and only when a wrong guess would be costly.
- Personal preferences of the current developer, if any, are in `CLAUDE.local.md` (not committed).

## Stack

- .NET 10 (LTS), C#, nullable enabled, warnings as errors. `.editorconfig` is binding and enforced in the build (`EnforceCodeStyleInBuild`; `GenerateDocumentationFile` for the unused-usings rule). LF line endings. Naming (IDE1006): private fields camelCase without a prefix (`clock`, not `_clock`), constants and `static readonly` PascalCase, `I…` interfaces, `T…` type parameters.
- Back end: Azure Functions, isolated worker. Front end: Blazor WebAssembly with MudBlazor (`docs/DESIGN.md`).
- `Mediator` (Martin Othamar's source-generated library, MIT) for CQRS. **Never MediatR** (commercial licence). FluentResults `Result`, FluentValidation.
- MongoDB with the official driver; local single-node replica set, cloud Atlas. Never Cosmos DB.
- Tests: xUnit, **Shouldly (never FluentAssertions**, paid licence from v8), CsCheck, integration tests against a real local MongoDB.
- External data behind interfaces and cached, never called from Domain: Frankfurter (`IFxRateProvider`), CoinGecko Demo (`IPriceProvider`).
- Each bucket has its own currency (until plan 2c step 24); `ReportingCurrency` is a setting; crypto is valued in USD.
- Cloud later: Functions Flex Consumption, Static Web Apps, Atlas, Entra External ID (code stays provider-neutral: OIDC and JWT only).

## Architecture rules (do not break)

1. **Serverless only.** One Function App (`FinTrack.Api`), many small functions. No long-running host or background service.
2. **A function is thin:** parse input → `mediator.Send` → map `Result` to a response. No business logic in `FinTrack.Api`.
3. **Context isolation:** a context may reference another context's `Contracts` only. No shared collections and no database queries across contexts. Another context's data is read only through the queries in its `Contracts` (ARCHITECTURE 2.6).
4. **Dependencies point inward:** Domain has no reference to infrastructure, MongoDB, Functions or the mediator. **The database engine stays replaceable** (ARCHITECTURE 2.2): MongoDB types, BSON, query syntax and MongoDB-only features stay in the Infrastructure projects, behind `ILedger` or a store interface whose guarantees its contract states. A move to another engine is a one-time migration proven by replay, never a runtime switch.
5. **The journal is append-only.** Never update or delete an entry; corrections are reversal entries. The only exception is a recorded one-time migration proven by replay (ARCHITECTURE 2.2; none is pending), and it is never a feature of the app.
6. **State is derived by replaying the journal** through one state builder per context. No stored projections or caches until measurements require them. (Planned in plan 2c, E11: how a plan's month is judged in a bucket with a limit and several currencies also takes published rates, as a parameter; no amount of money does.)
7. **One transaction per command** through `ILedger`: journal entries + changed mutable documents of that context + `LedgerHead.Version` increase (checked for the expected value) + outbox events (+ the handled-event record). Read the version before loading the journal and again after the documents (`BudgetStateLoader`); a changed version means read again. Conflict → reload and retry, so a handler has no side effects before its commit.
8. **Cross-context communication** through the transactional outbox with idempotent handlers. No queue until the app is split.
9. **Every document has** `Id` (UUIDv7; client-generated for what a user creates, server-generated for system documents such as `LedgerHead` or `Unallocated`), `OwnerId`, `SchemaVersion`. Mutable ones also `Version`, `CreatedAt`, `UpdatedAt`; append-only ones `RecordedAt`. **Every query and write is filtered by `OwnerId`.** There are three exceptions:
   - the outbox sweep (all owners, each handled under its own `OwnerId`);
   - reference data in `ref_` collections (no `OwnerId`, never owner data);
   - a recorded one-time migration in the `Tool` role (none is pending). It lists owners across all owners, then works on each owner under that owner's ID.
10. **Money** is always `Money` (`decimal` + currency). Never `double` or `float`. Never add different currencies without an explicit conversion.
11. **Time** comes from `IClock` (UTC, whole milliseconds). No `DateTime.Now`/`UtcNow` in Domain or Application. Entries carry `OccurredOn` and `RecordedAt`.
12. **Business rule failures return `Result.Fail`**; exceptions are for bugs and infrastructure faults.
13. **Imports and automated sources create drafts**; only a user confirmation writes to the journal.
14. **The repository is public.** Never commit financial data, dumps, secrets, keys or connection strings; use user secrets and environment variables. `local.settings.json` stays out of git (keep `local.settings.example.json`). Tests, fixtures, seeds, screenshots and docs use invented numbers; public reference data (central-bank FX rates, later public prices) may be used as published.

## Domain invariants

ARCHITECTURE section 7 is binding. The most important:

- `Available` of a savings bucket is never negative; `Available = NetContributed − OutstandingPrincipal`.
- A repayment never exceeds outstanding principal. Repayments are not income.
- Plan shortfalls are computed and are not loans.
- Allocation splits sum exactly to the payment.
- State always comes from the journal.

New domain behaviour needs tests for the invariants it touches. A new Budget command also joins `tests/FinTrack.Budget.Application.Tests/Histories/BudgetModelTests.cs`.

**AI agents (phase 7, ARCHITECTURE 12): do not build yet.** No LLM SDK, agent framework or AI code. Keep each context's read-only summary queries in its `Contracts` with stable, documented DTOs (the future agent tools). Agents will only ever create drafts (`Source = Agent:<name>`); design nothing that needs them to write.

## How to work

- Small vertical slices, domain first, tests first: domain test, domain code, handler, function, UI.
- Follow the phases in ARCHITECTURE 8. Do not implement `[P2]`, `[Later]` or out-of-scope items unless asked, but leave the extension points the spec describes. **Deferred is not dropped.**
- No new library, project or pattern beyond this file and the rules without asking. **Licences:** dependencies must be permissive (MIT, Apache-2.0, BSD); check and state the current licence before proposing one. Only exception: the Inter font under OFL-1.1.
- **Git:** `main` is protected. One plan step = one branch (`stage-<phase>/NN-short-name`) = one pull request, merged by the developer when CI is green. Never commit to `main`. In a plan step that the developer started with `/run-plan-step`, the orchestrator commits, pushes and opens the pull request without asking, once both gates pass; the developer reviews the pull request. Only the step's first commit, which records the previous step, comes before the gates, and it is pushed with the rest. Any other change waits for the developer's review before the commit. Conventional commit messages (`feat:`, `fix:`, `test:`, `docs:`, `refactor:`).
- UI follows `docs/DESIGN.md`: theme tokens, never hard-coded colours.
- Prefer clarity over cleverness: this is financial code and must be easy to audit.
- Before saying a task is done: build, run the tests, and state what was verified and what was not (skill `finish-step`).

**Current phase: stage 2c, before phase 3: accounts on every entry and several currencies in a bucket.** Plan index: `docs/plans/stage-2c-plan.md` (`scripts/dev/step-context.mjs` reads the stage from these words), approved 1 Jan 2027; decisions E1 to E28 in `docs/plans/stage-2c/decisions.md`. "Planned in plan 2c" in a document means approved and not built yet. After step 20 the stage stops until the developer decides to go on (E1). Until step 33 there is no real data, and only the developer clears the `fintrack` database (E3). Write no code of phase 3 (Investments: crypto) before this stage is done and phase 3 has an approved plan of its own. Phase 2 (Budget extensions) is complete: `docs/plans/stage-2-plan.md`, decisions C1 to C29 in `docs/plans/stage-2/decisions.md`. The app has two linked ledgers: Budget says what money is for, and Accounts says where it is (C21 to C27). Snapshots and stored projections only when measured replay requires them (C9). Stages 0, 1a (D1–D17) and 1b (B1–B23) are complete and recorded in their plans. Using the app: `docs/GETTING-STARTED.md`.

## Agents

Use only the project agents in `.claude/agents/`; they replace every global agent, also those of the same name, so that the work is the same on any machine.

- **Plan:** `planner`, then `plan-reviewer`, at most two revisions, then the developer approves. `plan-reviewer` also checks every C step once, before its code.
- **Build:** `ledger` when the work writes journal entries or changes replayed state; `backend-implementer` for all other back-end work; `frontend-implementer` for the Web app.
- **Check:** `tester` (end-to-end runs, mutations, later tests) and `code-reviewer` (after every code change).
- **Bugs:** the area's implementer, with the skill `fix-bug`; a fix that touches an invariant or the write path goes to `ledger`.

The main session coordinates a plan step as `orchestrator` (never a subagent: it could not ask the developer). Which model a step uses, and the escalation, are in `.claude/agents/orchestrator.md`. How this workflow is being changed: `docs/plans/workflow-plan.md`.

## Commands

```
pwsh scripts/check-prereqs.ps1  # prerequisites and MongoDB replica-set state (docs/LOCAL-SETUP.md)
pwsh scripts/run-local.ps1      # Azurite + Api (:7071) + Web (:5180); Ctrl+C stops all. E2E runs and screenshots: skill e2e-run
pwsh scripts/run-e2e.ps1        # the end-to-end suite on the published apps, on a database of its own (in CI on every pull request)
pwsh scripts/dev/verify.ps1     # the whole check before a push: hygiene, guidance files and links, builds, all tests, Sonar
dotnet build
dotnet test                     # Microsoft.Testing.Platform runner (global.json)
dotnet test --project <path>    # one project (MTP needs --project); integration tests need MongoDB:
                                # FINTRACK_TEST_MONGO, default mongodb://localhost:27017/?replicaSet=rs0
```

CI, weekly jobs and backups: `docs/CONVENTIONS.md`; Stryker and replay timing: skill `mutation-testing`. Local prerequisites: .NET SDK, Azure Functions Core Tools, MongoDB 8.0+ as a single-node replica set, Node.js, Azurite (`docs/LOCAL-SETUP.md`; Docker optional).
