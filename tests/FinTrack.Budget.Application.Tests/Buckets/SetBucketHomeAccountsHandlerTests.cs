using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Domain;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;
using DomainBucket = FinTrack.Budget.Domain.Buckets.Bucket;
using DomainKind = FinTrack.Budget.Domain.Buckets.BucketKind;
using DomainProfile = FinTrack.Budget.Domain.Buckets.InvestmentProfile;
using DomainStatus = FinTrack.Budget.Domain.Buckets.BucketStatus;
using DomainRole = FinTrack.Budget.Domain.Buckets.BucketSystemRole;
using AccountStatus = FinTrack.Accounts.Domain.Accounts.AccountStatus;

namespace FinTrack.Budget.Application.Tests.Buckets;

/// <summary>
/// <c>SetBucketHomeAccounts</c> (plan 2 step 20, C24) against in-memory fakes: a document edit under the version read first, the checks in
/// the documented order, the accounts read through the mediator (Accounts' real query handler), nothing written for the same set.
/// </summary>
public class SetBucketHomeAccountsHandlerTests
{
    private static readonly Guid First = Guid.Parse("0190a1b2-0000-7000-8000-00000000000a");
    private static readonly Guid Second = Guid.Parse("0190a1b2-0000-7000-8000-00000000000b");
    private static readonly Guid Third = Guid.Parse("0190a1b2-0000-7000-8000-00000000000c");

    private readonly CallLog log = new();
    private readonly FakeLedger ledger;
    private readonly FakeBudgetStore store;
    private readonly AccountsSide accounts;

