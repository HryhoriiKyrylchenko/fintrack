using CsCheck;
using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Web.Allocations;
using static FinTrack.Web.Tests.Allocations.AllocationTestSupport;
using static FinTrack.Web.Tests.Allocations.AutomaticTestSupport;

namespace FinTrack.Web.Tests.Allocations;

/// <summary>
/// The arithmetic the Web adds to the Api's figures (plan 2 step 29) keeps invariant 9: an answered tie and the final lines sum exactly to
/// the payment (less what stays in the source), and no target is paid twice.
/// </summary>
public class AllocationSumPropertyTests
{
    [Fact]
    public void AnAnsweredTie_SumsToThePayment_WhateverTheOrder() =>
        Gen.Select(Gen.Int[0, 50_000], Gen.Int[1, 50_000], Gen.Int[1, 50_000], Gen.Int[1, 100_000], Gen.Bool)
            .Sample((shortfall, carWants, cushionWants, rest, swapped) =>
            {
                // A tie: what is left is above zero and at most what the two want together.
                var left = 1 + (rest % (carWants + cushionWants));
                var payment = (shortfall + left) / 100m;
                var model = Proposal(payment.ToString("0.00", Polish));
                var draft = model.Automatic();
                var lines = shortfall == 0 ? Array.Empty<AllocationPreviewLineDto>() : [PlannedPlan(CarPlan, shortfall / 100m)];
                var preview = Read(draft, Dto(draft, left / 100m, lines) with
                {
                    Ask = new AllocationAskDto(1, AllocationStage.Due, [Wants(CarPlan, carWants / 100m), Wants(CushionPlan, cushionWants / 100m)]),
                });
                var order = AllocationAskOrder.For(preview)!;
                if (swapped)
                {
                    order.MoveDown(0);
                }

                var answered = order.Answer().Preview;
                var final = FinalAllocation.Build(draft, answered, null, model.RemainderId)!;

                final.Lines.Sum(line => line.Amount.Amount).ShouldBe(payment);
                final.Lines.Select(line => line.Target.Key).ShouldBeUnique();
                final.Lines.ShouldAllBe(line => line.Amount.Amount > 0m);
            });

    [Fact]
    public void TheFinalLines_SumToTheAmountSent_WithOrWithoutThePreselectedPart()
    {
        string[] choices = [UnallocatedKey, BucketKey(Cushion), BucketKey(Car), PlanKey(CushionPlan), AllocationRemainderChoice.LeaveKey];
        Gen.Select(Gen.Int[0, 50_000], Gen.Int[1, 50_000], Gen.Int[0, 100_000], Gen.Int[0, 3], Gen.Int[0, choices.Length - 1], Gen.Bool)
            .Sample((planned, remainder, part, target, chosen, ticked) =>
            {
                var preselected = 1 + (part % remainder);
                var model = Proposal("1");
                model.SourceKey = Stocks.Id.ToString();
                var payment = (planned + remainder) / 100m;
                model.AmountText = payment.ToString("0.00", Polish);
                var draft = model.Automatic();
                var lines = planned == 0 ? Array.Empty<AllocationPreviewLineDto>() : [PlannedPlan(CarPlan, planned / 100m)];
                var amount = Pln(preselected / 100m);
                var suggestion = target switch
                {
                    0 => new AllocationPreselectedDto(CarPlan.Id, null, null, amount),
                    1 => new AllocationPreselectedDto(null, CarLoan.Id, null, amount),
                    2 => new AllocationPreselectedDto(null, null, Cushion.Id, amount),
                    _ => new AllocationPreselectedDto(null, null, UnallocatedPln.Id, amount),
                };
                var preview = Read(draft, Dto(draft, remainder / 100m, lines) with { Preselected = suggestion });
                model.UsePreselected = ticked;
                model.RemainderKey = choices[chosen];
                var choice = model.ChosenRemainder(draft, preview);

                var final = FinalAllocation.Build(draft, preview, choice, model.RemainderId, ticked);

                var left = preview.LeftAfter(ticked).Amount;
                if (final is null)
                {
                    (left > 0m && choice is null).ShouldBeTrue();
                    return;
                }

                final.Lines.Sum(line => line.Amount.Amount).ShouldBe(final.Amount.Amount);
                final.Amount.Amount.ShouldBe(final.StaysInSource ? payment - left : payment);
                final.Lines.Select(line => line.Target.Key).ShouldBeUnique();
            });
    }
}
