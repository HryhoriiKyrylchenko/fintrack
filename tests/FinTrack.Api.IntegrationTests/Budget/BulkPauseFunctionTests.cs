using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FinTrack.Api.Budget;
using FinTrack.Api.Http;
using FinTrack.Budget.Application;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Infrastructure.Mongo;
using FinTrack.Shared.Infrastructure.Owners;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Json;
using FinTrack.Shared.Kernel.Time;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;

namespace FinTrack.Api.IntegrationTests.Budget;

/// <summary>
/// <c>POST /api/v1/plans/pauses</c> and <c>POST /api/v1/plans/pauses/changes</c> (plan 2 step 10, C12) through the Api's own container:
/// 204 and the journal's JSON with the group, every refusal with its status, code and the <c>planId</c> parameter, repeats of a whole
/// group and of a part of one, the shapes the validators and the reader refuse, the request records' pinned JSON, owner isolation and
/// the routes. The owner's time zone is UTC, so the current month is the month of today in UTC.
/// </summary>
public sealed class BulkPauseFunctionTests(ApiFixture fixture)
{
    private readonly OwnerId owner = OwnerId.From(Guid.NewGuid());

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static YearMonth Current => YearMonth.FromDate(DateOnly.FromDateTime(DateTime.UtcNow));

    [Fact]
    public void TheRequestRecords_HavePinnedJson_ThatTheFunctionsRead()
    {
        var group = Guid.CreateVersion7();
        var plan = Guid.CreateVersion7();
        var pause = Guid.CreateVersion7();
        var pauses = new PausePlansRequest(group, new YearMonth(2026, 2), PauseMode.Skip, new DateOnly(2026, 1, 15), [new PausePlanLine(plan, pause)], To: new YearMonth(2026, 3), Note: "Quiet", Tags: ["pause"]);
        var open = pauses with { To = null, Note = null, Tags = null };
        var change = Guid.CreateVersion7();
        var changes = new ChangePlanPausesRequest(group, new DateOnly(2026, 1, 15), [new PlanPauseChangeLine(change, plan, pause, new YearMonth(2026, 2), PauseMode.Shift, new YearMonth(2026, 4))], "Resume", ["resume"]);
        var openChange = new ChangePlanPausesRequest(group, new DateOnly(2026, 1, 15), [new PlanPauseChangeLine(change, plan, pause, new YearMonth(2026, 2), PauseMode.Skip)]);

        JsonSerializer.Serialize(pauses, FinTrackJson.Options).ShouldBe(
            "{\"groupId\":\"" + group + "\",\"from\":\"2026-02\",\"mode\":\"Skip\",\"occurredOn\":\"2026-01-15\",\"lines\":[{\"planId\":\"" + plan + "\",\"pauseId\":\"" + pause
            + "\"}],\"to\":\"2026-03\",\"note\":\"Quiet\",\"tags\":[\"pause\"]}");
        JsonSerializer.Serialize(open, FinTrackJson.Options).ShouldBe(
            "{\"groupId\":\"" + group + "\",\"from\":\"2026-02\",\"mode\":\"Skip\",\"occurredOn\":\"2026-01-15\",\"lines\":[{\"planId\":\"" + plan + "\",\"pauseId\":\"" + pause
            + "\"}],\"to\":null,\"note\":null,\"tags\":null}");
        JsonSerializer.Serialize(changes, FinTrackJson.Options).ShouldBe(
            "{\"groupId\":\"" + group + "\",\"occurredOn\":\"2026-01-15\",\"lines\":[{\"id\":\"" + change + "\",\"planId\":\"" + plan + "\",\"pauseId\":\"" + pause
            + "\",\"from\":\"2026-02\",\"mode\":\"Shift\",\"to\":\"2026-04\"}],\"note\":\"Resume\",\"tags\":[\"resume\"]}");
        JsonSerializer.Serialize(openChange, FinTrackJson.Options).ShouldBe(
            "{\"groupId\":\"" + group + "\",\"occurredOn\":\"2026-01-15\",\"lines\":[{\"id\":\"" + change + "\",\"planId\":\"" + plan + "\",\"pauseId\":\"" + pause
            + "\",\"from\":\"2026-02\",\"mode\":\"Skip\",\"to\":null}],\"note\":null,\"tags\":null}");

        // The bodies a client sends without the optional elements are read as they are, and what the Api writes is read back as it was.
        JsonSerializer.Deserialize<PausePlansRequest>(JsonSerializer.Serialize(pauses, FinTrackJson.Options), FinTrackJson.Options).ShouldBe(pauses, new RequestComparer());
        JsonSerializer.Deserialize<PausePlansRequest>(
            "{\"groupId\":\"" + group + "\",\"from\":\"2026-02\",\"mode\":\"Skip\",\"occurredOn\":\"2026-01-15\",\"lines\":[{\"planId\":\"" + plan + "\",\"pauseId\":\"" + pause + "\"}]}",
            FinTrackJson.Options)!.To.ShouldBeNull();
        JsonSerializer.Deserialize<ChangePlanPausesRequest>(JsonSerializer.Serialize(changes, FinTrackJson.Options), FinTrackJson.Options)!.Lines.Single().To.ShouldBe(new YearMonth(2026, 4));
    }

