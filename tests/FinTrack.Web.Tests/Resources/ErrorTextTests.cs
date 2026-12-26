using System.Globalization;
using System.Reflection;
using System.Text.Json;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Web.Api;
using FinTrack.Web.Formatting;
using FinTrack.Web.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinTrack.Web.Tests.Resources;

/// <summary>Error codes become text from the resource files (DESIGN 7); a code without text never shows as a raw code.</summary>
public sealed class ErrorTextTests : IDisposable
{
    // The WebAssembly host provides logging; here the null logger stands in for it.
    private readonly ServiceProvider services = new ServiceCollection()
        .AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
        .AddLocalization()
        .BuildServiceProvider();

    private IStringLocalizer<SharedResource> Localizer => services.GetRequiredService<IStringLocalizer<SharedResource>>();

    /// <summary>Every code the Web app can receive or produce today. A new code needs a text here and in the resources.</summary>
    public static TheoryData<string> KnownCodes =>
    [
        ApiClient.ApiUnreachable,
        ApiClient.UnexpectedResponse,
        "server.error",
        "health.database_unavailable",
        "settings.not_found",
        "validation.failed",
        "id.invalid",
        "bucket.not_found",
        "bucket.archived",
        "bucket.name_taken",
        "bucket.id_reused",
        "bucket.system_bucket",
        "bucket.currency_mismatch",
        "money.amount_not_positive",
        "entry.id_reused",
        "entry.date_in_future",
        "bucket.insufficient_funds",
        "bucket.home_accounts_not_allowed",
        "goal.month_past",
        "goal.limit_required",
        "bucket.spend_not_allowed",
        "bucket.opening_balance_exists",
        "transfer.same_bucket",
        "transfer.fee_exceeds_amount",
        "transfer.amounts_inconsistent",
        "bucket.not_empty",
        "entry.not_found",
        "entry.already_reversed",
        "entry.not_reversible",
        "entry.has_dependents",
        "bucket.has_open_loan",
        "bucket.borrow_not_allowed",
        "borrow.same_bucket",
        "loan.not_found",
        "loan.closed",
        "loan.repayment_exceeds_outstanding",
        "repayment.from_lender",
        "bucket.has_active_plan",
        "plan.not_found",
        "plan.past_period_changed",
        "plan.ended",
        "plan.bucket_mismatch",
        "plan.months_invalid",
        "plan.pause_not_found",
        "plan.pause_overlaps",
        "plan.waiver_exceeds_shortfall",
        "account.not_found",
        "account.id_reused",
        "account.name_taken",
        "account.archived",
        "account.not_empty",
        "account.currency_mismatch",
        "reconciliation.balance_missing",
        "reconciliation.no_accounts",
        "report.month_in_future",
        "bucket.limit_exceeded",
        "allocation.sum_mismatch",
        "input.lines_required",
        "input.remainder_required",
        "input.lines_too_many",
        "allocation.duplicate_line",
        "settings.time_zone_unknown",
        "settings.locale_unknown",
        "fx.rate_unavailable",
        "money.too_many_decimals",
        "input.amount_invalid",
        "input.amount_required",
        "concurrency.conflict",
        "input.target_required",
        "input.note_invalid",
        "input.tag_invalid",
        "input.tag_duplicate",
        "input.tags_too_many",
        "input.rate_required",
        "input.rate_invalid",
        "input.period_invalid",
        "input.loan_required",
        "input.reason_required",
        "input.resume_unchanged",
        "input.limit_unchanged",
        "input.note_without_limit",
        "input.repayment_plan_unchanged",
        "currency.unknown",
        "input.balances_empty",
        "input.balance_negative",
        "input.plans_none",
        "input.plans_too_many",
    ];

