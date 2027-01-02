using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;

namespace FinTrack.Shared.Tests.Ledger;

/// <summary>The one order of a journal write (ARCHITECTURE 2.3, plan 2c E19), on an invented ledger.</summary>
public class JournalWritePathTests
{
    private static readonly string[] EveryStep = ["load", "today", "draft", "repeat", "replay", "commit"];

    private static readonly Guid NotVersion7 = Guid.Parse("0193a1b2-c3d4-4e5f-8a9b-000000000001");

    /// <summary>The steps of a write that can refuse it, in their order.</summary>
    public enum Step
    {
        Ids,
        Load,
        Today,
        Draft,
        DraftCheck,
        Repeat,
        Rules,
        EntryRules,
        Replay,
        Commit,
    }

    private readonly JotLedger ledger = new();

    [Fact]
    public async Task AWrite_TakesEveryStepOnce_InTheirOrder()
    {
        var result = await ledger.WriteAsync(JotIds.Entries(1, 2), JotIds.Group(1), "tea", "milk");

        result.IsSuccess.ShouldBeTrue();
        ledger.Log.ShouldBe(EveryStep);
    }

    // The steps from the given one on all refuse: the answer is the first one's, so this pins the order of every pair of neighbours.
    [Theory]
    [InlineData(Step.Ids, ErrorCodes.IdInvalid, ErrorKind.Validation, 0)]
    [InlineData(Step.Load, "jot.not_loaded", ErrorKind.Conflict, 1)]
    [InlineData(Step.Today, "jot.no_today", ErrorKind.NotFound, 2)]
    [InlineData(Step.Draft, "jot.no_target", ErrorKind.NotFound, 3)]
    [InlineData(Step.DraftCheck, null, null, 3)]
    [InlineData(Step.Repeat, JotLedger.ReusedCode, ErrorKind.Conflict, 4)]
    [InlineData(Step.Rules, "jot.rule", ErrorKind.BusinessRule, 4)]
    [InlineData(Step.EntryRules, "jot.refused", ErrorKind.Validation, 4)]
    [InlineData(Step.Replay, "jot.replay", ErrorKind.BusinessRule, 5)]
    [InlineData(Step.Commit, ErrorCodes.ConcurrencyConflict, ErrorKind.Conflict, 6)]
    public async Task ARefusedStep_IsTheAnswer_AndNothingAfterItRuns(Step first, string? code, ErrorKind? kind, int stepsTaken)
    {
        RefuseFrom(first);
        IReadOnlyList<Guid> ids = first == Step.Ids ? [NotVersion7] : JotIds.Entries(1);
        var write = async () => await ledger.WriteAsync(ids, null, "tea");

        if (code is null)
        {
            await Should.ThrowAsync<InvalidOperationException>(write);
        }
        else
        {
            (await write()).ShouldFailWith(code, kind.ShouldNotBeNull());
        }

        ledger.Log.ShouldBe(EveryStep.Take(stepsTaken));
        ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheCommit_HoldsTheLedgersName_TheVersionRead_TheEntriesInOrder_AndTheDocumentsToSave()
    {
        var saved = TestDocuments.Aggregate();
        ledger.Saves.Add(saved);

        // The IDs fall, so an order by ID would show.
        await ledger.WriteAsync(JotIds.Entries(3, 1, 2), JotIds.Group(1), "tea", "milk", "bread");

        var commit = ledger.Commits.ShouldHaveSingleItem();
        commit.Ledger.ShouldBe(JotLedger.Name);
        commit.ExpectedVersion.ShouldBe(7);
        commit.Appends.Cast<Jot>().Select(jot => jot.Text).ShouldBe(["tea", "milk", "bread"]);
        commit.Appends.Select(jot => jot.Id).ShouldBe(JotIds.Entries(3, 1, 2));
        commit.Saves.ShouldBe([saved]);
        commit.Events.ShouldBeEmpty();
        commit.HandledEvent.ShouldBeNull();
    }

    [Fact]
    public async Task TheDraft_GetsTheStateRead_TheIds_TheGroup_AndOneMoment()
    {
        await ledger.WriteAsync(JotIds.Entries(1, 2), JotIds.Group(1), "tea", "milk");

        var input = ledger.Input.ShouldNotBeNull();
        input.State.Version.ShouldBe(7);
        input.EntryIds.Select(id => id.Value).ShouldBe(JotIds.Entries(1, 2));
        input.GroupId.ShouldBe(JotIds.Group(1));
        input.Today.ShouldBe(JotLedger.Today);
        input.Now.ShouldBe(TestDocuments.Now);
    }

    [Fact]
    public async Task TheReplayChecks_GetEveryNewEntry_InOrder()
    {
        await ledger.WriteAsync(JotIds.Entries(2, 1), JotIds.Group(1), "tea", "milk");

        ledger.Replayed.ShouldNotBeNull().Select(jot => jot.Id).ShouldBe(JotIds.Entries(2, 1));
    }

    [Fact]
    public async Task AContextWithoutReplayChecks_CommitsAfterTheEntriesRules()
    {
        ledger.HasReplayChecks = false;

        (await ledger.WriteAsync(JotIds.Entries(1), null, "tea")).IsSuccess.ShouldBeTrue();

        ledger.Log.ShouldBe(["load", "today", "draft", "repeat", "commit"]);
        ledger.Commits.Count.ShouldBe(1);
    }

    [Fact]
    public async Task OneEntry_MayHaveAGroup()
    {
        (await ledger.WriteAsync(JotIds.Entries(1), JotIds.Group(1), "tea")).IsSuccess.ShouldBeTrue();

        ledger.Journal.ShouldHaveSingleItem().GroupId.ShouldBe(JotIds.Group(1));
    }

    [Fact]
    public async Task AnyIdThatIsNotVersion7_IsInvalid_AndNothingIsLoaded()
    {
        (await ledger.WriteAsync([JotIds.Entry(1), NotVersion7], JotIds.Group(1), "tea", "milk")).ShouldFailWith(ErrorCodes.IdInvalid, ErrorKind.Validation);
        (await ledger.WriteAsync(JotIds.Entries(1), NotVersion7, "tea")).ShouldFailWith(ErrorCodes.IdInvalid, ErrorKind.Validation);
        (await ledger.WriteAsync(JotIds.Entries(1), Guid.Empty, "tea")).ShouldFailWith(ErrorCodes.IdInvalid, ErrorKind.Validation);

        ledger.Log.ShouldBeEmpty();
    }

    [Fact]
    public async Task ARepeat_Succeeds_AndWritesNothing_EvenWhenEveryRuleWouldNowRefuseIt()
    {
        await WriteStoredGroupAsync();
        ledger.Now = ledger.Now.AddHours(1);
        ledger.RulesFailure = AppError.BusinessRule("jot.rule");
        ledger.ReplayFailure = AppError.BusinessRule("jot.replay");
        ledger.Conflict = true;
        ledger.Log.Clear();

        (await ledger.WriteAsync(JotIds.Entries(1, 2), JotIds.Group(1), "tea", "milk")).IsSuccess.ShouldBeTrue();

        ledger.Log.ShouldBe(["load", "today", "draft", "repeat"]);
        ledger.Commits.Count.ShouldBe(1);
    }

    [Fact]
    public async Task ARepeatOfAnEntryWrittenAlone_Succeeds_AndUnderAGroupItIsAReusedId()
    {
        await ledger.WriteAsync(JotIds.Entries(1), null, "tea");

        (await ledger.WriteAsync(JotIds.Entries(1), null, "tea")).IsSuccess.ShouldBeTrue();
        (await ledger.WriteAsync(JotIds.Entries(1), JotIds.Group(1), "tea")).ShouldFailWith(JotLedger.ReusedCode, ErrorKind.Conflict);

        ledger.Commits.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData("a changed entry", new[] { 1, 2 }, new[] { "tea", "cream" })]
    [InlineData("a part of the group", new[] { 1 }, new[] { "tea" })]
    [InlineData("a longer group", new[] { 1, 2, 3 }, new[] { "tea", "milk", "bread" })]
    [InlineData("one new ID among the stored", new[] { 1, 3 }, new[] { "tea", "milk" })]
    [InlineData("new entries under the stored group ID", new[] { 3, 4 }, new[] { "tea", "milk" })]
    public async Task AnythingElseUnderStoredIds_IsAReusedId_AndWritesNothing(string why, int[] entries, string[] texts)
    {
        await WriteStoredGroupAsync();

        var result = await ledger.WriteAsync(JotIds.Entries(entries), JotIds.Group(1), texts);

        result.IsFailed.ShouldBeTrue(why);
        result.ShouldFailWith(JotLedger.ReusedCode, ErrorKind.Conflict);
        ledger.Commits.Count.ShouldBe(1, why);
    }

    [Fact]
    public async Task StoredEntriesUnderAnotherGroupId_AreAReusedId()
    {
        await WriteStoredGroupAsync();

        (await ledger.WriteAsync(JotIds.Entries(1, 2), JotIds.Group(2), "tea", "milk")).ShouldFailWith(JotLedger.ReusedCode, ErrorKind.Conflict);
    }

    [Fact]
    public async Task AStoredId_WhoseNewEntryCannotBeBuilt_IsAReusedId_NotTheEntrysRefusal()
    {
        await WriteStoredGroupAsync();
        ledger.Refusals[1] = [AppError.Validation("jot.refused")];

        (await ledger.WriteAsync(JotIds.Entries(1, 2), JotIds.Group(1), "tea", "milk")).ShouldFailWith(JotLedger.ReusedCode, ErrorKind.Conflict);
    }

    [Fact]
    public async Task AFailedDraft_WinsOverTheRepeatCheck()
    {
        await WriteStoredGroupAsync();
        ledger.DraftFailure = AppError.NotFound("jot.no_target");

        (await ledger.WriteAsync(JotIds.Entries(1, 2), JotIds.Group(1), "tea", "milk")).ShouldFailWith("jot.no_target", ErrorKind.NotFound);
    }

    [Fact]
    public async Task ABrokenRule_HidesTheEntriesOwnRefusals()
    {
        ledger.RulesFailure = AppError.BusinessRule("jot.rule");
        ledger.Refusals[0] = [AppError.Validation("jot.refused")];

        (await ledger.WriteAsync(JotIds.Entries(1), null, "tea")).ShouldFailWith("jot.rule", ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task TheEntriesOwnRefusals_AreAllCollected_TheFirstEntrysFirst_EachAsOftenAsItOccurs()
    {
        RefuseTwoOfThreeEntries();

        var result = await ledger.WriteAsync(JotIds.Entries(1, 2, 3), JotIds.Group(1), "tea", "milk", "bread");

        Listed(result.Errors).ShouldBe(["jot.long 5", "jot.blank ", "jot.long 5", "jot.long 6"]);
        ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task WhenTheDraftAsksForIt_ARefusalIsListedOnce_AndOneWithOtherParametersStays()
    {
        RefuseTwoOfThreeEntries();
        ledger.ListRefusalsOnce = true;

        var result = await ledger.WriteAsync(JotIds.Entries(1, 2, 3), JotIds.Group(1), "tea", "milk", "bread");

        Listed(result.Errors).ShouldBe(["jot.long 5", "jot.blank ", "jot.long 6"]);
    }

    [Fact]
    public async Task WhenRefusalsAreListedOnce_TheOrderOfParametersDoesNotMatter_AndTheKindDoes()
    {
        ledger.Refusals[0] = [AppError.Validation("jot.long", ("max", 5), ("line", 1)), AppError.Validation("jot.blank")];
        ledger.Refusals[1] = [AppError.Validation("jot.long", ("line", 1), ("max", 5)), AppError.BusinessRule("jot.blank")];
        ledger.ListRefusalsOnce = true;

        var result = await ledger.WriteAsync(JotIds.Entries(1, 2), JotIds.Group(1), "tea", "milk");

        result.Errors.Cast<AppError>().Select(error => (error.Code, error.Kind)).ShouldBe(
            [("jot.long", ErrorKind.Validation), ("jot.blank", ErrorKind.Validation), ("jot.blank", ErrorKind.BusinessRule)]);
    }

    [Fact]
    public async Task ListingRefusalsOnce_ChangesNothing_WhenNoEntryIsRefused()
    {
        ledger.ListRefusalsOnce = true;

        (await ledger.WriteAsync(JotIds.Entries(1, 2), JotIds.Group(1), "tea", "milk")).IsSuccess.ShouldBeTrue();

        ledger.Journal.Count.ShouldBe(2);
    }

    [Fact]
    public async Task TheCallersCancellation_ReachesEveryRead_AndIsPassedOnFromTheCommit()
    {
        using var source = new CancellationTokenSource();
        ledger.Token = source.Token;
        await source.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(async () => await ledger.WriteAsync(JotIds.Entries(1), null, "tea"));

        ledger.Tokens.ShouldBe([source.Token, source.Token, source.Token]);
        ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task IdsOfTheWrongShape_AreABug_AndNothingIsLoaded()
    {
        (await ShapeBugAsync([], null)).ShouldBe("entryIds");
        (await ShapeBugAsync(JotIds.Entries(1, 1), JotIds.Group(1))).ShouldBe("entryIds");
        (await ShapeBugAsync(JotIds.Entries(1, 2), null)).ShouldBe("groupId");

        ledger.Log.ShouldBeEmpty();
    }

    [Fact]
    public async Task ACallWithoutIdsOrADraft_IsABug()
    {
        var token = TestContext.Current.CancellationToken;

        (await Should.ThrowAsync<ArgumentNullException>(async () => await ledger.WriteAsync(null!, null))).ParamName.ShouldBe("entryIds");
        (await Should.ThrowAsync<ArgumentNullException>(async () => await ledger.Path().WriteAsync(JotIds.Entries(1), null, null!, token))).ParamName.ShouldBe("draft");
    }

    [Theory]
    [InlineData("an entry is missing")]
    [InlineData("one entry too many")]
    [InlineData("another order")]
    [InlineData("another group")]
    [InlineData("no group")]
    public async Task ADraftThatDoesNotMatchItsIds_IsABug_AndWritesNothing(string bug)
    {
        ledger.Distort = jots => bug switch
        {
            "an entry is missing" => [jots[0]],
            "one entry too many" => [.. jots, jots[0] with { Id = JotIds.Entry(3) }],
            "another order" => [jots[1], jots[0]],
            "another group" => [jots[0], jots[1] with { GroupId = JotIds.Group(2) }],
            _ => [jots[0], jots[1] with { GroupId = null }],
        };

        await Should.ThrowAsync<InvalidOperationException>(async () => await ledger.WriteAsync(JotIds.Entries(1, 2), JotIds.Group(1), "tea", "milk"));

        ledger.Commits.ShouldBeEmpty();
    }

    private async Task WriteStoredGroupAsync() =>
        (await ledger.WriteAsync(JotIds.Entries(1, 2), JotIds.Group(1), "tea", "milk")).IsSuccess.ShouldBeTrue();

    private void RefuseTwoOfThreeEntries()
    {
        ledger.Refusals[0] = [AppError.Validation("jot.long", ("max", 5)), AppError.Validation("jot.blank")];
        ledger.Refusals[2] = [AppError.Validation("jot.long", ("max", 5)), AppError.Validation("jot.long", ("max", 6))];
    }

    private static IEnumerable<string> Listed(IEnumerable<FluentResults.IError> errors) =>
        errors.Cast<AppError>().Select(error => $"{error.Code} {string.Join(';', error.Parameters.Values)}");

    private async Task<string?> ShapeBugAsync(IReadOnlyList<Guid> ids, Guid? groupId) =>
        (await Should.ThrowAsync<ArgumentException>(async () => await ledger.WriteAsync(ids, groupId, "tea", "milk"))).ParamName;

    private void RefuseFrom(Step first)
    {
        ledger.LoadFailure = first <= Step.Load ? AppError.Conflict("jot.not_loaded") : null;
        ledger.TodayFailure = first <= Step.Today ? AppError.NotFound("jot.no_today") : null;
        ledger.DraftFailure = first <= Step.Draft ? AppError.NotFound("jot.no_target") : null;
        if (first <= Step.DraftCheck)
        {
            ledger.Distort = jots => [.. jots, .. jots];
        }

        if (first <= Step.Repeat)
        {
            ledger.Journal.Add(new Jot(JotIds.Entry(1), null, "stored", TestDocuments.Now));
        }

        ledger.RulesFailure = first <= Step.Rules ? AppError.BusinessRule("jot.rule") : null;
        if (first <= Step.EntryRules)
        {
            ledger.Refusals[0] = [AppError.Validation("jot.refused")];
        }

        ledger.ReplayFailure = first <= Step.Replay ? AppError.BusinessRule("jot.replay") : null;
        ledger.Conflict = true;
    }
}