    [Fact]
    public async Task APauseOfTwoPlans_AndItsResume_AreRecordedInOneGroupEach_AndTheJournalShowsTheGroup()
    {
        await SaveSettingsAsync();
        var (holiday, holidayPlan) = await BucketWithPlanAsync("Holiday", 100);
        var (_, carPlan) = await BucketWithPlanAsync("Car", 500);
        var group = Guid.CreateVersion7();
        var holidayPause = Guid.CreateVersion7();
        var carPause = Guid.CreateVersion7();

        (await PausePlansAsync(Pause(group, Current, Current, "Skip", [(holidayPlan, holidayPause), (carPlan, carPause)], "Quiet month"))).ShouldBeOfType<NoContentResult>();

        var resumeGroup = Guid.CreateVersion7();
        var holidayChange = Guid.CreateVersion7();
        (await ChangePausesAsync(Change(resumeGroup, [(holidayChange, holidayPlan, holidayPause, Current, "Shift", Current.Next()), (Guid.CreateVersion7(), carPlan, carPause, Current, "Skip", Current.Next())])))
            .ShouldBeOfType<NoContentResult>();

        var page = (await JournalAsync($"?bucketId={holiday}")).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<JournalPageDto>();
        const string Empty = "\"fromBucketId\":null,\"toBucketId\":null,\"fromAmount\":null,\"toAmount\":null,\"fee\":null,\"rate\":null,\"reversedEntryId\":null,\"reversedBy\":null,\"direction\":null,\"loanId\":null,";
        page.Entries.Select(entry => entry.Id).ShouldBe([holidayChange, holidayPause, holidayPlan]);
        Json(page.Entries[0]).ShouldBe(
            "{\"id\":\"" + holidayChange + "\",\"type\":\"PlanPauseChanged\",\"occurredOn\":\"" + Day(0) + "\",\"note\":null,\"tags\":[],\"groupId\":\"" + resumeGroup + "\",\"source\":\"Manual\",\"externalId\":null,"
            + "\"bucketId\":\"" + holiday + "\",\"amount\":null," + Empty + "\"planId\":\"" + holidayPlan + "\",\"fromMonth\":\"" + Current + "\",\"toMonth\":\"" + Current.Next()
            + "\",\"pauseId\":\"" + holidayPause + "\",\"pauseMode\":\"Shift\",\"limit\":null,\"accountId\":null}");
        Json(page.Entries[1]).ShouldBe(
            "{\"id\":\"" + holidayPause + "\",\"type\":\"PlanPaused\",\"occurredOn\":\"" + Day(0) + "\",\"note\":\"Quiet month\",\"tags\":[],\"groupId\":\"" + group + "\",\"source\":\"Manual\",\"externalId\":null,"
            + "\"bucketId\":\"" + holiday + "\",\"amount\":null," + Empty + "\"planId\":\"" + holidayPlan + "\",\"fromMonth\":\"" + Current + "\",\"toMonth\":\"" + Current
            + "\",\"pauseId\":\"" + holidayPause + "\",\"pauseMode\":\"Skip\",\"limit\":null,\"accountId\":null}");

        var state = await StateAsync();
        state.FindGroup(group).Count.ShouldBe(2);
        state.FindGroup(resumeGroup).Count.ShouldBe(2);
    }

