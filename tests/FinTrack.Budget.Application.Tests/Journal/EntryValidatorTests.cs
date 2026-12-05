using FinTrack.Budget.Application.Allocations;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Application.Loans;
using FinTrack.Budget.Application.Plans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FluentValidation.Results;
using ContractPauseMode = FinTrack.Budget.Contracts.V1.Plans.PauseMode;

namespace FinTrack.Budget.Application.Tests.Journal;

/// <summary>
/// The shape checks of every entry command share one set of note and tag rules (<see cref="EntryRules"/>). Each
/// validator must apply them: an invalid note or tag that slipped through would reach the domain, which treats it
/// as a bug, and the owner would see a server error instead of a field message. The phase 1b commands (loans, plans,
/// pauses, waivers, allocation) are included, with their required amount, plan ID and mode, and their destination.
/// </summary>
public class EntryValidatorTests
{
    private static readonly DateOnly Today = new(2026, 1, 15);
    private static readonly YearMonth January = new(2026, 1);

    public static TheoryData<string> Commands =>
    [
        "deposit", "transfer", "reversal", "borrow", "repayment", "repaymentPlan", "createPlan", "changePlanAmount", "pausePlan",
        "changePlanPause", "setPlanEnd", "waive", "allocate",
    ];

    public static TheoryData<string, string> CommandsWithAnAmount => new()
    {
        { "borrow", "Principal" },
        { "repayment", "Amount" },
        { "repaymentPlan", "Amount" },
        { "createPlan", "Amount" },
        { "changePlanAmount", "Amount" },
        { "waive", "Amount" },
        { "allocate", "Amount" },
    };

    public static TheoryData<string> CommandsWithAPlan => ["changePlanAmount", "pausePlan", "changePlanPause", "waive"];

    public static TheoryData<string> CommandsWithAPauseMode => ["pausePlan", "changePlanPause"];

    [Theory]
    [MemberData(nameof(Commands))]
    public void Note_WithSurroundingSpace_IsInvalid(string command) =>
        Failures(command, note: " Salary").ShouldContain(("Note", "NoSurroundingWhiteSpace"));

    [Theory]
    [MemberData(nameof(Commands))]
    public void Note_WithATab_IsInvalid(string command) =>
        Failures(command, note: "Sal" + '\t' + "ary").ShouldContain(("Note", "NoControlCharacters"));

    [Theory]
    [MemberData(nameof(Commands))]
    public void Tags_ThatRepeat_AreInvalid(string command) =>
        Failures(command, tags: ["work", "WORK"]).ShouldContain(("Tags", EntryRules.DistinctTags));

    [Theory]
    [MemberData(nameof(Commands))]
    public void Tag_WithSurroundingSpace_IsInvalid(string command) =>
        Failures(command, tags: [" work"]).ShouldContain(("Tags[0]", "NoSurroundingWhiteSpace"));

    [Theory]
    [MemberData(nameof(Commands))]
    public void TenTags_AreValid_ElevenAreTooMany(string command)
    {
        Failures(command, tags: [.. Enumerable.Range(1, 10).Select(number => $"t{number}")]).ShouldBeEmpty();
        Failures(command, tags: [.. Enumerable.Range(1, 11).Select(number => $"t{number}")]).ShouldContain(("Tags", EntryRules.TooManyTags));
    }

    [Theory]
    [MemberData(nameof(Commands))]
    public void OrdinaryCommand_IsValid(string command) =>
        Failures(command, note: "First line\nsecond line", tags: ["work", "family"]).ShouldBeEmpty();

    [Theory]
    [MemberData(nameof(CommandsWithAnAmount))]
    public void TheAmount_WhenMissing_IsInvalid(string command, string field) =>
        Failures(command, withoutAmount: true).ShouldContain((field, "NotNullValidator"));

    [Theory]
    [MemberData(nameof(CommandsWithAPlan))]
    public void ThePlanId_WhenEmpty_IsInvalid(string command) =>
        Failures(command, emptyPlan: true).ShouldBe([("PlanId", "NotEmptyValidator")]);

    [Theory]
    [MemberData(nameof(CommandsWithAPauseMode))]
    public void TheMode_WhenNotDefined_IsInvalid(string command) =>
        Failures(command, undefinedMode: true).ShouldBe([("Mode", "EnumValidator")]);

