using System.Net;
using System.Text;
using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Web.Allocations;
using FinTrack.Web.Api;
using static FinTrack.Web.Tests.Allocations.AllocationTestSupport;

namespace FinTrack.Web.Tests.Allocations;

/// <summary>The allocation calls go to the Api's routes with the contract's bodies; the preview's answer is read back (plan 1b step 18).</summary>
public class AllocationsClientTests
{
    private const string Base = "http://localhost:7071/api/";
    private static readonly Guid Plan = Guid.Parse("0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b");

    private readonly List<(HttpMethod Method, string Uri, string? Body)> sent = [];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static PreviewAllocation Request() =>
        new(Pln(2000m), [new PreviewAllocationLine(Pln(800m), PlanId: Plan)]);

    [Fact]
    public async Task Preview_PostsTheQueryAsTheBody_AndReadsTheProposal()
    {
        var client = Client(answer:
            """{"amount":{"amount":"2000.00","currency":"PLN"},"lines":[{"planId":"0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b","loanId":null,"bucketId":null,"unallocated":null,"requested":{"amount":"800.00","currency":"PLN"},"proposed":{"amount":"700.00","currency":"PLN"},"cappedBy":"PlanDue"}],"remainder":{"amount":"1300.00","currency":"PLN"}}""");

        var result = await client.PreviewAsync(Request(), Cancellation);

        result.IsSuccess.ShouldBeTrue();
        result.Value!.Remainder.ShouldBe(Pln(1300m));
        result.Value.Lines.ShouldHaveSingleItem().CappedBy.ShouldBe(AllocationCap.PlanDue);
        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Post, Base + "v1/allocations/preview",
            """{"amount":{"amount":"2000.00","currency":"PLN"},"lines":[{"amount":{"amount":"800.00","currency":"PLN"},"planId":"0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b","loanId":null,"bucketId":null,"unallocated":null,"loansOfBucketId":null}],"fromBucketId":null,"fromUnallocated":null,"mode":"Manual"}"""));
    }

    [Fact]
    public async Task Preview_RefusedByTheApi_IsItsCodeAndParameters()
    {
        var client = Client(status: HttpStatusCode.UnprocessableEntity,
            problem: """{"status":422,"code":"bucket.insufficient_funds","params":{"date":"2026-11-29"}}""");

        var result = await client.PreviewAsync(Request(), Cancellation);

        result.IsSuccess.ShouldBeFalse();
        result.ErrorCode.ShouldBe("bucket.insufficient_funds");
        result.ErrorParams["date"].GetString().ShouldBe("2026-11-29");
    }

    // A stored remainder policy preselects in Manual mode too (plan 2 step 28); the Web reads it and, until step 29, does not use it.
    [Fact]
    public async Task Preview_ReadsAnAnswerWithAPreselectedRemainder()
    {
        var client = Client(answer:
            """{"amount":{"amount":"2000.00","currency":"PLN"},"lines":[],"remainder":{"amount":"2000.00","currency":"PLN"},"ask":null,"preselected":{"planId":null,"loanId":null,"bucketId":"0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b","amount":{"amount":"2000.00","currency":"PLN"}}}""");

        var result = await client.PreviewAsync(Request(), Cancellation);

        result.IsSuccess.ShouldBeTrue();
        result.Value!.Ask.ShouldBeNull();
        result.Value.Preselected.ShouldBe(new AllocationPreselectedDto(PlanId: null, LoanId: null, BucketId: Plan, Pln(2000m)));
    }

    [Fact]
    public async Task Allocate_PostsTheCommand_ToTheAllocationsRoute()
    {
        var line = new AllocatePaymentLineRequest(Plan, Pln(700m), PlanId: Plan);
        var request = new AllocatePaymentRequest(Plan, Pln(700m), new DateOnly(2026, 11, 29), [line]);

        var result = await Client().AllocateAsync(request, Cancellation);

        result.IsSuccess.ShouldBeTrue();
        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Post, Base + "v1/allocations",
            """{"groupId":"0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b","amount":{"amount":"700.00","currency":"PLN"},"occurredOn":"2026-11-29","lines":[{"id":"0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b","amount":{"amount":"700.00","currency":"PLN"},"planId":"0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b","loanId":null,"bucketId":null,"unallocated":null,"raiseLimit":null}],"fromBucketId":null,"fromUnallocated":null,"note":null,"tags":null}"""));
    }

    [Fact]
    public async Task Allocate_RefusedByTheApi_IsItsCode()
    {
        var client = Client(status: HttpStatusCode.UnprocessableEntity, problem: """{"status":422,"code":"bucket.limit_exceeded"}""");
        var request = new AllocatePaymentRequest(Plan, Pln(700m), new DateOnly(2026, 11, 29), [new AllocatePaymentLineRequest(Plan, Pln(700m), PlanId: Plan)]);

        var result = await client.AllocateAsync(request, Cancellation);

        result.ErrorCode.ShouldBe("bucket.limit_exceeded");
    }

    private AllocationsClient Client(string? answer = null, HttpStatusCode? status = null, string? problem = null) =>
        new(new ApiClient(new HttpClient(new Recorder(sent, answer, status, problem)) { BaseAddress = new Uri(Base) }));

    private sealed class Recorder(List<(HttpMethod, string, string?)> sent, string? answer, HttpStatusCode? status, string? problem) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            sent.Add((request.Method, request.RequestUri!.ToString(), request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
            if (problem is not null)
            {
                return new HttpResponseMessage(status ?? HttpStatusCode.UnprocessableEntity) { Content = new StringContent(problem, Encoding.UTF8, "application/problem+json") };
            }

            return answer is null
                ? new HttpResponseMessage(HttpStatusCode.NoContent)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
        }
    }
}