    [Fact]
    public async Task APauseFromAMonthThatHasPassed_Is422_NamingTheMonthAndThePlan_AndNothingIsWritten()
    {
        await SaveSettingsAsync();
        var (_, first) = await BucketWithPlanAsync("Holiday", 100);
        var (_, second) = await BucketWithPlanAsync("Car", 500);
        var version = (await StateAsync()).Version;

        var problem = Problem(await PausePlansAsync(Pause(Guid.CreateVersion7(), Current.Previous(), null, "Skip", [(first, Guid.CreateVersion7()), (second, Guid.CreateVersion7())])), 422);

        problem.Extensions["code"].ShouldBe("plan.past_period_changed");
        (Params(problem)["month"], Params(problem)["planId"]).ShouldBe((Current.Previous().ToString(), first.ToString()));
        (await StateAsync()).Version.ShouldBe(version);
    }

    [Fact]
    public async Task EveryLineRefusal_HasItsStatusCodeAndPlanId()
    {
        await SaveSettingsAsync();
        var (_, plan) = await BucketWithPlanAsync("Holiday", 100);
        var (_, other) = await BucketWithPlanAsync("Car", 500);
        var unknown = Guid.CreateVersion7();
        var pause = Guid.CreateVersion7();
        (await PausePlansAsync(Pause(Guid.CreateVersion7(), Current.Next(), Current.AddMonths(2), "Skip", [(plan, pause)]))).ShouldBeOfType<NoContentResult>();

        var notFound = Problem(await PausePlansAsync(Pause(Guid.CreateVersion7(), Current, Current, "Skip", [(other, Guid.CreateVersion7()), (unknown, Guid.CreateVersion7())])), 404);
        (notFound.Extensions["code"], Params(notFound)["planId"]).ShouldBe(("plan.not_found", unknown.ToString()));

        var overlaps = Problem(await PausePlansAsync(Pause(Guid.CreateVersion7(), Current.Next(), null, "Shift", [(other, Guid.CreateVersion7()), (plan, Guid.CreateVersion7())])), 422);
        (overlaps.Extensions["code"], Params(overlaps)["planId"]).ShouldBe(("plan.pause_overlaps", plan.ToString()));

        var noPause = Problem(await ChangePausesAsync(Change(Guid.CreateVersion7(), [(Guid.CreateVersion7(), other, pause, Current, "Skip", null)])), 404);
        (noPause.Extensions["code"], Params(noPause)["planId"]).ShouldBe(("plan.pause_not_found", other.ToString()));

        var months = Problem(await ChangePausesAsync(Change(Guid.CreateVersion7(), [(Guid.CreateVersion7(), plan, pause, Current.Next(), "Skip", Current)])), 400);
        (months.Extensions["code"], Params(months)["planId"]).ShouldBe(("plan.months_invalid", plan.ToString()));

        // Shared refusals name no plan.
        var future = Problem(await PausePlansAsync(Pause(Guid.CreateVersion7(), Current, Current, "Skip", [(other, Guid.CreateVersion7())], day: Day(2))), 422);
        future.Extensions["code"].ShouldBe("entry.date_in_future");
        Params(future).ShouldBeEmpty();
        var bulkMonths = Problem(await PausePlansAsync(Pause(Guid.CreateVersion7(), Current.Next(), Current, "Skip", [(other, Guid.CreateVersion7())])), 400);
        bulkMonths.Extensions["code"].ShouldBe("plan.months_invalid");
        Params(bulkMonths).ShouldBeEmpty();
    }

