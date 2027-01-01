# Step 22. Reports per currency; the rate for a conversion (C)

Status: todo. Branch: `stage-2c/22-currencies-reports`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E8](decisions.md#e8) (the query), [E11](decisions.md#e11) (the rate of a day), [E17](decisions.md#e17).

- **Agent:** `backend-implementer` on Opus
- **Depends on:** 21
- **Goal:** every report reads several currencies per bucket and shows the effect of rates apart from payments.

## What we do (tests first)

1. Monthly report: the lines `exchangedIn`, `exchangedOut`, `fees`; the summary's change split into payments and rates (E17).
2. Bucket history: `amounts` per currency and month, `total` in the bucket's currency with its rate date, and the same split. The old single figures stay until step 24.
3. Net worth history and allocation shares: check that each sums per currency first; change what does not. Plan versus actual today takes the bucket's currency for its zero and its totals (`GetPlanVersusActualHandler`): it answers one row per bucket **and plan currency**, and its totals go by plan currency.
4. `GetConversionRate`, `GET /v1/rates?from=&to=&on=`, with `source` (`Official`, `LastKnown`, `None`) as in E8. For it, `IFxRateProvider.GetKnownRatesAsync(days, pairs)`: the rule of E11 over the stored provider rates, one request to the source at most, each pair answered on its own, from one stored set that holds both currencies, only the stored days around the asked ones read. Tests against MongoDB with the contract tests of the provider. Each answer has `source` and `isFinal` (E8): a day that is not yet over in UTC is never final, but today's rate is `Official`. Test: 00:30 on 1 May in Warsaw, with a set fetched on the morning of 30 April. Step 27b uses the method for the month ends.
5. Every new field documented (2.6).

## Edge cases to test

A month without a rate at its start: the split is a gap, the amounts stay. A transfer between buckets of two currencies: exchanged, no income. A move with a fee. A loan between buckets with a fee. The current month (today, through the historical lookup). A rate asked for a Sunday, for today offline with a stored rate (`LastKnown`, with its date), for a past day before the first stored one (the first after it), for a day with a gap, for tomorrow, and from a currency to itself.

## Done when

- Property test: the change of each currency equals the sum of its lines, for random histories with fees and exchanges.
- Property test: payments + rates = converted change, exactly, in the reporting currency's minor units (the rounding goes to the rates part).
- With constant rates the effect of rates is zero.