    [Fact]
    public void ABorrow_MayLeaveToABucketOrToUnallocated_ButNotBoth()
    {
        var money = Money.From(10m, Currency.Pln);
        var validator = new AddBorrowValidator();

        Pairs(validator.Validate(new AddBorrow(Guid.CreateVersion7(), Guid.CreateVersion7(), money, Today, Guid.CreateVersion7(), null, null, []))).ShouldBeEmpty();
        Pairs(validator.Validate(new AddBorrow(Guid.CreateVersion7(), Guid.CreateVersion7(), money, Today, null, Currency.Pln, null, []))).ShouldBeEmpty();
        Pairs(validator.Validate(new AddBorrow(Guid.CreateVersion7(), Guid.CreateVersion7(), money, Today, Guid.CreateVersion7(), Currency.Pln, null, [])))
            .ShouldBe([("ToBucketId", EntryRules.AtMostOneTarget)]);
    }

    [Fact]
    public void Transfer_WithoutItsAmounts_IsInvalid()
    {
        var failures = Pairs(new AddTransferValidator().Validate(
            new AddTransfer(Guid.CreateVersion7(), null!, null!, null, Today, Guid.CreateVersion7(), null, Guid.CreateVersion7(), null, null, [])));

        failures.ShouldContain(("FromAmount", "NotNullValidator"));
        failures.ShouldContain(("ToAmount", "NotNullValidator"));
    }

    [Fact]
    public void Deposit_WithoutAnAmount_IsInvalid() =>
        Pairs(new AddDepositValidator().Validate(new AddDeposit(Guid.CreateVersion7(), null!, Today, Guid.CreateVersion7(), null, null, [])))
            .ShouldContain(("Amount", "NotNullValidator"));

    private static List<(string Field, string Rule)> Failures(
        string command,
        string? note = null,
        IReadOnlyList<string>? tags = null,
        bool withoutAmount = false,
        bool emptyPlan = false,
        bool undefinedMode = false)
    {
        var money = Money.From(10m, Currency.Pln);
        var amount = withoutAmount ? null! : money;
        var plan = emptyPlan ? Guid.Empty : Guid.CreateVersion7();
        var mode = undefinedMode ? (ContractPauseMode)7 : ContractPauseMode.Skip;
        var tagList = tags ?? [];
        var result = command switch
        {
            "deposit" => new AddDepositValidator().Validate(new AddDeposit(Guid.CreateVersion7(), money, Today, Guid.CreateVersion7(), null, note, tagList)),
            "transfer" => new AddTransferValidator().Validate(
                new AddTransfer(Guid.CreateVersion7(), money, money, null, Today, Guid.CreateVersion7(), null, Guid.CreateVersion7(), null, note, tagList)),
            "borrow" => new AddBorrowValidator().Validate(new AddBorrow(Guid.CreateVersion7(), Guid.CreateVersion7(), amount, Today, null, null, note, tagList)),
            "repayment" => new AddRepaymentValidator().Validate(new AddRepayment(Guid.CreateVersion7(), Guid.CreateVersion7(), amount, Today, null, null, note, tagList)),
            "repaymentPlan" => new SetRepaymentPlanValidator().Validate(new SetRepaymentPlan(Guid.CreateVersion7(), Guid.CreateVersion7(), amount, January, Today, note, tagList)),
            "createPlan" => new CreatePlanValidator().Validate(new CreatePlan(Guid.CreateVersion7(), Guid.CreateVersion7(), amount, January, null, Today, note, tagList)),
            "changePlanAmount" => new ChangePlanAmountValidator().Validate(new ChangePlanAmount(Guid.CreateVersion7(), plan, amount, January, Today, note, tagList)),
            "pausePlan" => new PausePlanValidator().Validate(new PausePlan(Guid.CreateVersion7(), plan, January, null, mode, Today, note, tagList)),
            "changePlanPause" => new ChangePlanPauseValidator().Validate(new ChangePlanPause(Guid.CreateVersion7(), plan, Guid.CreateVersion7(), January, null, mode, Today, note, tagList)),
            "setPlanEnd" => new SetPlanEndValidator().Validate(new SetPlanEnd(Guid.CreateVersion7(), Guid.CreateVersion7(), null, Today, note, tagList)),
            "waive" => new WaiveShortfallValidator().Validate(new WaiveShortfall(Guid.CreateVersion7(), plan, amount, Today, note ?? "Agreed", tagList)),
            "allocate" => new AllocatePaymentValidator().Validate(new AllocatePayment(
                Guid.CreateVersion7(), amount, Today, [new AllocationLine(Guid.CreateVersion7(), money, null, null, Guid.CreateVersion7(), null)], null, null, note, tagList)),
            "reversal" => new ReverseEntryValidator().Validate(new ReverseEntry(Guid.CreateVersion7(), Guid.CreateVersion7(), Today, note, tagList)),
            _ => throw new ArgumentOutOfRangeException(nameof(command)),
        };
        return Pairs(result);
    }

    private static List<(string Field, string Rule)> Pairs(ValidationResult result) =>
        [.. result.Errors.Select(error => (error.PropertyName, error.ErrorCode))];
}
