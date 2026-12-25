using System.Net;
using System.Text;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Api;
using FinTrack.Web.Buckets;

namespace FinTrack.Web.Tests.Buckets;

/// <summary>
/// The priority in the bucket dialog (plan 2 step 29, C14): a whole number 1 to 99 or none, sent as a second request only when it changed,
/// and a retry after a half-saved form sends only what is still missing.
/// </summary>
public class BucketPrioritySaveTests
{
    private const string Base = "http://localhost:7071/api/";

    private static readonly BucketDto Holiday = new(Guid.Parse("0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b"), "Holiday", Currency.Eur, BucketKind.Savings, null, BucketStatus.Active, BucketSystemRole.None);

    private static readonly BucketDto Unallocated = Holiday with { Id = Guid.CreateVersion7(), Name = null, SystemRole = BucketSystemRole.Unallocated };

    private readonly List<(string Path, string? Body)> sent = [];
    private readonly Queue<string?> refusals = [];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private BucketsClient Client() => new(new ApiClient(new HttpClient(new Script(this)) { BaseAddress = new Uri(Base) }));

    private static string Of(Guid id, string action) => $"v1/buckets/{id:D}/{action}";

    [Theory]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("1", null)]
    [InlineData("99", null)]
    [InlineData("07", null)]
    [InlineData("0", BucketFormModel.PriorityInvalid)]
    [InlineData("100", BucketFormModel.PriorityInvalid)]
    [InlineData("-1", BucketFormModel.PriorityInvalid)]
    [InlineData("1.5", BucketFormModel.PriorityInvalid)]
    [InlineData(" 1", BucketFormModel.PriorityInvalid)]
    [InlineData("one", BucketFormModel.PriorityInvalid)]
    public void ThePriority_IsAWholeNumberFromOneToNinetyNine_OrEmpty(string? text, string? error)
    {
        var form = BucketFormModel.ForCreate(Currency.Pln);
        form.Name = "Cushion";
        form.PriorityText = text;

        form.PriorityError.ShouldBe(error);
        form.CanSubmit.ShouldBe(error is null);
    }

    [Fact]
    public void AnEdit_StartsWithTheBucketsPriority_AndNeedsAChange()
    {
        var form = BucketFormModel.ForEdit(Holiday with { Priority = 5 });

        form.PriorityText.ShouldBe("5");
        form.CanSubmit.ShouldBeFalse();
        form.PriorityText = "05";
        form.CanSubmit.ShouldBeFalse("the same number");
        form.PriorityText = "";
        form.CanSubmit.ShouldBeTrue();
        form.ToPriorityRequest().ShouldBe(new SetBucketPriorityRequest(null));
    }

    [Fact]
    public void Unallocated_HasThePriorityOnly()
    {
        var form = BucketFormModel.ForEdit(Unallocated);

        form.CanChangeName.ShouldBeFalse();
        form.IsEdit.ShouldBeTrue();
        form.NameError.ShouldBeNull();
        form.CanSubmit.ShouldBeFalse();
        form.PriorityText = "2";
        form.CanSubmit.ShouldBeTrue();
    }

    [Fact]
    public async Task ASystemBucket_SendsOnlyItsPriority()
    {
        var form = BucketFormModel.ForEdit(Unallocated);
        form.PriorityText = "2";

        (await form.SaveAsync(Client(), Cancellation)).IsSuccess.ShouldBeTrue();

        sent.ShouldHaveSingleItem().ShouldBe((Of(Unallocated.Id, "priority"), "{\"priority\":2}"));
        form.SavedName.ShouldBeNull();
    }

    [Fact]
    public async Task ACreateWithoutAPriority_SendsOneRequest()
    {
        var form = BucketFormModel.ForCreate(Currency.Pln);
        form.Name = "Cushion";

        (await form.SaveAsync(Client(), Cancellation)).IsSuccess.ShouldBeTrue();

        sent.ShouldHaveSingleItem().Path.ShouldBe("v1/buckets");
        form.SavedName.ShouldBe("Cushion");
        form.CreatedHere.ShouldBeTrue();
        form.SentAnything.ShouldBeTrue();
    }

    [Fact]
    public async Task ACreateWithAPriority_SetsItAfterwards_ForTheSameId()
    {
        var form = BucketFormModel.ForCreate(Currency.Pln);
        form.Name = "Cushion";
        form.PriorityText = "3";

        await form.SaveAsync(Client(), Cancellation);

        sent.Select(request => request.Path).ShouldBe(["v1/buckets", Of(form.Id, "priority")]);
        sent[1].Body.ShouldBe("{\"priority\":3}");
        form.SavedWithoutPriority.ShouldBeFalse();
    }

    [Fact]
    public async Task ARefusedCreate_SendsNoPriority_AndARetrySendsTheSameId()
    {
        var form = BucketFormModel.ForCreate(Currency.Pln);
        form.Name = "Cushion";
        form.PriorityText = "3";
        refusals.Enqueue("bucket.name_taken");

        var refused = await form.SaveAsync(Client(), Cancellation);
        await form.SaveAsync(Client(), Cancellation);

        refused.ErrorCode.ShouldBe("bucket.name_taken");
        form.SavedWithoutPriority.ShouldBeFalse();
        sent.Select(request => request.Path).ShouldBe(["v1/buckets", "v1/buckets", Of(form.Id, "priority")]);
        sent[1].Body.ShouldBe(sent[0].Body);
    }

    [Fact]
    public async Task ACreatedBucketWhosePriorityWasRefused_SaysSo_AndARetrySendsOnlyThePriority()
    {
        var form = BucketFormModel.ForCreate(Currency.Pln);
        form.Name = "Cushion";
        form.PriorityText = "3";
        refusals.Enqueue(null);
        refusals.Enqueue("concurrency.conflict");

        var refused = await form.SaveAsync(Client(), Cancellation);

        refused.ErrorCode.ShouldBe("concurrency.conflict");
        form.SavedWithoutPriority.ShouldBeTrue();
        form.CreatedHere.ShouldBeTrue();
        form.IsEdit.ShouldBeTrue();
        sent.Clear();

        (await form.SaveAsync(Client(), Cancellation)).IsSuccess.ShouldBeTrue();

        sent.ShouldHaveSingleItem().Path.ShouldBe(Of(form.Id, "priority"));
        form.SavedWithoutPriority.ShouldBeFalse();
    }

    [Fact]
    public async Task ARenameWithARefusedPriority_KeepsTheName_AndAChangedBackPriorityIsSentAgain()
    {
        var form = BucketFormModel.ForEdit(Holiday with { Priority = 5 });
        form.Name = "Trips";
        form.PriorityText = "1";
        refusals.Enqueue(null);
        refusals.Enqueue("concurrency.conflict");

        await form.SaveAsync(Client(), Cancellation);

        form.SavedName.ShouldBe("Trips");
        form.SavedWithoutPriority.ShouldBeTrue();
        sent.Clear();
        form.PriorityText = "5";
        form.CanSubmit.ShouldBeTrue("the saved priority is unknown");

        await form.SaveAsync(Client(), Cancellation);

        sent.ShouldHaveSingleItem().ShouldBe((Of(Holiday.Id, "priority"), "{\"priority\":5}"));
    }

    [Fact]
    public async Task ARefusedRename_SendsNoPriority_AndOnlyTheChangedPartsGoOnARetry()
    {
        var form = BucketFormModel.ForEdit(Holiday);
        form.Name = "Trips";
        form.PriorityText = "1";
        refusals.Enqueue("bucket.name_taken");

        await form.SaveAsync(Client(), Cancellation);

        sent.ShouldHaveSingleItem().Path.ShouldBe(Of(Holiday.Id, "rename"));
        form.SavedWithoutPriority.ShouldBeFalse();
        form.Name = "Holiday";
        sent.Clear();

        await form.SaveAsync(Client(), Cancellation);

        sent.Select(request => request.Path).ShouldBe([Of(Holiday.Id, "rename"), Of(Holiday.Id, "priority")]);
    }

    [Fact]
    public async Task ARefusedRenameAfterARefusedPriority_NoLongerSpeaksOfThePriority()
    {
        var form = BucketFormModel.ForEdit(Holiday);
        form.Name = "Trips";
        form.PriorityText = "1";
        refusals.Enqueue(null);
        refusals.Enqueue("concurrency.conflict");
        await form.SaveAsync(Client(), Cancellation);
        form.SavedWithoutPriority.ShouldBeTrue();
        form.Name = "Cushion";
        refusals.Enqueue("bucket.name_taken");

        var refused = await form.SaveAsync(Client(), Cancellation);

        refused.ErrorCode.ShouldBe("bucket.name_taken");
        form.SavedWithoutPriority.ShouldBeFalse("the reason shown is about the name");
    }

    [Fact]
    public async Task AnEditOfThePriorityAlone_DoesNotRename()
    {
        var form = BucketFormModel.ForEdit(Holiday);
        form.PriorityText = "1";

        await form.SaveAsync(Client(), Cancellation);

        sent.ShouldHaveSingleItem().Path.ShouldBe(Of(Holiday.Id, "priority"));
        form.SavedName.ShouldBeNull();
    }

    [Fact]
    public async Task AnInvalidValue_IsNeverSent()
    {
        var form = BucketFormModel.ForEdit(Holiday);
        form.PriorityText = "100";

        await Should.ThrowAsync<InvalidOperationException>(() => form.SaveAsync(Client(), Cancellation));

        sent.ShouldBeEmpty();
    }

    private sealed class Script(BucketPrioritySaveTests test) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            test.sent.Add((request.RequestUri!.ToString()[Base.Length..], body));
            return test.refusals.TryDequeue(out var code) && code is not null
                ? new HttpResponseMessage(HttpStatusCode.Conflict) { Content = new StringContent($"{{\"code\":\"{code}\"}}", Encoding.UTF8, "application/problem+json") }
                : new HttpResponseMessage(HttpStatusCode.NoContent);
        }
    }
}
