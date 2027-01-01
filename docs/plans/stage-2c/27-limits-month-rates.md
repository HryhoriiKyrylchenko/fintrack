# Step 27. Limits over several currencies, Domain: every month judged with the rate of its day (C)

Status: todo. Branch: `stage-2c/27-limits-month-rates`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E11](decisions.md#e11).

- **Agent:** `ledger` on Opus
- **Depends on:** 26
- **Goal:** the plan and limit calculations take rates as a parameter. Nothing changes for the owner yet: the rows of step 24 that end with step 27b still refuse every bucket that would need a rate.

It is a step of its own because the parameter reaches every function of `PlanSchedule` and all its callers; that change is reviewed without new behaviour beside it.

## What we do (tests first)

**Slice 1: the parameter.**
1. `LimitRates` (E11): the real today, today's rates, the rates of each finished month's last day, each with its date, source and `isFinal` (E8). `LimitRates.None` for one currency. A pair that is not known is an answer, not an exception.
2. It is a **required** parameter of every function in the left column of E11's table, so that the compiler finds each caller. Handlers and `JournalWriter` pass `None` in this step.
3. `LimitBreaches` becomes a function of the entries to check and the rates; replay keeps only what it needs.
4. `FirstPastPeriodChange(after, rates)` takes one value for both sides. For a finished month whose room needs a rate before or after the command and has no final one, it also compares the limit in force on the first day and, for each plan that existed before the command, its own uncapped accrual and those of the plans created before it (E11).

**Slice 2: several currencies.**
1. `PlanCap.RoomIn`: the value of the bucket at the end of the month before, at the rate of the month's day; unrounded. Without a rate: no cap.
2. `PlanSchedule`: plans in another currency than the limit, also the earlier plans that share the room (`Capped`, `FirstMonthReaching`): each plan's uncapped accrual is taken from the room in the limit's currency; what is left is converted and cut down.
3. `GoalOf`, `LimitReachedSince` (each day with the rate of its month). The throws of step 21 go.

## Cases that must be tests

- **The table of E11, row by row,** January to June, and May with a preliminary rate that is replaced.
- Three finished months at 4.00 and a fall to 3.80: only the current month asks 500.00, and the shortfall is zero.
- A limit set after the money, in another currency, on the first day and in the middle of a month; a limit changed in a finished month; removed and set again.
- **The guard:** a pause dated today is accepted whatever the rates of the finished months are; a limit backdated into a finished month is refused because of the limit; a limit lowered in a finished month that has only a last known rate, or none, where the room is 0 on both sides: refused. A new plan dated before an existing one, valid from a finished month with only a last known rate and room 0: refused; the same plan dated today: accepted.
- A waiver of a shortfall that came from the month's last day, and its effective part after that month gets another official rate.
- A plan in a third currency; two plans in two currencies that share one room.
- A month-end state of a past month gives the same figures for that month as the state of today.
- An investment bucket below zero in one currency. Yen.

## Done when

- **Property test, the right column of E11's table:** for random histories and two different `LimitRates`, every balance, place, loan, credit and contribution is equal.
- Property test: other rates for today change no finished month; another rate for one finished month changes what was asked only in that month.
- Property test: `FirstPastPeriodChange` of a journal with itself is empty for random `LimitRates`, and a definition entry dated today changes no finished month.
- Property test: with one currency, every figure **and every answer of the guard** equals the one of the code before this step, with `LimitRates.None`.
- The end-to-end suite is green and no answer of the Api changed.