    [Fact]
    public async Task ARepeatedGroup_Is204_APartOrNewLinesUnderIt_Are409IdReused_AndASinglePausesIdCannotBeReused()
    {
        await SaveSettingsAsync();
        var (_, first) = await BucketWithPlanAsync("Holiday", 100);
        var (_, second) = await BucketWithPlanAsync("Car", 500);
        var (_, third) = await BucketWithPlanAsync("Other", 50);
        var group = Guid.CreateVersion7();
        var lines = new[] { (first, Guid.CreateVersion7()), (second, Guid.CreateVersion7()) };
        (await PausePlansAsync(Pause(group, Current, Current, "Skip", lines))).ShouldBeOfType<NoContentResult>();
        var version = (await StateAsync()).Version;

        (await PausePlansAsync(Pause(group, Current, Current, "Skip", lines))).ShouldBeOfType<NoContentResult>();
        Code(await PausePlansAsync(Pause(group, Current, Current, "Shift", lines)), 409).ShouldBe("entry.id_reused");
        Code(await PausePlansAsync(Pause(group, Current, Current, "Skip", [lines[0]])), 409).ShouldBe("entry.id_reused");
        Code(await PausePlansAsync(Pause(group, Current, Current, "Skip", [lines[0], lines[1], (third, Guid.CreateVersion7())])), 409).ShouldBe("entry.id_reused");
        Code(await PausePlansAsync(Pause(group, Current, Current, "Skip", [(third, Guid.CreateVersion7())])), 409).ShouldBe("entry.id_reused");
        (await StateAsync()).Version.ShouldBe(version);

        var single = Guid.CreateVersion7();
        (await PauseAsync(third, $$"""{"id":"{{single}}","from":"{{Current}}","to":"{{Current}}","mode":"Skip","occurredOn":"{{Day(0)}}"}""")).ShouldBeOfType<NoContentResult>();
        Code(await PausePlansAsync(Pause(Guid.CreateVersion7(), Current, Current, "Skip", [(first, single)])), 409).ShouldBe("entry.id_reused");

        // The changes' group the same way.
        var changeGroup = Guid.CreateVersion7();
        var changeLines = new[]
        {
            (Guid.CreateVersion7(), first, lines[0].Item2, Current, "Skip", (YearMonth?)Current.Next()),
            (Guid.CreateVersion7(), second, lines[1].Item2, Current, "Skip", (YearMonth?)Current.Next()),
        };
        (await ChangePausesAsync(Change(changeGroup, changeLines))).ShouldBeOfType<NoContentResult>();
        (await ChangePausesAsync(Change(changeGroup, changeLines))).ShouldBeOfType<NoContentResult>();
        Code(await ChangePausesAsync(Change(changeGroup, [changeLines[0]])), 409).ShouldBe("entry.id_reused");
    }

    [Theory]
    [InlineData("""{"groupId":"G","from":"M","mode":"Skip","occurredOn":"DAY","lines":[]}""", "lines", "NotEmptyValidator")]
    [InlineData("""{"groupId":"00000000-0000-0000-0000-000000000000","from":"M","mode":"Skip","occurredOn":"DAY","lines":[{"planId":"P1","pauseId":"U1"}]}""", "groupId", "NotEmptyValidator")]
    [InlineData("""{"groupId":"G","from":"M","mode":"Skip","occurredOn":"DAY","lines":[{"planId":"P1","pauseId":"U1"},{"planId":"P1","pauseId":"U2"}]}""", "lines", "DistinctPlans")]
    [InlineData("""{"groupId":"G","from":"M","mode":"Skip","occurredOn":"DAY","lines":[{"planId":"P1","pauseId":"U1"},{"planId":"P2","pauseId":"U1"}]}""", "lines", "DistinctIds")]
    [InlineData("""{"groupId":"G","from":"M","mode":"Skip","occurredOn":"DAY","lines":[{"planId":"P1","pauseId":"G"}]}""", "lines", "DistinctIds")]
    [InlineData("""{"groupId":"G","from":"M","mode":"Skip","occurredOn":"DAY","lines":[{"planId":"P1","pauseId":"U1"},{"planId":"00000000-0000-0000-0000-000000000000","pauseId":"U2"}]}""", "lines[1].planId", "NotEmptyValidator")]
    [InlineData("""{"groupId":"G","from":"M","mode":"Skip","occurredOn":"DAY","lines":[{"planId":"P1","pauseId":"00000000-0000-0000-0000-000000000000"}]}""", "lines[0].pauseId", "NotEmptyValidator")]
    [InlineData("""{"groupId":"G","from":"M","mode":"Skip","occurredOn":"DAY","lines":[{"planId":"P1","pauseId":"U1"},null]}""", "lines[1]", "NotNullValidator")]
    [InlineData("""{"groupId":"G","from":"M","mode":"Skip","occurredOn":"DAY","note":" Quiet","lines":[{"planId":"P1","pauseId":"U1"}]}""", "note", "NoSurroundingWhiteSpace")]
    [InlineData("""{"groupId":"G","from":"M","mode":"Skip","occurredOn":"DAY","tags":["a","A"],"lines":[{"planId":"P1","pauseId":"U1"}]}""", "tags", "DistinctTags")]
    [InlineData("""{"groupId":"G","from":"M","mode":"skip","occurredOn":"DAY","lines":[{"planId":"P1","pauseId":"U1"}]}""", "mode", RequestBody.UnreadableRule)]
    [InlineData("""{"groupId":"G","from":"2026-1","mode":"Skip","occurredOn":"DAY","lines":[{"planId":"P1","pauseId":"U1"}]}""", "from", RequestBody.UnreadableRule)]
    [InlineData("""{"groupId":"G","from":"M","mode":"Skip","occurredOn":"DAY","lines":[{"planId":"P1","pauseId":"U1","extra":1}]}""", "lines[0].extra", RequestBody.UnreadableRule)]
    public async Task APauseRequest_WithInvalidInput_Is400ValidationFailed_AtTheField(string template, string field, string rule)
    {
        var parameters = Parameters(await PausePlansAsync(Fill(template)), 400);

        parameters["field"].ShouldBe(field);
        parameters["rule"].ShouldBe(rule);
        (await StateAsync()).Journal.ShouldBeEmpty();
    }

