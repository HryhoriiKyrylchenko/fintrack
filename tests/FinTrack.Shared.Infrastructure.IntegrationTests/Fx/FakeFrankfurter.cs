using System.Net;
using System.Text;

namespace FinTrack.Shared.Infrastructure.IntegrationTests.Fx;

/// <summary>
/// Frankfurter without network: records every request's address and answers each with the next queued answer:
/// a JSON body, <c>status:NNN</c>, <c>network</c> (the connection fails) or <c>timeout</c> (no answer within the
/// client's time).
/// </summary>
internal sealed class FakeFrankfurter : HttpMessageHandler
{
    private readonly Queue<string> answers = new();

    public List<string> Requests { get; } = [];

    /// <summary>Runs when a request arrives, before it is answered.</summary>
    public Action? OnSend { get; set; }

    /// <summary>Runs when a request arrives, before it is answered, and is awaited.</summary>
    public Func<Task>? OnSendAsync { get; set; }

    public void Answer(string answer) => answers.Enqueue(answer);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request.RequestUri!.ToString());
        OnSend?.Invoke();
        if (OnSendAsync is not null)
        {
            await OnSendAsync();
        }

        var answer = answers.Dequeue();
        switch (answer)
        {
            case "network":
                throw new HttpRequestException("No connection.");
            case "timeout":
                await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
                throw new InvalidOperationException("The client should have given up.");
            case var status when status.StartsWith("status:", StringComparison.Ordinal):
                return new HttpResponseMessage((HttpStatusCode)int.Parse(status["status:".Length..], System.Globalization.CultureInfo.InvariantCulture));
            default:
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
        }
    }
}