    [Theory]
    [MemberData(nameof(KnownCodes))]
    public void KnownCode_HasItsOwnText(string code)
    {
        var text = SharedResource.ErrorText(Localizer, code);

        text.ShouldNotBe(Localizer["Error.unknown"].Value);
        text.ShouldNotContain(code);
        text.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void EveryKernelErrorCode_HasItsOwnText()
    {
        var codes = typeof(ErrorCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToList();

        codes.ShouldNotBeEmpty();
        codes.ShouldAllBe(code => SharedResource.ErrorText(Localizer, code) != Localizer["Error.unknown"].Value);
    }

    [Fact]
    public void UnknownCode_GetsTheGeneralText()
    {
        var text = SharedResource.ErrorText(Localizer, "bucket.some_future_rule");

        text.ShouldBe(Localizer["Error.unknown"].Value);
        text.ShouldNotContain("bucket");
    }

    [Fact]
    public void ApiUnreachable_HasTheExpectedText() =>
        SharedResource.ErrorText(Localizer, ApiClient.ApiUnreachable).ShouldBe("The server cannot be reached. Start it, then check again.");

    [Fact]
    public void Parameters_FillTheTemplate_AndADateIsFormattedInTheLocale()
    {
        var error = new ErrorInfo("bucket.insufficient_funds", new Dictionary<string, string> { ["date"] = "2026-01-15" });

        SharedResource.ErrorText(Localizer, error, CultureInfo.GetCultureInfo("pl-PL"))
            .ShouldBe("This would make the bucket's balance negative on 15.01.2026. Check the amount and the date, or add the money first.");
        SharedResource.ErrorText(Localizer, error, CultureInfo.GetCultureInfo("en-US")).ShouldContain("negative on 1/15/2026.");
    }

    [Fact]
    public void AMonthParameter_IsFormattedInTheLocale()
    {
        var error = new ErrorInfo("plan.past_period_changed", new Dictionary<string, string> { ["month"] = "2026-02" });

        SharedResource.ErrorText(Localizer, error, CultureInfo.GetCultureInfo("en-US"))
            .ShouldBe("This would change what the plan asked for in February 2026, which has already passed. Changes can start in the current month at the earliest.");
        SharedResource.ErrorText(Localizer, error, CultureInfo.GetCultureInfo("pl-PL"))
            .ShouldContain("in " + new DateOnly(2026, 2, 1).ToString("Y", CultureInfo.GetCultureInfo("pl-PL")) + ",");
    }

    [Fact]
    public void AMonthParameter_ReadsLikeEveryOtherMonthOnTheScreens()
    {
        var error = new ErrorInfo("plan.past_period_changed", new Dictionary<string, string> { ["month"] = "2026-12" });

        foreach (var locale in new[] { "en-US", "pl-PL", "de-DE" })
        {
            var culture = CultureInfo.GetCultureInfo(locale);
            SharedResource.ErrorText(Localizer, error, culture).ShouldContain(MonthText.Format(new FinTrack.Shared.Kernel.Time.YearMonth(2026, 12), culture));
        }

        SharedResource.ErrorText(Localizer, error, CultureInfo.GetCultureInfo("en-US")).ShouldContain("December 2026");
    }

    [Fact]
    public void MonthsInvalid_CoversARepaymentPlanBeforeTheBorrow()
    {
        var text = SharedResource.ErrorText(Localizer, "plan.months_invalid");

        text.ShouldContain("repayment plan");
        text.ShouldContain("an end cannot be before the start");
    }

    [Fact]
    public void AMonthInAPastPeriodRefusal_IsShownForARepaymentPlanToo()
    {
        var error = new ErrorInfo("plan.past_period_changed", new Dictionary<string, string> { ["month"] = "2026-09" });

        SharedResource.ErrorText(Localizer, error, CultureInfo.GetCultureInfo("en-US")).ShouldContain("September 2026");
    }

    [Fact]
    public void ALimitExceededRefusal_NamesTheDate_AndTheNewCodesExplainWhatToDo()
    {
        var error = new ErrorInfo("bucket.limit_exceeded", new Dictionary<string, string> { ["date"] = "2026-11-20" });

        SharedResource.ErrorText(Localizer, error, CultureInfo.GetCultureInfo("en-US")).ShouldContain("11/20/2026");
        SharedResource.ErrorText(Localizer, "input.limit_unchanged").ShouldContain("Change the limit or the goal date");
        SharedResource.ErrorText(Localizer, "input.repayment_plan_unchanged").ShouldContain("Change the amount or choose another month");
    }

    [Fact]
    public void TheAllocationFormsCodes_SayWhatToDoNext()
    {
        SharedResource.ErrorText(Localizer, "input.lines_required").ShouldBe("Add at least one line to say where the money goes.");
        SharedResource.ErrorText(Localizer, "input.remainder_required").ShouldBe("Choose where the rest of the payment goes.");
        SharedResource.ErrorText(Localizer, "input.target_required").ShouldBe("Choose one from the list.");
    }

    [Fact]
    public void TooManyLinesToSend_NamesTheCountAndTheLimit_AndWithoutParametersStillSaysWhatToDo()
    {
        var error = new ErrorInfo("input.lines_too_many", new Dictionary<string, string> { ["count"] = "51", ["max"] = "50" });

        SharedResource.ErrorText(Localizer, error, CultureInfo.GetCultureInfo("en-US")).ShouldBe("This would send 51 lines, and a payment can have at most 50. Go back and change the lines (all loans of a bucket sends one line per loan), or enter a smaller payment. Money from a bucket can also stay there.");
        SharedResource.ErrorText(Localizer, "input.lines_too_many").ShouldBe("This would send more lines than a payment can have. Go back and change the lines (all loans of a bucket sends one line per loan), or enter a smaller payment. Money from a bucket can also stay there.");
    }

    [Fact]
    public void TooManyPlans_NamesTheLimit_AndTheNeededCodesSayWhatToDo()
    {
        var error = new ErrorInfo("input.plans_too_many", new Dictionary<string, string> { ["max"] = "50" });

        SharedResource.ErrorText(Localizer, error, CultureInfo.GetCultureInfo("en-US")).ShouldContain("at most 50");
        SharedResource.ErrorText(Localizer, "input.plans_none").ShouldBe("Tick at least one plan.");
    }

    [Fact]
    public void MissingParameter_GivesThePlainText()
    {
        var error = new ErrorInfo("bucket.insufficient_funds", new Dictionary<string, string>());

        SharedResource.ErrorText(Localizer, error, CultureInfo.GetCultureInfo("en-US")).ShouldBe(SharedResource.ErrorText(Localizer, "bucket.insufficient_funds"));
    }

    [Fact]
    public void CodeWithoutATemplate_IgnoresItsParameters()
    {
        var error = new ErrorInfo("validation.failed", new Dictionary<string, string> { ["field"] = "amount", ["rule"] = "NotNullValidator" });

        SharedResource.ErrorText(Localizer, error, CultureInfo.GetCultureInfo("en-US")).ShouldBe(SharedResource.ErrorText(Localizer, "validation.failed"));
    }

    [Fact]
    public void TooManyDecimals_NamesTheCurrencyAndItsPrecision()
    {
        var error = ErrorInfo.From(MoneyInput.Parse("1.234", Currency.Pln, CultureInfo.GetCultureInfo("en-US")).Errors[0]);

        SharedResource.ErrorText(Localizer, error, CultureInfo.GetCultureInfo("en-US")).ShouldBe("PLN amounts have at most 2 decimal places.");
    }

    [Fact]
    public void InvalidAmount_ShowsAnExampleInTheLocale()
    {
        var error = ErrorInfo.From(MoneyInput.Parse("12.50", Currency.Eur, CultureInfo.GetCultureInfo("de-DE")).Errors[0]);

        SharedResource.ErrorText(Localizer, error, CultureInfo.GetCultureInfo("de-DE")).ShouldBe("Enter the amount as a number, for example 1.234,56.");
    }

    [Fact]
    public void TooManyDecimals_InACurrencyWithoutAny_AsksForAWholeAmount_FromTheFormAndFromTheApi()
    {
        const string Expected = "JPY has no decimal places. Enter a whole amount.";
        var english = CultureInfo.GetCultureInfo("en-US");
        using var json = JsonDocument.Parse("""{"currency":"JPY","maxDecimalPlaces":0}""");
        var parameters = json.RootElement.EnumerateObject().ToDictionary(property => property.Name, property => property.Value.Clone());
        var typed = MoneyInput.Parse("1.5", FinTrack.Shared.Kernel.Monetary.Currency.Jpy, english).Errors[0];

        SharedResource.ErrorText(Localizer, ErrorInfo.From(typed), english).ShouldBe(Expected);
        SharedResource.ErrorText(Localizer, ErrorInfo.FromApi("money.too_many_decimals", parameters), english).ShouldBe(Expected);
    }

    [Fact]
    public void TooManyDecimals_InACurrencyWithSome_NamesHowMany()
    {
        var error = new ErrorInfo("money.too_many_decimals", new Dictionary<string, string> { ["currency"] = "PLN", ["maxDecimalPlaces"] = "2" });

        SharedResource.ErrorText(Localizer, error, CultureInfo.GetCultureInfo("en-US")).ShouldBe("PLN amounts have at most 2 decimal places.");
    }

    [Fact]
    public void ApiParameters_AreReadAsText()
    {
        using var json = JsonDocument.Parse("""{"date":"2026-01-15","maxDecimalPlaces":2,"strict":true}""");
        var parameters = json.RootElement.EnumerateObject().ToDictionary(property => property.Name, property => property.Value.Clone());

        var error = ErrorInfo.FromApi("bucket.insufficient_funds", parameters);

        error.Parameters.ShouldBe(new Dictionary<string, string> { ["date"] = "2026-01-15", ["maxDecimalPlaces"] = "2", ["strict"] = "true" }, ignoreOrder: true);
    }

    [Fact]
    public void AnErrorThatIsNotAnAppError_IsTheGeneralError() =>
        ErrorInfo.From(new FluentResults.Error("boom")).Code.ShouldBe("client.unexpected_response");

    public void Dispose() => services.Dispose();
}