    [Fact]
    public async Task APauseRequest_WithMoreThanFiftyLines_Is400TooManyLines()
    {
        var lines = string.Join(",", Enumerable.Range(0, 51).Select(_ => $$"""{"planId":"{{Guid.CreateVersion7()}}","pauseId":"{{Guid.CreateVersion7()}}"}"""));

        var parameters = Parameters(await PausePlansAsync($$"""{"groupId":"{{Guid.CreateVersion7()}}","from":"{{Current}}","mode":"Skip","occurredOn":"{{Day(0)}}","lines":[{{lines}}]}"""), 400);

        (parameters["field"], parameters["rule"]).ShouldBe(("lines", "TooManyLines"));
    }

    [Theory]
    [InlineData("""{"groupId":"G","occurredOn":"DAY","lines":[]}""", "lines", "NotEmptyValidator")]
    [InlineData("""{"groupId":"G","occurredOn":"DAY","lines":[{"id":"U1","planId":"P1","pauseId":"Q1","from":"M","mode":"Skip"},{"id":"U2","planId":"P1","pauseId":"Q1","from":"M","mode":"Skip"}]}""", "lines", "DistinctPauses")]
    [InlineData("""{"groupId":"G","occurredOn":"DAY","lines":[{"id":"U1","planId":"P1","pauseId":"Q1","from":"M","mode":"Skip"},{"id":"U1","planId":"P1","pauseId":"Q2","from":"M","mode":"Skip"}]}""", "lines", "DistinctIds")]
    [InlineData("""{"groupId":"G","occurredOn":"DAY","lines":[{"id":"G","planId":"P1","pauseId":"Q1","from":"M","mode":"Skip"}]}""", "lines", "DistinctIds")]
    [InlineData("""{"groupId":"G","occurredOn":"DAY","lines":[{"id":"U1","planId":"P1","pauseId":"Q1","from":"M","mode":"Skip"},{"id":"00000000-0000-0000-0000-000000000000","planId":"P1","pauseId":"Q2","from":"M","mode":"Skip"}]}""", "lines[1].id", "NotEmptyValidator")]
    [InlineData("""{"groupId":"G","occurredOn":"DAY","lines":[{"id":"U1","planId":"00000000-0000-0000-0000-000000000000","pauseId":"Q1","from":"M","mode":"Skip"}]}""", "lines[0].planId", "NotEmptyValidator")]
    [InlineData("""{"groupId":"G","occurredOn":"DAY","lines":[{"id":"U1","planId":"P1","pauseId":"00000000-0000-0000-0000-000000000000","from":"M","mode":"Skip"}]}""", "lines[0].pauseId", "NotEmptyValidator")]
    [InlineData("""{"groupId":"G","occurredOn":"DAY","lines":[null]}""", "lines[0]", "NotNullValidator")]
    [InlineData("""{"groupId":"G","occurredOn":"DAY","lines":[{"id":"U1","planId":"P1","pauseId":"Q1","from":"M","mode":"shift"}]}""", "lines[0].mode", RequestBody.UnreadableRule)]
    [InlineData("""{"groupId":"G","occurredOn":"DAY","lines":[{"id":"U1","planId":"P1","pauseId":"Q1","from":"2026/02","mode":"Skip"}]}""", "lines[0].from", RequestBody.UnreadableRule)]
    [InlineData("""{"groupId":"G","occurredOn":"DAY","note":" Resume","lines":[{"id":"U1","planId":"P1","pauseId":"Q1","from":"M","mode":"Skip"}]}""", "note", "NoSurroundingWhiteSpace")]
    public async Task AChangeRequest_WithInvalidInput_Is400ValidationFailed_AtTheField(string template, string field, string rule)
    {
        var parameters = Parameters(await ChangePausesAsync(Fill(template)), 400);

        parameters["field"].ShouldBe(field);
        parameters["rule"].ShouldBe(rule);
        (await StateAsync()).Journal.ShouldBeEmpty();
    }

