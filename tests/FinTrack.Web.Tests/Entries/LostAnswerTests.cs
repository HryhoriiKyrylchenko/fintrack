using System.Globalization;
using System.Text.Json;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Loans;
using FinTrack.Shared.Kernel.Json;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Api;
using FinTrack.Web.Entries;
using FinTrack.Web.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinTrack.Web.Tests.Entries;

/// <summary>
/// The answer to "Confirm and save" is lost (plan 2 step 33): "Back", "Review" and "Confirm and save" send the same request, so the Api
/// writes once, and the page says so. A deposit that carried a raise is the exception: "Back" declines the raise.
/// </summary>
public class LostAnswerTests
{
    private const string HintKey = "Entries.MaybeSaved";

    private static readonly DateOnly Today = new(2026, 1, 15);
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    private static readonly BucketDto Cushion = Bucket("Cushion");
    private static readonly BucketDto Car = Bucket("Car");
    private static readonly LoanDto Loan =
        new(Guid.CreateVersion7(), Cushion.Id, Car.Id, Pln(300m), Today.AddDays(-10), Pln(60m), Pln(240m), LoanStatus.Open, null, null);

    [Theory]
    [InlineData(EntryKind.OpeningBalance)]
    [InlineData(EntryKind.Deposit)]
    [InlineData(EntryKind.Spend)]
    [InlineData(EntryKind.Transfer)]
    [InlineData(EntryKind.Borrow)]
    [InlineData(EntryKind.Repay)]
    [InlineData(EntryKind.Adjust)]
    public void AFormReviewedAgain_SendsTheSameRequest_AndSaysThatItIsNotSavedTwice(EntryKind kind)
    {
        var form = Filled(kind);
        var first = form.ToDraft()!;

        // What "Back" does, then "Review" again.
        form.DeclineRaise();
        var second = form.ToDraft()!;

        second.ToRequest().Path.ShouldBe(first.ToRequest().Path);
        Json(second).ShouldBe(Json(first));
        first.LostAnswerHintKey(ApiClient.ApiUnreachable).ShouldBe(HintKey);
    }

    [Theory]
    [InlineData(ApiClient.ApiUnreachable)]
    [InlineData(ApiClient.UnexpectedResponse)]
    [InlineData(ApiClient.ServerError)]
    public void TheHint_IsShownForEveryLostAnswer(string code) =>
        Filled(EntryKind.Spend).ToDraft()!.LostAnswerHintKey(code).ShouldBe(HintKey);

    [Theory]
    [InlineData("bucket.insufficient_funds")]
    [InlineData("entry.id_reused")]
    [InlineData(null)]
    public void NoHint_WhenTheApiAnswered(string? code) =>
        Filled(EntryKind.Spend).ToDraft()!.LostAnswerHintKey(code).ShouldBeNull();

    [Fact]
    public void ADepositWithARaise_HasNoHint_BecauseBackDropsTheRaise()
    {
        var form = Filled(EntryKind.Deposit);
        form.AcceptRaise(Pln(5000m));
        var raised = form.ToDraft()!;

        form.DeclineRaise();
        var again = form.ToDraft()!;

        // The same ID with other content: the Api writes nothing more, but answers entry.id_reused instead of success.
        again.Id.ShouldBe(raised.Id);
        Json(again).ShouldNotBe(Json(raised));
        raised.LostAnswerHintKey(ApiClient.ApiUnreachable).ShouldBeNull();
    }

    [Fact]
    public void TheHint_HasItsText()
    {
        using var services = new ServiceCollection()
            .AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
            .AddLocalization()
            .BuildServiceProvider();

        services.GetRequiredService<IStringLocalizer<SharedResource>>()[HintKey].ResourceNotFound.ShouldBeFalse();
    }

    private static EntryFormModel Filled(EntryKind kind)
    {
        var form = EntryFormModel.Create(kind, [Cushion, Car], Currency.Pln, Today, Polish, [Loan]);
        form.AmountText = "12,34";
        form.Note = "Invented";
        form.AddTag("trip").ShouldBeNull();
        switch (kind)
        {
            case EntryKind.Transfer:
                form.FromKey = Cushion.Id.ToString();
                form.ToKey = Car.Id.ToString();
                break;
            case EntryKind.Borrow:
                form.LenderKey = Cushion.Id.ToString();
                form.DestinationKey = Car.Id.ToString();
                break;
            case EntryKind.Repay:
                form.LoanKey = Loan.Id.ToString();
                form.SourceKey = Car.Id.ToString();
                break;
            default:
                form.TargetKey = Cushion.Id.ToString();
                break;
        }

        return form;
    }

    private static string Json(EntryDraft draft)
    {
        var body = draft.ToRequest().Body;
        return JsonSerializer.Serialize(body, body.GetType(), FinTrackJson.Options);
    }

    private static BucketDto Bucket(string name) =>
        new(Guid.CreateVersion7(), name, Currency.Pln, BucketKind.Savings, null, BucketStatus.Active, BucketSystemRole.None);

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