    public SetBucketHomeAccountsHandlerTests()
    {
        ledger = new FakeLedger(log);
        store = new FakeBudgetStore(log);
        // Accounts asks Budget for the owner's settings (its "today"); that read has its own log, so this test's call order stays its own.
        var settingsLog = new CallLog();
        var settingsStore = new FakeBudgetStore(settingsLog) { Settings = StoredSettings.Of(Currency.Pln, "Europe/Warsaw", "pl-PL") };
        accounts = new AccountsSide(log, () => new BudgetStateLoader(new FakeLedger(settingsLog), settingsStore));
        accounts.Store(StoredAccounts.Of(First, "Bank", Currency.Pln));
        accounts.Store(StoredAccounts.Of(Second, "Cash", Currency.Pln));
        accounts.Store(StoredAccounts.Of(Third, "Euro", Currency.Eur));
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheSet_IsCommittedInAscendingOrder_UnderTheVersionReadFirst()
    {
        ledger.Version = 7;
        var bucket = AddBucket();

        var result = await Handle(new SetBucketHomeAccounts(bucket.Id, [Second, First]));

        result.IsSuccess.ShouldBeTrue();
        log.Calls.ShouldBe(["version", "settings", "buckets", "journal", "version", "accounts", "commit"]);
        var commit = ledger.Commits.ShouldHaveSingleItem();
        commit.ExpectedVersion.ShouldBe(7);
        var saved = commit.Saves.ShouldHaveSingleItem().ShouldBeOfType<DomainBucket>();
        saved.Id.ShouldBe(bucket.Id);
        saved.Version.ShouldBe(bucket.Version);
        saved.HomeAccountIds.ShouldBe([First, Second]);
        commit.Appends.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheSameSet_InAnotherOrder_WritesNothing()
    {
        var bucket = AddBucket(homeAccounts: [First, Second]);

        var result = await Handle(new SetBucketHomeAccounts(bucket.Id, [Second, First]));

        result.IsSuccess.ShouldBeTrue();
        ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task AnEmptyList_ClearsTheSet_WithoutAskingAccounts()
    {
        var bucket = AddBucket(homeAccounts: [First]);

        var result = await Handle(new SetBucketHomeAccounts(bucket.Id, []));

        result.IsSuccess.ShouldBeTrue();
        log.Calls.ShouldNotContain("accounts");
        ledger.Commits.ShouldHaveSingleItem().Saves.ShouldHaveSingleItem().ShouldBeOfType<DomainBucket>().HomeAccountIds.ShouldBeEmpty();
    }

    [Fact]
    public async Task AnEmptyList_OnABucketWithoutAccounts_WritesNothing()
    {
        var bucket = AddBucket();

        (await Handle(new SetBucketHomeAccounts(bucket.Id, []))).IsSuccess.ShouldBeTrue();

        ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task AnArchivedAccount_CannotBeNamed()
    {
        accounts.Store(StoredAccounts.Of(Guid.Parse("0190a1b2-0000-7000-8000-00000000000d"), "Old", Currency.Pln, status: AccountStatus.Archived));
        var bucket = AddBucket();

        var result = await Handle(new SetBucketHomeAccounts(bucket.Id, [Guid.Parse("0190a1b2-0000-7000-8000-00000000000d")]));

        result.ShouldFailWith(BudgetErrorCodes.AccountArchived, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task UnallocatedMayHaveHomeAccounts()
    {
        var unallocated = StoredBuckets.Of(Guid.CreateVersion7(), null, Currency.Pln, FakeClock.DefaultStart, DomainStatus.Active, DomainKind.Savings, null, DomainRole.Unallocated);
        store.Buckets.Add(unallocated);

        (await Handle(new SetBucketHomeAccounts(unallocated.Id, [First]))).IsSuccess.ShouldBeTrue();

        ledger.Commits.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task AnUnknownBucket_IsNotFound_BeforeAnythingElse()
    {
        var result = await Handle(new SetBucketHomeAccounts(Guid.CreateVersion7(), [First, First]));

        result.ShouldFailWith(BudgetErrorCodes.BucketNotFound, ErrorKind.NotFound);
        log.Calls.ShouldNotContain("accounts");
    }

    [Fact]
    public async Task AnArchivedBucket_IsRefused_BeforeTheListIsChecked()
    {
        var bucket = AddBucket(status: DomainStatus.Archived);

        var result = await Handle(new SetBucketHomeAccounts(bucket.Id, [First, First]));

        result.ShouldFailWith(BudgetErrorCodes.BucketArchived, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task AnInvestmentBucket_IsRefused_BeforeTheListIsChecked()
    {
        var bucket = AddBucket(kind: DomainKind.Investment, profile: DomainProfile.Crypto);

        var result = await Handle(new SetBucketHomeAccounts(bucket.Id, [First, First]));

        result.ShouldFailWith(BudgetErrorCodes.BucketHomeAccountsNotAllowed, ErrorKind.BusinessRule);
        ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task ADuplicate_IsAValidationFailure_BeforeAnAccountIsLookedUp()
    {
        var bucket = AddBucket();

        var result = await Handle(new SetBucketHomeAccounts(bucket.Id, [Guid.CreateVersion7(), First, First]));

        var error = result.ShouldFailWith(ErrorCodes.ValidationFailed, ErrorKind.Validation);
        error.Parameters["field"].ShouldBe("accountIds");
        error.Parameters["rule"].ShouldBe(HomeAccountsRules.DistinctAccounts);
        log.Calls.ShouldNotContain("accounts");
    }

    [Fact]
    public async Task MoreThanTenAccounts_IsAValidationFailure_AndTenIsNot()
    {
        var bucket = AddBucket();
        var eleven = Enumerable.Range(0, 11).Select(_ => Guid.CreateVersion7()).ToList();

        var tooMany = await Handle(new SetBucketHomeAccounts(bucket.Id, eleven));
        var ten = await Handle(new SetBucketHomeAccounts(bucket.Id, [.. eleven.Take(10)]));

        tooMany.ShouldFailWith(ErrorCodes.ValidationFailed, ErrorKind.Validation).Parameters["rule"].ShouldBe(HomeAccountsRules.MaxAccounts);
        ten.ShouldFailWith(BudgetErrorCodes.AccountNotFound, ErrorKind.NotFound);
    }

    [Fact]
    public async Task TheAccounts_AreCheckedInTheOrderGiven_AndTheFirstFailureAnswers()
    {
        var bucket = AddBucket();

        var currencyFirst = await Handle(new SetBucketHomeAccounts(bucket.Id, [Third, Guid.CreateVersion7()]));
        var missingFirst = await Handle(new SetBucketHomeAccounts(bucket.Id, [Guid.CreateVersion7(), Third]));

        currencyFirst.ShouldFailWith(BudgetErrorCodes.AccountCurrencyMismatch, ErrorKind.BusinessRule);
        missingFirst.ShouldFailWith(BudgetErrorCodes.AccountNotFound, ErrorKind.NotFound);
        ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task WhenAccountsCannotBeRead_ItsFailureAnswers_AndNothingIsWritten()
    {
        accounts.Failure = AppError.Conflict("ledger.version_changed");
        var bucket = AddBucket();

        var result = await Handle(new SetBucketHomeAccounts(bucket.Id, [First]));

        result.ShouldFailWith("ledger.version_changed", ErrorKind.Conflict);
        ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheValidator_RequiresTheList()
    {
        var validator = new SetBucketHomeAccountsValidator();

        (await validator.ValidateAsync(new SetBucketHomeAccounts(Guid.CreateVersion7(), null!), Cancellation)).IsValid.ShouldBeFalse();
        (await validator.ValidateAsync(new SetBucketHomeAccounts(Guid.CreateVersion7(), []), Cancellation)).IsValid.ShouldBeTrue();
    }

    private DomainBucket AddBucket(
        DomainStatus status = DomainStatus.Active,
        DomainKind kind = DomainKind.Savings,
        DomainProfile? profile = null,
        IReadOnlyList<Guid>? homeAccounts = null)
    {
        var bucket = StoredBuckets.Of(Guid.CreateVersion7(), "Cushion", Currency.Pln, FakeClock.DefaultStart, status, kind, profile, DomainRole.None, 3, homeAccounts);
        store.Buckets.Add(bucket);
        return bucket;
    }

    private Task<FluentResults.Result> Handle(SetBucketHomeAccounts command) =>
        new SetBucketHomeAccountsHandler(new BudgetStateLoader(ledger, store), ledger, accounts).Handle(command, Cancellation).AsTask();
}
