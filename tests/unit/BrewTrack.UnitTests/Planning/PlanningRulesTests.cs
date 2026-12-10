using System.Text.Json;
using BrewTrack.Api.Ingredients;
using BrewTrack.Api.Planning;
using Shouldly;

namespace BrewTrack.UnitTests.Planning;

/// <summary>The order planner rules: what a brew calls for, matching it to stock, and when the stock runs out.</summary>
public class PlanningRulesTests
{
    private static readonly DateOnly Week1 = new(2027, 1, 4);
    private static readonly DateOnly Week3 = new(2027, 1, 18);

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static GroupRef? NoGroups(string category, string key) => null;

    private static DemandLine Hop(string name, double grams, string? id = null, double deducted = 0) => new("hop", name, id, grams, deducted, "g");

    private static PlannedBrew Brew(string name, DateOnly? week, params DemandLine[] lines) => new(Guid.NewGuid(), name, week, lines);

    private static StockItem Stock(string name, double amount, string id = "inv", string category = "hop", string unit = "g") => new(category, id, name, amount, unit);

    private static PlanRow Single(PlannedBrew[] brews, StockItem[] stock, Func<string, string, GroupRef?>? groups = null, int lead = 2) =>
        PlanningRules.Compare(brews, stock, groups ?? NoGroups, lead).ShouldHaveSingleItem();

    [Fact]
    public void A_recipe_reads_in_canonical_units_with_the_item_each_line_points_at()
    {
        var lines = PlanningRules.FromRecipe(Json("""
            { "fermentables": [{ "_id": "f1", "name": "Pilsner", "amount": 2.5 }],
              "hops": [{ "name": "Saaz", "amount": 10 }, { "name": "Saaz", "amount": 40 }, { "name": "None", "amount": 0 }],
              "miscs": [{ "name": "Gypsum", "amount": 4, "unit": "g" }],
              "yeasts": [{ "name": "US-05", "amount": 2 }] }
            """));

        lines.Select(l => (l.Category, l.Name, l.Amount, l.Unit, l.InventoryId)).ShouldBe(
        [
            ("malt", "Pilsner", 2500, "g", "f1"), ("hop", "Saaz", 10, "g", null), ("hop", "Saaz", 40, "g", null),
            ("adjunct", "Gypsum", 4, "g", null), ("yeast", "US-05", 2, "pkg", null),
        ]);
    }

    [Fact]
    public void A_batch_does_not_need_again_what_Brewfather_has_already_taken_from_stock()
    {
        var lines = PlanningRules.FromBatch(Json("""
            { "batchHops": [{ "name": "Citra", "amount": 100, "removedAmount": 40 }, { "name": "Mosaic", "amount": 50, "removedAmount": 80 }],
              "batchHopsLocal": [{ "name": "Typed in", "amount": 5 }] }
            """));

        lines.Select(l => (l.Name, l.Amount, l.Deducted)).ShouldBe([("Citra", 60, 40), ("Mosaic", 0, 50), ("Typed in", 5, 0)]);
    }

    [Fact]
    public void A_batch_with_no_lines_of_its_own_uses_its_recipe() =>
        PlanningRules.FromBatch(Json("""{ "batchHops": [], "recipe": { "hops": [{ "name": "Saaz", "amount": 30 }] } }"""))
            .ShouldHaveSingleItem().Amount.ShouldBe(30);

    [Fact]
    public void Brews_are_added_up_and_compared_with_every_stock_item_of_that_name()
    {
        var row = Single(
            [Brew("A", Week1, Hop("Citra", 100)), Brew("B", Week3, Hop("Citra (US)", 150))],
            [Stock("Citra", 80, "1"), Stock("citra", 40, "2")]);

        (row.Required, row.Held, row.Difference, row.Status).ShouldBe((250, 120, -130, PlanStatus.Short));
        row.Uses.Select(u => (u.BrewName, u.Amount)).ShouldBe([("A", 100), ("B", 150)]);
    }

