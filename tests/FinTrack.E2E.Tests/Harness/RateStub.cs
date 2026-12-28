using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace FinTrack.E2E.Tests.Harness;

/// <summary>
/// Frankfurter without network: the two requests of <c>FrankfurterFxRateProvider</c>, <c>latest</c> and <c>&lt;from&gt;..&lt;to&gt;</c>, in
/// the shape of its recorded answers, with the rates of <see cref="SuiteRates"/>. Any other request is an error.
/// </summary>
internal sealed class RateStub : IAsyncDisposable
{
    private readonly WebApplication server;

    private RateStub(WebApplication server, Uri address)
    {
        this.server = server;
        Address = address;
    }

    /// <summary>The value of <c>FxRates:BaseAddress</c>, ending with a slash.</summary>
    public Uri Address { get; }

    /// <summary>Starts the stub on a free port.</summary>
    public static async Task<RateStub> StartAsync(SuiteRates rates, CancellationToken cancellationToken)
    {
        var (server, address) = await LoopbackServer.StartAsync(app => app.Run(context => AnswerAsync(context, rates)), cancellationToken);
        return new RateStub(server, address);
    }

    public ValueTask DisposeAsync() => server.DisposeAsync();

    private static Task AnswerAsync(HttpContext context, SuiteRates rates)
    {
        var symbols = context.Request.Query["symbols"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (!HttpMethods.IsGet(context.Request.Method) || context.Request.Query["base"] != "EUR" || symbols.Length == 0)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return Task.CompletedTask;
        }

        var request = context.Request.Path.Value!.TrimStart('/');
        if (request == "latest")
        {
            var day = SuiteRates.RateDay(rates.Today);
            return WriteAsync(context, new Dictionary<string, object> { ["amount"] = 1.0m, ["base"] = "EUR", ["date"] = Text(day), ["rates"] = Asked(day) });
        }

        if (request.Split("..") is not [var fromText, var toText] || !TryDate(fromText, out var from) || !TryDate(toText, out var to) || from > to)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        }

        // As the real source: the series starts with the day whose rates held on the first day asked for.
        var days = new Dictionary<string, object>();
        var last = to < rates.Today ? to : rates.Today;
        for (var day = SuiteRates.RateDay(from); day <= last; day = day.AddDays(1))
        {
            if (rates.PublishedOn(day).Count > 0)
            {
                days.Add(Text(day), Asked(day));
            }
        }

        return WriteAsync(context, new Dictionary<string, object>
        {
            ["amount"] = 1.0m,
            ["base"] = "EUR",
            ["start_date"] = Text(SuiteRates.RateDay(from)),
            ["end_date"] = Text(SuiteRates.RateDay(last)),
            ["rates"] = days,
        });

        Dictionary<string, decimal> Asked(DateOnly day) => rates.PublishedOn(day).Where(rate => symbols.Contains(rate.Key)).ToDictionary();
    }

    private static Task WriteAsync(HttpContext context, Dictionary<string, object> answer) => context.Response.WriteAsJsonAsync(answer, context.RequestAborted);

    private static bool TryDate(string text, out DateOnly date) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
