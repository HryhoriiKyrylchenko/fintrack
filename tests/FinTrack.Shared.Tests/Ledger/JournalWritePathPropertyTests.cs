using CsCheck;
using FinTrack.Shared.Kernel.Results;
using FluentResults;

namespace FinTrack.Shared.Tests.Ledger;

/// <summary>Invariant 13 on the write path itself: the same command again changes nothing and answers the same.</summary>
public class JournalWritePathPropertyTests
{
    private static readonly string[] SampleTexts = ["tea", "milk", "bread"];

    // A command as the validators let it through: several entries always have a group, one entry may.
    private static readonly Gen<Command> Commands =
        Gen.Select(OneOf(SampleTexts).Array[1, 5], Gen.Bool)
            .Select((texts, grouped) => new Command(texts, grouped || texts.Length > 1));

    /// <summary>How a second command under the IDs of a stored one differs from it.</summary>
    private enum Change
    {
        Text,
        Group,
        Shorter,
        Longer,
        NewEntries,
    }

    [Fact]
    public async Task ARepeat_WritesNothing_AndGivesTheSameAnswer_AlsoWhenTheFirstWasRefused() =>
        await Gen.Select(Commands.Array[1, 4], Gen.Int[0, 3], OneOf(Refusal.None, Refusal.Rules, Refusal.Entry, Refusal.Replay), Gen.Bool)
            .SampleAsync(async (commands, chosen, refusal, backwards) =>
            {
                var ledger = new JotLedger();
                var index = chosen % commands.Length;
                for (var other = 0; other < commands.Length; other++)
                {
                    if (other != index)
                    {
                        (await SendAsync(ledger, commands[other], other)).IsSuccess.ShouldBeTrue();
                    }
                }

                Refuse(ledger, refusal);
                var first = await SendAsync(ledger, commands[index], index);
                var stored = ledger.Journal.ToList();
                var version = ledger.Version;

                // Later, and in any order of its entries; a write that was accepted is not judged again, whatever the rules say now.
                ledger.Now = ledger.Now.AddMinutes(5);
                if (refusal == Refusal.None)
                {
                    ledger.RulesFailure = AppError.BusinessRule("jot.rule");
                }

                var again = await SendAsync(ledger, commands[index], index, backwards);

                first.IsSuccess.ShouldBe(refusal == Refusal.None);
                Codes(again).ShouldBe(Codes(first));
                ledger.Journal.ShouldBe(stored);
                ledger.Version.ShouldBe(version);
            });

    [Fact]
    public async Task ADifferentCommandUnderStoredIds_IsAReusedId_AndWritesNothing() =>
        await Commands.SelectMany(command => OneOf(ChangesOf(command)).Select(Gen.Int[0, 4], (change, position) => (command, change, position % command.Texts.Length)))
            .SampleAsync(async (command, change, position) =>
            {
                var ledger = new JotLedger();
                await SendAsync(ledger, command, 0);
                var stored = ledger.Journal.ToList();
                var ids = Ids(command, 0);
                Guid? group = command.Grouped ? JotIds.Group(0) : null;

                var again = change switch
                {
                    Change.Text => await ledger.WriteAsync(ids, group, [.. command.Texts.Select((text, index) => index == position ? text + "!" : text)]),
                    Change.Group => await ledger.WriteAsync(ids, JotIds.Group(99), command.Texts),
                    Change.Shorter => await ledger.WriteAsync([.. ids.Where((_, index) => index != position)], group, [.. command.Texts.Where((_, index) => index != position)]),
                    Change.Longer => await ledger.WriteAsync([.. ids, JotIds.Entry(999)], group, [.. command.Texts, "tea"]),
                    _ => await ledger.WriteAsync([JotIds.Entry(999)], group, "tea"),
                };

                Codes(again).ShouldBe([JotLedger.ReusedCode]);
                ledger.Journal.ShouldBe(stored);
                ledger.Commits.Count.ShouldBe(1);
            });

    private enum Refusal
    {
        None,
        Rules,
        Entry,
        Replay,
    }

    // The changes that need a group, or several entries, are left out where the command has none.
    private static Change[] ChangesOf(Command command) => command switch
    {
        { Texts.Length: > 1 } => [Change.Text, Change.Group, Change.Shorter, Change.Longer, Change.NewEntries],
        { Grouped: true } => [Change.Text, Change.Group, Change.Longer, Change.NewEntries],
        _ => [Change.Text, Change.Group],
    };

    private static void Refuse(JotLedger ledger, Refusal refusal)
    {
        switch (refusal)
        {
            case Refusal.Rules:
                ledger.RulesFailure = AppError.BusinessRule("jot.rule");
                break;
            case Refusal.Entry:
                ledger.Refusals[0] = [AppError.Validation("jot.refused")];
                break;
            case Refusal.Replay:
                ledger.ReplayFailure = AppError.BusinessRule("jot.replay");
                break;
        }
    }

    private static ValueTask<Result> SendAsync(JotLedger ledger, Command command, int number, bool backwards = false)
    {
        var ids = Ids(command, number);
        return ledger.WriteAsync(
            backwards ? [.. ids.Reverse()] : ids,
            command.Grouped ? JotIds.Group(number) : null,
            backwards ? [.. command.Texts.Reverse()] : command.Texts);
    }

    private static IReadOnlyList<Guid> Ids(Command command, int number) => [.. command.Texts.Select((_, index) => JotIds.Entry((number * 10) + index))];

    private static List<string> Codes(Result result) => [.. result.Errors.Cast<AppError>().Select(error => error.Code)];

    private static Gen<T> OneOf<T>(params T[] values) => Gen.Int[0, values.Length - 1].Select(index => values[index]);

    private sealed record Command(string[] Texts, bool Grouped)
    {
        public override string ToString() => $"[{string.Join(", ", Texts)}]{(Grouped ? " grouped" : "")}";
    }
}