    [Fact]
    public void The_stock_runs_short_in_the_week_the_running_total_passes_it_whatever_order_the_brews_were_chosen_in()
    {
        var row = Single(
            [Brew("Later", Week3, Hop("Citra", 100)), Brew("Sooner", Week1, Hop("Citra", 100))],
            [Stock("Citra", 100)], lead: 2);

        row.ShortFromWeek.ShouldBe(Week3);   // exactly enough for the first brew
        row.OrderBy.ShouldBe(Week1);
    }

    [Fact]
    public void Enough_stock_has_no_date_and_neither_does_a_shortage_that_only_an_unscheduled_brew_causes()
    {
        var enough = Single([Brew("A", Week1, Hop("Citra", 100))], [Stock("Citra", 100)]);
        (enough.Status, enough.Difference, enough.ShortFromWeek, enough.OrderBy).ShouldBe((PlanStatus.Ok, 0, null, null));

        var someday = Single([Brew("A", Week1, Hop("Citra", 100)), Brew("Someday", null, Hop("Citra", 100))], [Stock("Citra", 100)]);
        (someday.Status, someday.ShortFromWeek, someday.OrderBy).ShouldBe((PlanStatus.Short, null, null));
    }

    [Fact]
    public void A_line_is_matched_by_its_inventory_item_before_its_name()
    {
        var row = Single([Brew("A", Week1, Hop("Fuggles old name", 50, "inv"))], [Stock("Fuggle", 60)]);

        (row.Held, row.Status).ShouldBe((60, PlanStatus.Ok));
    }

    [Fact]
    public void Names_the_user_has_grouped_count_as_one_ingredient()
    {
        var group = new GroupRef(Guid.NewGuid(), "Fuggle");
        GroupRef? Groups(string category, string key) => category == "hop" && key is "fuggle" or "fuggles" ? group : null;

        var row = Single([Brew("A", Week1, Hop("Fuggles", 50)), Brew("B", Week3, Hop("Fuggle", 20))], [Stock("Fuggle", 60)], Groups);

        (row.Name, row.GroupId, row.Required, row.Held, row.Status).ShouldBe(("Fuggle", group.Id, 70, 60, PlanStatus.Short));
    }

    [Fact]
    public void An_ingredient_with_no_inventory_item_is_flagged_rather_than_shown_as_none_held()
    {
        var row = Single([Brew("A", Week3, Hop("Citra", 50))], [Stock("Citra", 500, category: "adjunct")], lead: 2);

        (row.Status, row.Held, row.Difference, row.ShortFromWeek).ShouldBe((PlanStatus.Unmatched, null, null, null));
        row.OrderBy.ShouldBe(Week1);
    }

    [Fact]
    public void Units_that_cannot_be_compared_are_both_shown_and_not_subtracted()
    {
        var row = Single(
            [Brew("A", Week1, new DemandLine("yeast", "Kveik", null, 50, 0, "ml"))],
            [Stock("Kveik", 2, category: "yeast", unit: "pkg")]);

        (row.Status, row.Held, row.Difference).ShouldBe((PlanStatus.UnitsDiffer, null, null));
        row.OtherHeld.ShouldBe([new Total("pkg", 2)]);
    }

    [Fact]
    public void An_empty_item_in_another_unit_is_simply_none_held()
    {
        var row = Single(
            [Brew("A", Week1, new DemandLine("yeast", "Kveik", null, 50, 0, "ml"))],
            [Stock("Kveik", 0, category: "yeast", unit: "pkg")]);

        (row.Status, row.Held, row.Difference).ShouldBe((PlanStatus.Short, 0, -50));
    }

    [Fact]
    public void A_line_already_taken_from_stock_needs_nothing_more()
    {
        var row = Single([Brew("A", Week1, Hop("Citra", 0, deducted: 100))], []);

        (row.Required, row.Status).ShouldBe((0, PlanStatus.Ok));
        row.Uses.ShouldHaveSingleItem().Deducted.ShouldBe(100);
    }

    [Theory]
    [InlineData("fermentables", "malt")]
    [InlineData("hops", "hop")]
    [InlineData("miscs", "adjunct")]
    [InlineData("yeasts", "yeast")]
    public void Each_inventory_type_has_a_category(string type, string category) => PlanningRules.CategoryOfInventory(type).ShouldBe(category);
}