    [Fact]
    public async Task AnotherOwner_CannotPauseOrChangeThePlansOfThisOne()
    {
        await SaveSettingsAsync();
        var (_, plan) = await BucketWithPlanAsync("Holiday", 100);
        var pause = Guid.CreateVersion7();
        (await PausePlansAsync(Pause(Guid.CreateVersion7(), Current, Current, "Skip", [(plan, pause)]))).ShouldBeOfType<NoContentResult>();
        var stranger = OwnerId.From(Guid.NewGuid());
        await SaveSettingsAsync(stranger);

        var refused = Problem(await PausePlansAsync(Pause(Guid.CreateVersion7(), Current, Current, "Skip", [(plan, Guid.CreateVersion7())]), stranger), 404);
        (refused.Extensions["code"], Params(refused)["planId"]).ShouldBe(("plan.not_found", plan.ToString()));
        var changed = Problem(await ChangePausesAsync(Change(Guid.CreateVersion7(), [(Guid.CreateVersion7(), plan, pause, Current, "Skip", null)]), stranger), 404);
        changed.Extensions["code"].ShouldBe("plan.not_found");

        (await StateAsync(stranger)).Journal.ShouldBeEmpty();
        (await StateAsync()).Journal.OfType<FinTrack.Budget.Domain.Journal.PlanPaused>().ShouldHaveSingleItem().Id.ShouldBe(pause);
    }

    [Fact]
    public void TheRoutes_ArePostOnly_AndNoOtherPostRouteMatchesThem()
    {
        var routes = typeof(PausePlansFunction).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods())
            .SelectMany(method => method.GetParameters())
            .Select(parameter => parameter.GetCustomAttribute<HttpTriggerAttribute>())
            .OfType<HttpTriggerAttribute>()
            .Where(trigger => trigger.Methods is { Length: > 0 } && trigger.Methods.Contains("post", StringComparer.OrdinalIgnoreCase))
            .Select(trigger => trigger.Route!)
            .ToList();

        var (pausesRoute, pausesMethods) = Route<PausePlansFunction>();
        var (changesRoute, changesMethods) = Route<ChangePlanPausesFunction>();
        (pausesRoute, changesRoute).ShouldBe(("v1/plans/pauses", "v1/plans/pauses/changes"));
        pausesMethods.ShouldBe(["post"]);
        changesMethods.ShouldBe(["post"]);
        foreach (var route in new[] { "v1/plans/pauses", "v1/plans/pauses/changes" })
        {
            // Another template that matches the path would answer a request meant for the bulk function, or the other way round.
            routes.Where(template => template != route && Matches(template, route)).ShouldBeEmpty($"another POST route matches {route}");
            routes.Count(template => template == route).ShouldBe(1);
        }

