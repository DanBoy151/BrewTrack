using BrewTrack.Api.Brews;
using BrewTrack.Api.Taps;
using Shouldly;

namespace BrewTrack.UnitTests.Kegs;

public class TapRulesTests
{
    private static readonly DateOnly Monday = new(2026, 11, 16);
    private static readonly Guid Fermenter = Guid.NewGuid();

    // ---- Brew state shown on queue items ----------------------------------------------------------------------

    [Fact]
    public void A_brew_with_no_slot_is_unscheduled()
    {
        TapRules.BrewState(null, Monday).ShouldBe("unscheduled");
    }

    [Theory]
    [InlineData("2026-11-23", 2, "planned")]      // starts next week
    [InlineData("2026-11-16", 2, "fermenting")]   // starts this week
    [InlineData("2026-11-02", 3, "fermenting")]   // ends the week after this one starts, still in progress
    [InlineData("2026-11-02", 2, "ready")]        // ended the Monday before this week
    [InlineData("2026-09-01", 4, "ready")]
    public void A_brew_is_planned_fermenting_or_ready_by_where_its_block_sits_against_this_week(string start, int weeks, string expected)
    {
        TapRules.BrewState(new Slot(Fermenter, DateOnly.Parse(start), weeks), Monday).ShouldBe(expected);
    }

    // ---- Queue fulfilment -------------------------------------------------------------------------------------

    private static TapQueueItemRow Item(int order, Guid brew, Guid? fill = null) =>
        new() { Id = Guid.NewGuid(), TapId = Guid.NewGuid(), BrewId = brew, KegFillId = fill, SortOrder = order };

    [Fact]
    public void Assigning_a_keg_of_the_first_queued_beer_fulfils_that_item()
    {
        var stout = Guid.NewGuid();
        var first = Item(1, stout);
        TapRules.FulfilledItem([Item(2, Guid.NewGuid()), first], stout, Guid.NewGuid()).ShouldBe(first.Id);
    }

    [Fact]
    public void Only_the_first_item_counts_so_a_beer_further_down_is_not_skipped_to()
    {
        var ipa = Guid.NewGuid();
        TapRules.FulfilledItem([Item(1, Guid.NewGuid()), Item(2, ipa)], ipa, Guid.NewGuid()).ShouldBeNull();
    }

    [Fact]
    public void An_item_pinned_to_a_different_fill_is_not_fulfilled_by_this_one()
    {
        var brew = Guid.NewGuid();
        var pinned = Guid.NewGuid();
        TapRules.FulfilledItem([Item(1, brew, pinned)], brew, Guid.NewGuid()).ShouldBeNull();
        TapRules.FulfilledItem([Item(1, brew, pinned)], brew, pinned).ShouldNotBeNull();
    }

    [Fact]
    public void A_fill_with_no_brew_and_an_empty_queue_fulfil_nothing()
    {
        TapRules.FulfilledItem([Item(1, Guid.NewGuid())], null, Guid.NewGuid()).ShouldBeNull();
        TapRules.FulfilledItem([], Guid.NewGuid(), Guid.NewGuid()).ShouldBeNull();
    }

    // ---- Queue order ------------------------------------------------------------------------------------------

    [Fact]
    public void A_new_item_goes_to_the_end_or_to_the_requested_place()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        TapRules.InsertAt([a, b], c, null).ShouldBe([a, b, c]);
        TapRules.InsertAt([a, b], c, 1).ShouldBe([c, a, b]);
        TapRules.InsertAt([a, b], c, 2).ShouldBe([a, c, b]);
        TapRules.InsertAt([a, b], c, 99).ShouldBe([a, b, c]);
    }

    [Fact]
    public void Moving_an_existing_item_takes_it_out_of_its_old_place_first()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        TapRules.InsertAt([a, b, c], c, 1).ShouldBe([c, a, b]);
        TapRules.InsertAt([a, b, c], a, 3).ShouldBe([b, c, a]);
    }

    [Fact]
    public void A_proposed_order_must_list_exactly_the_current_ids_once()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        TapRules.IsCompleteOrder([a, b], [b, a]).ShouldBeTrue();
        TapRules.IsCompleteOrder([a, b], [a]).ShouldBeFalse();
        TapRules.IsCompleteOrder([a, b], [a, a]).ShouldBeFalse();
        TapRules.IsCompleteOrder([a, b], [a, Guid.NewGuid()]).ShouldBeFalse();
    }
}
