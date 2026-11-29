using System.Globalization;
using System.Net;
using System.Text;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Api;
using FinTrack.Web.Plans;
using FinTrack.Web.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinTrack.Web.Tests.Plans;

/// <summary>Invented plans, buckets and a recording Api for the Plans tests.</summary>
internal static class PlanTestSupport
{
    public const string Base = "http://localhost:7071/api/";

    public static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    public static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    // November 2026, the 29th: the current month is 2026-11.
    public static readonly DateOnly Today = new(2026, 11, 29);

    public static readonly BucketDto Holiday = Bucket("Holiday", Currency.Pln);
    public static readonly BucketDto Car = Bucket("Car", Currency.Eur);

    private static readonly ServiceProvider Services = new ServiceCollection()
        .AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
        .AddLocalization()
        .BuildServiceProvider();

    public static IStringLocalizer<SharedResource> L => Services.GetRequiredService<IStringLocalizer<SharedResource>>();

    public static YearMonth M(int year, int month) => new(year, month);

    public static BucketDto Bucket(string? name, Currency currency) =>
        new(Guid.CreateVersion7(), name, currency, BucketKind.Savings, null, BucketStatus.Active, BucketSystemRole.None);

    public static PlanDto Plan(
        BucketDto? bucket = null,
        decimal amount = 500m,
        YearMonth? validFrom = null,
        YearMonth? validTo = null,
        PlanStatus status = PlanStatus.Active,
        decimal dueNow = 0m,
        decimal shortfall = 0m,
        decimal prepaid = 0m,
        PlanPauseDto? currentPause = null,
        YearMonth? effectiveEnd = null)
    {
        var owner = bucket ?? Holiday;
        return new PlanDto(
            Guid.CreateVersion7(),
            owner.Id,
            Money.From(amount, owner.Currency),
            validFrom ?? M(2026, 11),
            validTo,
            effectiveEnd ?? validTo,
            status,
            Money.From(dueNow, owner.Currency),
            Money.From(shortfall, owner.Currency),
            Money.From(prepaid, owner.Currency),
            currentPause);
    }

    public static PlanRow Row(PlanDto plan, BucketDto? bucket = null) => new(plan, bucket ?? Holiday);

    public static PlanPauseDto Pause(YearMonth from, YearMonth? to, PauseMode mode = PauseMode.Shift) =>
        new(Guid.CreateVersion7(), from, to, mode);

    public static PlanPeriodDto Period(YearMonth month, PlanPeriodState state, decimal accrued = 500m, decimal settled = 0m, decimal waived = 0m) =>
        new(month, Money.From(accrued, Currency.Pln), Money.From(settled, Currency.Pln), state, Money.From(waived, Currency.Pln));

    /// <summary>A client whose Api records every call and answers 204, or <paramref name="answer"/> with 200.</summary>
    public static PlansClient Client(List<(HttpMethod Method, string Uri, string? Body)> sent, string? answer = null, HttpStatusCode? status = null, string? problem = null) =>
        new(new ApiClient(new HttpClient(new RecordingHandler(sent, answer, status, problem)) { BaseAddress = new Uri(Base) }));

    private sealed class RecordingHandler(List<(HttpMethod, string, string?)> sent, string? answer, HttpStatusCode? status, string? problem) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            sent.Add((request.Method, request.RequestUri!.ToString(), body));
            if (problem is not null)
            {
                return new HttpResponseMessage(status ?? HttpStatusCode.UnprocessableEntity) { Content = new StringContent(problem, Encoding.UTF8, "application/problem+json") };
            }

            return answer is null
                ? new HttpResponseMessage(HttpStatusCode.NoContent)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
        }
    }
}
