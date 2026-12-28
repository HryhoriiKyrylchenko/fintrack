using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using FinTrack.E2E.Tests.Harness;

namespace FinTrack.E2E.Tests;

/// <summary>The harness's own logic, above all its safety rules. These tests start no process and run with every <c>dotnet test</c>.</summary>
public sealed partial class HarnessTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("fintrack-e2e-tests-").FullName;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Theory]
    [InlineData("fintrack")]
    [InlineData("fintrack_restored_2027-01-10_0900")]
    [InlineData("Fintrack_e2e_x")]
    [InlineData("")]
    [InlineData("fintrack_e2e_")]
    [InlineData("fintrack_e2e_x\n")]
    [InlineData("fintrack_e2e_X")]
    [InlineData("fintrack_it_1")]
    [InlineData("my_fintrack_e2e_x")]
    public void ANameThatIsNotAThrowawayOne_IsRefused(string name) =>
        Should.Throw<InvalidOperationException>(() => SuiteDatabase.VerifiedName(name));

    [Fact]
    public void AGeneratedName_Passes_AndIsNewEachTime()
    {
        var name = SuiteDatabase.NewName(TimeProvider.System);

        name.ShouldMatch(@"\Afintrack_e2e_suite_\d{14}_[0-9a-f]{8}\z");
        SuiteDatabase.VerifiedName(name).ShouldBe(name);
        SuiteDatabase.NewName(TimeProvider.System).ShouldNotBe(name);
    }

    [Theory]
    [InlineData("mongodb://localhost:27017/?replicaSet=rs0")]
    [InlineData("mongodb://127.0.0.1:27017,localhost:27018,[::1]:27019/")]
    [InlineData("mongodb://localhost")]
    public void AServerOnThisMachine_IsAccepted(string address) => SuiteDatabase.VerifiedAddress(address).ShouldBe(address);

    [Theory]
    [InlineData("mongodb://db.example.com:27017/")]
    [InlineData("mongodb://localhost:27017,db.example.com:27017/?replicaSet=rs0")]
    [InlineData("mongodb://localhost.example.com/")]
    [InlineData("mongodb://127.0.0.1.example.com/")]
    [InlineData("mongodb://localhost@db.example.com/")]
    [InlineData("mongodb+srv://localhost/")]
    [InlineData("mongodb://localhost:27017/?proxyHost=db.example.com")]
    [InlineData("mongodb://localhost:27017\n")]
    [InlineData("")]
    public void AServerElsewhere_IsRefused(string address) =>
        Should.Throw<InvalidOperationException>(() => SuiteDatabase.VerifiedAddress(address));

    [Fact]
    public void ARefusedAddress_IsNotRepeated() =>
        Should.Throw<InvalidOperationException>(() => SuiteDatabase.VerifiedAddress("mongodb://owner:hush@db.example.com/")).Message.ShouldNotContain("hush");

    [Fact]
    public void ThePortsOfTheDevelopersApp_AreNeverGiven()
    {
        var candidates = new Queue<int>([7071, 5180, 10000, 50123]);

        SuitePorts.Free(candidates.Dequeue).ShouldBe(50123);
    }

    [Theory]
    [InlineData("local.settings.json")]
    [InlineData("Local.Settings.json")]
    [InlineData("local.settings.example.json")]
    [InlineData("deeper/local.settings.json")]
    public void AnApiFolderWithLocalSettings_IsRefused(string file)
    {
        var api = PublishInvented();
        PublishedApp.In(folder).ApiFolder.ShouldBe(api);

        var settings = Path.Combine(api, file);
        Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
        File.WriteAllText(settings, "{}");

        Should.Throw<InvalidOperationException>(() => PublishedApp.In(folder)).Message.ShouldContain("must not be there");
    }

    [Fact]
    public void AFolderWithoutThePublishedApps_IsRefused() =>
        Should.Throw<InvalidOperationException>(() => PublishedApp.In(folder)).Message.ShouldContain("publish");

    [Fact]
    public void TheApisEnvironment_HoldsNothingOfTheCallersSettings()
    {
        var environment = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["PATH"] = "kept",
            ["MONGO__DATABASENAME"] = "fintrack",
            ["Mongo:DatabaseName"] = "fintrack",
            ["fxrates__baseaddress"] = "https://rates.example.com/",
            ["AzureWebJobsScriptRoot"] = "elsewhere",
        };

        ApiEnvironment.Apply(environment, "mongodb://localhost:27017/", "fintrack_e2e_x", Guid.NewGuid(), new Uri("http://127.0.0.1:50123/"), RateSource.Stub);

        environment["PATH"].ShouldBe("kept");
        environment["Mongo__DatabaseName"].ShouldBe("fintrack_e2e_x");
        environment["FxRates__BaseAddress"].ShouldBe("http://127.0.0.1:50123/");
        environment.Keys.Where(key => key.StartsWith("mongo", StringComparison.OrdinalIgnoreCase)).ShouldBe(["Mongo__ConnectionString", "Mongo__DatabaseName"], ignoreOrder: true);
        environment.ShouldNotContainKey("fxrates__baseaddress");
        environment.ShouldNotContainKey("AzureWebJobsScriptRoot");
    }

    [Fact]
    public void TheApisEnvironment_RefusesAnotherDatabase() =>
        Should.Throw<InvalidOperationException>(() => ApiEnvironment.Apply(
            new Dictionary<string, string?>(), "mongodb://localhost:27017/", "fintrack", Guid.NewGuid(), new Uri("http://127.0.0.1:50123/"), RateSource.Stub));

    [Fact]
    public void TheApisEnvironment_OfflineRates_GoNowhere()
    {
        var environment = new Dictionary<string, string?>();

        ApiEnvironment.Apply(environment, "mongodb://localhost:27017/", "fintrack_e2e_x", Guid.NewGuid(), new Uri("http://127.0.0.1:50123/"), RateSource.Offline);

        environment["FxRates__BaseAddress"].ShouldBe("http://127.0.0.1:9/");
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, """{"code":"settings.not_found"}""", true)]
    [InlineData(HttpStatusCode.OK, """{"code":"settings.not_found"}""", false)]
    [InlineData(HttpStatusCode.NotFound, """{"code":"bucket.not_found"}""", false)]
    [InlineData(HttpStatusCode.NotFound, "", false)]
    [InlineData(HttpStatusCode.NotFound, "[]", false)]
    public void OnlyMissingSettings_ProveANewDatabase(HttpStatusCode status, string body, bool proven) =>
        ApiHost.IsSettingsNotFound(status, body).ShouldBe(proven);

    [Fact]
    public async Task AfterAFailedStart_EverythingIsUndone_NewestFirst_AlsoWhenAStepFails()
    {
        var undone = new List<string>();
        var cleanup = new Cleanup();

        var failure = await Should.ThrowAsync<AggregateException>(() => cleanup.StartAsync(() =>
        {
            cleanup.Add(() => Undo("database"));
            cleanup.Add(() => throw new IOException("a step fails"));
            cleanup.Add(() => Undo("browser"));
            throw new TimeoutException("the start fails");
        }));

        undone.ShouldBe(["browser", "database"]);
        cleanup.Failed.ShouldBeTrue();
        failure.InnerExceptions.Select(inner => inner.GetType()).ShouldBe([typeof(TimeoutException), typeof(IOException)]);
        await cleanup.RunAsync();
        undone.Count.ShouldBe(2);

        Task Undo(string step)
        {
            undone.Add(step);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task TheDatabase_IsDroppedAfterTheApiStopped_ButNotWhileItMayStillRun()
    {
        var database = await SuiteDatabase.CreateAsync(TimeProvider.System, Cancellation);
        try
        {
            await database.WriteSomethingAsync(Cancellation);

            await Should.ThrowAsync<InvalidOperationException>(() => AppFixture.DropAfterStopAsync(() => throw new InvalidOperationException("still running"), database));
            (await database.HasCollectionsAsync(Cancellation)).ShouldBeTrue();

            await AppFixture.DropAfterStopAsync(() => Task.CompletedTask, database);
            (await database.HasCollectionsAsync(Cancellation)).ShouldBeFalse();
        }
        finally
        {
            await database.DropAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task TheSessionFile_IsKept_WhileTheDatabaseIsStillThere()
    {
        var session = Path.Combine(folder, "run.session.json");
        await File.WriteAllTextAsync(session, "{}", Cancellation);
        var database = await SuiteDatabase.CreateAsync(TimeProvider.System, Cancellation);
        try
        {
            await database.WriteSomethingAsync(Cancellation);

            var failure = await Should.ThrowAsync<InvalidOperationException>(() => AppFixture.DeleteSessionAsync(session, database));
            failure.Message.ShouldContain(database.Name);
            File.Exists(session).ShouldBeTrue();

            await database.DropAsync(Cancellation);
            await AppFixture.DeleteSessionAsync(session, database);
            File.Exists(session).ShouldBeFalse();
        }
        finally
        {
            await database.DropAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData("2027-01-15", "4.1000")] // Friday, the month of the run
    [InlineData("2027-01-16", "4.1000")] // Saturday
    [InlineData("2027-01-02", "4.1000")] // Saturday; Friday was already January
    [InlineData("2026-12-31", "4.2000")]
    [InlineData("2026-11-30", "4.0000")]
    [InlineData("2026-11-01", "4.0000")] // Sunday
    [InlineData("2020-01-02", "4.0000")]
    public void TheRateOfADay_IsTheOneOfItsMonth(string date, string rate) =>
        Rates.RateOn("PLN", Day(date)).ShouldBe(decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public void OnAWeekend_TheRateIsFridays_AlsoWhenFridayWasInTheMonthBefore()
    {
        var rates = new SuiteRates(Day("2027-05-01")); // a Saturday

        rates.RateOn("PLN", Day("2027-05-01")).ShouldBe(4.2000m);
        rates.PublishedOn(Day("2027-05-01")).ShouldBeEmpty();
    }

    [Fact]
    public async Task TheStub_AnswersLatest_WithFridaysRatesOnAWeekend()
    {
        await using var stub = await RateStub.StartAsync(Rates, Cancellation);

        var answer = await GetAsync(stub, "latest?base=EUR&symbols=PLN,USD");

        answer.GetProperty("base").GetString().ShouldBe("EUR");
        answer.GetProperty("date").GetString().ShouldBe("2027-01-15");
        answer.GetProperty("rates").GetRawText().ShouldBe("""{"PLN":4.1000,"USD":1.2500}""");
    }

    [Fact]
    public async Task TheStub_SkipsWeekends_AndStartsASeriesWithTheRateThatHeldOnItsFirstDay()
    {
        await using var stub = await RateStub.StartAsync(Rates, Cancellation);

        var days = (await GetAsync(stub, "2026-12-27..2027-01-05?base=EUR&symbols=PLN")).GetProperty("rates").EnumerateObject().ToList();

        days.Select(day => day.Name).ShouldBe(
            ["2026-12-25", "2026-12-28", "2026-12-29", "2026-12-30", "2026-12-31", "2027-01-01", "2027-01-04", "2027-01-05"]);
        days.Select(day => day.Value.GetProperty("PLN").GetDecimal()).ShouldBe([4.2m, 4.2m, 4.2m, 4.2m, 4.2m, 4.1m, 4.1m, 4.1m]);
    }

    [Fact]
    public async Task TheStub_HasNothingAfterTheDayOfTheRun()
    {
        await using var stub = await RateStub.StartAsync(Rates, Cancellation);

        var days = (await GetAsync(stub, "2027-01-14..2027-01-20?base=EUR&symbols=PLN")).GetProperty("rates").EnumerateObject();

        days.Select(day => day.Name).ShouldBe(["2027-01-14", "2027-01-15"]);
    }

    [Fact]
    public async Task TheStub_LeavesOutCny_BeforeItsFirstDay()
    {
        await using var stub = await RateStub.StartAsync(Rates, Cancellation);

        var days = (await GetAsync(stub, "2000-01-12..2000-01-13?base=EUR&symbols=CNY,USD")).GetProperty("rates");

        days.GetProperty("2000-01-12").EnumerateObject().Select(rate => rate.Name).ShouldBe(["USD"]);
        days.GetProperty("2000-01-13").EnumerateObject().Select(rate => rate.Name).ShouldBe(["CNY", "USD"]);
        Rates.RateOn("CNY", Day("2000-01-12")).ShouldBeNull();
    }

    [Fact]
    public async Task TheStub_RefusesARequestItDoesNotKnow()
    {
        await using var stub = await RateStub.StartAsync(Rates, Cancellation);
        using var http = new HttpClient { BaseAddress = stub.Address };

        foreach (var request in new[] { "latest?symbols=PLN", "latest?base=USD&symbols=PLN", "currencies?base=EUR&symbols=PLN", "2027-01-05..2027-01-04?base=EUR&symbols=PLN" })
        {
            using var response = await http.GetAsync(request, Cancellation);
            response.IsSuccessStatusCode.ShouldBeFalse(request);
        }
    }

    [Fact]
    public async Task TheWebServer_AnswersADeepLinkWithTheIndex_AndAMissingFileWith404()
    {
        PublishInvented();
        await using var web = await PublishedWebServer.StartAsync(PublishedApp.In(folder).WebRoot, new Uri("http://127.0.0.1:50123/api/"), Cancellation);
        using var http = new HttpClient { BaseAddress = web.Address };

        foreach (var page in new[] { "", "reports", "plans/0199b6a0-0000-7000-8000-000000000001" })
        {
            (await http.GetStringAsync(page, Cancellation)).ShouldBe("<html>index</html>");
        }

        foreach (var missing in new[] { "_framework/missing.wasm", "missing.js" })
        {
            using var response = await http.GetAsync(missing, Cancellation);
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, missing);
        }

        using var culture = await http.GetAsync("_framework/icudt.dat", Cancellation);
        culture.StatusCode.ShouldBe(HttpStatusCode.OK);
        culture.Content.Headers.ContentType!.MediaType.ShouldBe("application/octet-stream");
    }

    [Fact]
    public async Task TheWebServer_GivesTheSuitesApi_InsteadOfThePublishedAddress()
    {
        PublishInvented();
        await using var web = await PublishedWebServer.StartAsync(PublishedApp.In(folder).WebRoot, new Uri("http://127.0.0.1:50123/api/"), Cancellation);
        using var http = new HttpClient { BaseAddress = web.Address };

        var settings = await http.GetFromJsonAsync<JsonElement>("appsettings.json", Cancellation);

        settings.GetProperty("Api").GetProperty("BaseUrl").GetString().ShouldBe("http://127.0.0.1:50123/api/");
    }

    [Theory]
    [InlineData("crit: Microsoft.AspNetCore.Components.WebAssembly.Rendering.WebAssemblyRenderer[100]\n      Unhandled exception rendering component: x", true)]
    [InlineData("Failed to load resource: the server responded with a status of 404 (Not Found)", false)]
    public void AnUnhandledException_IsAFault_AndARefusedRequestIsNot(string message, bool fault) =>
        BrowserSession.IsUnhandled(message).ShouldBe(fault);

    [Fact]
    public void EveryTestThatDrivesTheApp_IsExplicit()
    {
        var tests = typeof(E2ETest).Assembly.GetTypes().Where(type => type.IsSubclassOf(typeof(E2ETest)))
            .SelectMany(type => type.GetMethods())
            .Select(method => (method.Name, Fact: method.GetCustomAttribute<FactAttribute>()))
            .Where(test => test.Fact is not null)
            .ToList();

        tests.ShouldNotBeEmpty();
        tests.Where(test => !test.Fact!.Explicit).Select(test => test.Name).ShouldBeEmpty();
    }

    // Saturday 16 January 2027.
    private static SuiteRates Rates { get; } = new(Day("2027-01-16"));

    private static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<JsonElement> GetAsync(RateStub stub, string request)
    {
        using var http = new HttpClient { BaseAddress = stub.Address };
        return await http.GetFromJsonAsync<JsonElement>(request, Cancellation);
    }

    // A folder that looks like the published apps; returns the Api's.
    private string PublishInvented()
    {
        var api = Directory.CreateDirectory(Path.Combine(folder, "api")).FullName;
        File.WriteAllText(Path.Combine(api, "host.json"), "{}");
        File.WriteAllText(Path.Combine(api, "FinTrack.Api.dll"), "");
        var framework = Directory.CreateDirectory(Path.Combine(folder, "web", "wwwroot", "_framework")).FullName;
        File.WriteAllText(Path.Combine(framework, "icudt.dat"), "culture");
        var root = Path.GetDirectoryName(framework)!;
        File.WriteAllText(Path.Combine(root, "index.html"), "<html>index</html>");
        File.WriteAllText(Path.Combine(root, "appsettings.json"), """{"Api":{"BaseUrl":"http://localhost:7071/api/"}}""");
        return api;
    }
}
