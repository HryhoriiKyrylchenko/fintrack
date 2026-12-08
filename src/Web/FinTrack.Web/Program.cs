using System.Globalization;
using FinTrack.Web;
using FinTrack.Web.Accounts;
using FinTrack.Web.Allocations;
using FinTrack.Web.Api;
using FinTrack.Web.Buckets;
using FinTrack.Web.Entries;
using FinTrack.Web.Journal;
using FinTrack.Web.Loans;
using FinTrack.Web.Overview;
using FinTrack.Web.Plans;
using FinTrack.Web.Reconcile;
using FinTrack.Web.Reports;
using FinTrack.Web.Settings;
using FinTrack.Web.Theme;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using MudBlazor.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// The Api's address comes from wwwroot/appsettings.json, so a deployment changes configuration, not code.
var apiBaseUrl = builder.Configuration["Api:BaseUrl"]
    ?? throw new InvalidOperationException("Api:BaseUrl is missing in wwwroot/appsettings.json.");

// The runtime starts with the browser's time zone and language; read them before the owner's locale replaces the culture.
builder.Services.AddSingleton(new BrowserDefaults(TimeZoneInfo.Local.Id, CultureInfo.CurrentCulture.Name));

// Singletons: in WebAssembly there is one user and one scope anyway, and the settings are loaded before the app starts.
builder.Services.AddSingleton(_ => new HttpClient { BaseAddress = new Uri(apiBaseUrl) });
builder.Services.AddSingleton<ApiClient>();
builder.Services.AddSingleton<AccountsClient>();
builder.Services.AddSingleton<AllocationsClient>();
builder.Services.AddSingleton<BucketsClient>();
builder.Services.AddSingleton<OverviewClient>();
builder.Services.AddSingleton<EntriesClient>();
builder.Services.AddSingleton<JournalClient>();
builder.Services.AddSingleton<LoansClient>();
builder.Services.AddSingleton<PlansClient>();
builder.Services.AddSingleton<ReconciliationClient>();
builder.Services.AddSingleton<ReportsClient>();
builder.Services.AddSingleton<OwnerSettingsState>();
builder.Services.AddScoped<ThemePreference>();
builder.Services.AddLocalization();
builder.Services.AddMudServices();

var host = builder.Build();

// The owner's locale formats numbers and dates, so it must be in place before the first render
// (plan 1a D7). Without saved settings the layout shows the first-run screen; on failure, an error with retry.
var settings = host.Services.GetRequiredService<OwnerSettingsState>();
await settings.LoadAsync(CancellationToken.None).ConfigureAwait(false);
if (settings.Settings is { } saved)
{
    // The server stores only predefined cultures (settings.locale_unknown otherwise), so this succeeds. Should it ever
    // fail, formatting by the browser's culture is better than not starting; the Settings page still shows the value.
    _ = OwnerCulture.TryApply(saved.Locale);
}

await host.RunAsync().ConfigureAwait(false);