        // The single routes keep working next to them.
        Matches("v1/plans/{id}/pauses", "v1/plans/" + Guid.CreateVersion7() + "/pauses").ShouldBeTrue();
        Matches("v1/plans/{id}/pauses/{pauseId}", "v1/plans/" + Guid.CreateVersion7() + "/pauses/" + Guid.CreateVersion7()).ShouldBeTrue();
        routes.Where(template => Matches(template, "v1/plans/" + Guid.CreateVersion7() + "/pauses")).ShouldBe(["v1/plans/{id}/pauses"]);
    }

    private static (string? Route, string[]? Methods) Route<TFunction>()
    {
        var trigger = typeof(TFunction).GetMethod("Run")!.GetParameters().Select(parameter => parameter.GetCustomAttribute<HttpTriggerAttribute>()).OfType<HttpTriggerAttribute>().Single();
        return (trigger.Route, trigger.Methods);
    }

    // A route template matches a path when every segment is the same text, or the template's is a {parameter}; as many segments.
    private static bool Matches(string template, string path)
    {
        var left = template.Split('/');
        var right = path.Split('/');
        return left.Length == right.Length && left.Zip(right).All(pair => pair.First == pair.Second || (pair.First.StartsWith('{') && pair.First.EndsWith('}')));
    }

    private static string Day(int offset) => DateOnly.FromDateTime(DateTime.UtcNow.AddDays(offset)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // The placeholders of a template: G the group, M the current month, DAY today, P1 and P2 plans, U1 and U2 and Q1 and Q2 other IDs.
    private static string Fill(string template) => template
        .Replace("\"G\"", "\"" + Guid.CreateVersion7() + "\"", StringComparison.Ordinal)
        .Replace("\"DAY\"", "\"" + Day(0) + "\"", StringComparison.Ordinal)
        .Replace("\"M\"", "\"" + Current + "\"", StringComparison.Ordinal)
        .Replace("\"P1\"", "\"" + Guid.CreateVersion7() + "\"", StringComparison.Ordinal)
        .Replace("\"P2\"", "\"" + Guid.CreateVersion7() + "\"", StringComparison.Ordinal)
        .Replace("\"Q1\"", "\"" + Guid.CreateVersion7() + "\"", StringComparison.Ordinal)
        .Replace("\"Q2\"", "\"" + Guid.CreateVersion7() + "\"", StringComparison.Ordinal)
        .Replace("\"U1\"", "\"" + Guid.CreateVersion7() + "\"", StringComparison.Ordinal)
        .Replace("\"U2\"", "\"" + Guid.CreateVersion7() + "\"", StringComparison.Ordinal);

    // A request body with the shared months, mode and day, and each line's plan and pause.
    private static string Pause(Guid group, YearMonth from, YearMonth? to, string mode, IEnumerable<(Guid Plan, Guid Pause)> lines, string? note = null, string? day = null) =>
        "{\"groupId\":\"" + group + "\",\"from\":\"" + from + "\",\"mode\":\"" + mode + "\",\"occurredOn\":\"" + (day ?? Day(0)) + "\""
        + (to is { } last ? ",\"to\":\"" + last + "\"" : string.Empty)
        + (note is null ? string.Empty : ",\"note\":\"" + note + "\"")
        + ",\"lines\":[" + string.Join(",", lines.Select(line => "{\"planId\":\"" + line.Plan + "\",\"pauseId\":\"" + line.Pause + "\"}")) + "]}";

    private static string Change(Guid group, IEnumerable<(Guid Id, Guid Plan, Guid Pause, YearMonth From, string Mode, YearMonth? To)> lines) =>
        "{\"groupId\":\"" + group + "\",\"occurredOn\":\"" + Day(0) + "\",\"lines\":["
        + string.Join(",", lines.Select(line => "{\"id\":\"" + line.Id + "\",\"planId\":\"" + line.Plan + "\",\"pauseId\":\"" + line.Pause + "\",\"from\":\"" + line.From + "\",\"mode\":\"" + line.Mode + "\""
            + (line.To is { } to ? ",\"to\":\"" + to + "\"" : string.Empty) + "}")) + "]}";

    // The entry as JSON, without the instant it was recorded (set by the clock).
    private static string Json(JournalEntryDto entry)
    {
        var node = JsonNode.Parse(JsonSerializer.Serialize(entry, FinTrackJson.Options))!.AsObject();
        node.Remove("recordedAt");
        return node.ToJsonString();
    }

    private async Task<(Guid Bucket, Guid Plan)> BucketWithPlanAsync(string name, int amount)
    {
        var bucket = Guid.CreateVersion7();
        var plan = Guid.CreateVersion7();
        await using (var scope = await ScopeAsync())
        {
            var request = JsonRequest($$"""{"id":"{{bucket}}","name":"{{name}}","currency":"PLN","kind":"Savings"}""");
            (await ActivatorUtilities.CreateInstance<CreateBucketFunction>(scope.ServiceProvider).Run(request, Cancellation)).ShouldBeOfType<NoContentResult>();
        }

        await using (var scope = await ScopeAsync())
        {
            var request = JsonRequest($$"""{"id":"{{plan}}","bucketId":"{{bucket}}","amount":{"amount":"{{amount}}","currency":"PLN"},"validFrom":"{{Current.AddMonths(-2)}}","occurredOn":"{{Day(0)}}"}""");
            (await ActivatorUtilities.CreateInstance<CreatePlanFunction>(scope.ServiceProvider).Run(request, Cancellation)).ShouldBeOfType<NoContentResult>();
        }

        return (bucket, plan);
    }

    private Task SaveSettingsAsync() => SaveSettingsAsync(owner);

    private async Task SaveSettingsAsync(OwnerId forOwner)
    {
        await using var scope = await ScopeAsync(forOwner);
        var request = JsonRequest("""{"reportingCurrency":"PLN","timeZone":"Etc/UTC","locale":"pl-PL"}""");
        (await ActivatorUtilities.CreateInstance<SaveOwnerSettingsFunction>(scope.ServiceProvider).Run(request, Cancellation)).ShouldBeOfType<NoContentResult>();
    }

    private async Task<IActionResult> PausePlansAsync(string json, OwnerId? forOwner = null)
    {
        await using var scope = await ScopeAsync(forOwner ?? owner);
        return await ActivatorUtilities.CreateInstance<PausePlansFunction>(scope.ServiceProvider).Run(JsonRequest(json), Cancellation);
    }

    private async Task<IActionResult> ChangePausesAsync(string json, OwnerId? forOwner = null)
    {
        await using var scope = await ScopeAsync(forOwner ?? owner);
        return await ActivatorUtilities.CreateInstance<ChangePlanPausesFunction>(scope.ServiceProvider).Run(JsonRequest(json), Cancellation);
    }

    private async Task<IActionResult> PauseAsync(Guid plan, string json)
    {
        await using var scope = await ScopeAsync();
        return await ActivatorUtilities.CreateInstance<PausePlanFunction>(scope.ServiceProvider).Run(JsonRequest(json), plan.ToString(), Cancellation);
    }

    private async Task<IActionResult> JournalAsync(string query)
    {
        await using var scope = await ScopeAsync();
        var request = new DefaultHttpContext().Request;
        request.QueryString = new QueryString(query);
        return await ActivatorUtilities.CreateInstance<GetJournalFunction>(scope.ServiceProvider).Run(request, Cancellation);
    }

    private async Task<BudgetSnapshot> StateAsync(OwnerId? forOwner = null)
    {
        await using var scope = await ScopeAsync(forOwner ?? owner);
        return (await scope.ServiceProvider.GetRequiredService<BudgetStateLoader>().LoadAsync(Cancellation)).Value;
    }

    // What the worker middleware does per request: indexes once, then the owner.
    private async Task<AsyncServiceScope> ScopeAsync(OwnerId? forOwner = null)
    {
        await fixture.Services.GetRequiredService<MongoIndexRunner>().EnsureCreatedAsync(Cancellation);
        var scope = fixture.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ScopedOwnerContext>().Set(forOwner ?? owner);
        return scope;
    }

    private static HttpRequest JsonRequest(string json)
    {
        var request = new DefaultHttpContext().Request;
        request.ContentType = "application/json";
        request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return request;
    }

    private static IReadOnlyDictionary<string, object> Params(ProblemDetails problem) =>
        problem.Extensions["params"].ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>()!;

    private static IReadOnlyDictionary<string, object> Parameters(IActionResult result, int status) => Params(Problem(result, status));

    private static string Code(IActionResult result, int status) => (string)Problem(result, status).Extensions["code"]!;

    private static ProblemDetails Problem(IActionResult result, int status)
    {
        var objectResult = result.ShouldBeOfType<ObjectResult>();
        objectResult.StatusCode.ShouldBe(status);
        return objectResult.Value.ShouldBeOfType<ProblemDetails>();
    }

    // Records with lists compare by reference; the property test of a body compares what matters.
    private sealed class RequestComparer : IEqualityComparer<PausePlansRequest>
    {
        public bool Equals(PausePlansRequest? x, PausePlansRequest? y) =>
            x is not null && y is not null
            && (x.GroupId, x.From, x.Mode, x.OccurredOn, x.To, x.Note) == (y.GroupId, y.From, y.Mode, y.OccurredOn, y.To, y.Note)
            && x.Lines.SequenceEqual(y.Lines) && (x.Tags ?? []).SequenceEqual(y.Tags ?? []);

        public int GetHashCode(PausePlansRequest obj) => obj.GroupId.GetHashCode();
    }
}
