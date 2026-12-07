using System.Net;
using System.Text;
using FinTrack.Budget.Contracts.V1.Accounts;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Api;

namespace FinTrack.Web.Tests.Accounts;

/// <summary>Invented accounts and a recording Api for the Accounts and Reconcile tests.</summary>
internal static class AccountTestSupport
{
    public const string Base = "http://localhost:7071/api/";

    public static AccountDto Account(
        string name,
        Currency? currency = null,
        AccountKind kind = AccountKind.Bank,
        AccountStatus status = AccountStatus.Active,
        decimal? balance = null,
        DateOnly? on = null)
    {
        var accountCurrency = currency ?? Currency.Pln;
        return new AccountDto(
            Guid.CreateVersion7(),
            name,
            accountCurrency,
            kind,
            status,
            balance is { } amount ? Money.From(amount, accountCurrency) : null,
            balance is null ? null : on ?? new DateOnly(2026, 11, 15));
    }

    public static ApiClient RecordingApi(List<(HttpMethod Method, string Uri, string? Body)> sent, string? answer = null) =>
        new(new HttpClient(new RecordingHandler(sent, answer)) { BaseAddress = new Uri(Base) });

    private sealed class RecordingHandler(List<(HttpMethod, string, string?)> sent, string? answer) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            sent.Add((request.Method, request.RequestUri!.ToString(), body));
            return answer is null
                ? new HttpResponseMessage(HttpStatusCode.NoContent)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
        }
    }
}
