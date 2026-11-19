using System.Text.Json;
using System.Text.Json.Nodes;
using BrewTrack.Api.Integrations;
using BrewTrack.Api.Integrations.Brewfather;
using BrewTrack.TestSupport;
using Shouldly;

namespace BrewTrack.UnitTests.Integrations;

/// <summary>The normaliser against the sanitised fixtures (the real shapes), and against small hand-made cases for the edges.</summary>
public class NormaliserTests
{
    private static readonly BrewfatherStub Fixtures = new();

    private static JsonElement Element(JsonNode node) => JsonDocument.Parse(node.ToJsonString()).RootElement.Clone();

    private static NormalisedBatch Fixture(string status, string? zone = "UTC") =>
        BrewfatherNormaliser.Batch(Element(Fixtures.Batches.First(b => b!["status"]!.GetValue<string>() == status)!), zone);

    private static NormalisedBatch Small(string json, string? zone = "UTC") => BrewfatherNormaliser.Batch(JsonDocument.Parse(json).RootElement, zone);

    // ---- The real shapes ---------------------------------------------------------------------------------------

    [Fact]
    public void Every_fixture_batch_normalises_with_its_identity_status_and_revision()
    {
        var all = Fixtures.Batches.Select(b => BrewfatherNormaliser.Batch(Element(b!), "UTC")).ToList();

        all.Select(b => b.Status).ShouldBe(["Completed", "Conditioning", "Fermenting", "Planning"]);
        all.ShouldAllBe(b => b.Id.StartsWith("id-") && b.Rev.StartsWith("rev-") && b.TimestampMs > 0 && b.Name.Length > 0);
        all.Select(b => b.BatchNo).ShouldBe([154, 157, 181, 182]);
    }

    [Fact]
    public void The_name_is_the_recipes_because_the_batch_is_just_called_Batch()
    {
        var raw = Fixtures.Batches[2]!;
        raw["name"]!.GetValue<string>().ShouldBe("Batch");

        Fixture("Fermenting").Name.ShouldBe(raw["recipe"]!["name"]!.GetValue<string>());
    }

    [Fact]
    public void Style_comes_from_the_embedded_recipe_with_every_part()
    {
        var style = Fixture("Fermenting").Style;

        style.Name.ShouldBe("American Pale Ale");
        style.Category.ShouldBe("Pale American Ale");
        style.CategoryNumber.ShouldBe("18");
        style.Letter.ShouldBe("B");
        style.Guide.ShouldBe("BJCP 2021");
    }

    [Fact]
    public void Hops_in_a_batch_are_merged_per_ingredient_and_carry_the_recipe_amount_beside_the_amount_used()
    {
        var hops = Fixture("Completed").Ingredients.Where(i => i.Kind == "hop").ToDictionary(i => i.Name);

        hops["Citra"].ShouldBe(new IngredientLine("hop", "Citra", "g", 100, 100, true, 100, false, 1));   // the recipe's three additions sum to 100
        hops["Nugget"].RecipeAmount.ShouldBe(10);
        hops.Values.ShouldAllBe(h => h.Unit == "g");
    }

    [Fact]
    public void Fermentables_are_in_kilograms_and_yeasts_keep_their_own_unit()
    {
        var lines = Fixture("Fermenting").Ingredients;

        lines.Where(i => i.Kind == "fermentable").ShouldAllBe(i => i.Unit == "kg");
        lines.Single(i => i.Kind == "fermentable" && i.Name == "Barley, Flaked").ShouldBeEquivalentTo(
            new IngredientLine("fermentable", "Barley, Flaked", "kg", 0.2, 0.2, true, lines.Single(l => l.Name == "Barley, Flaked").RecipeAmount, false, 1));
        lines.Single(i => i.Kind == "yeast").Unit.ShouldBe("pkg");
    }

    [Fact]
    public void The_status_and_the_flags_are_kept_as_given()
    {
        var planning = Fixture("Planning");

        planning.Status.ShouldBe("Planning");
        planning.Hidden.ShouldBeFalse();
        planning.Archived.ShouldBeFalse();
    }

    [Fact]
    public void The_fixture_recipes_normalise_with_a_name_a_style_and_ingredients()
    {
        var recipes = Fixtures.Recipes.Select(r => BrewfatherNormaliser.Recipe(Element(r!))).ToList();

        recipes.Count.ShouldBe(2);
        recipes.ShouldAllBe(r => r.Name.Length > 0 && r.Style.Name != null && r.Ingredients.Count > 0 && r.Rev.StartsWith("rev-"));
        recipes.SelectMany(r => r.Ingredients).Where(i => i.Kind == "hop").ShouldAllBe(h => h.Unit == "g");
    }

    [Fact]
    public void Inventory_items_get_explicit_units_by_type()
    {
        string?[] Units(string type) =>
            Fixtures.Inventory[type].Select(i => BrewfatherNormaliser.InventoryItem(type, Element(i!)).Unit).Distinct().ToArray();

        Units("hops").ShouldBe(["g"]);
        Units("fermentables").ShouldBe(["kg"]);
        Units("yeasts").ShouldAllBe(u => u != null);
        Fixtures.Inventory.Values.SelectMany(a => a).ShouldAllBe(i => BrewfatherNormaliser.Text(Element(i!), "_id")!.StartsWith("id-"));
    }

    [Fact]
    public void The_raw_json_hash_is_stable_and_changes_with_the_content()
    {
        var a = Element(Fixtures.Batches[0]!);
        var b = Element(Fixtures.Batches[1]!);

        BrewfatherNormaliser.ContentHash(a).ShouldBe(BrewfatherNormaliser.ContentHash(Element(Fixtures.Batches[0]!)));
        BrewfatherNormaliser.ContentHash(a).ShouldNotBe(BrewfatherNormaliser.ContentHash(b));
    }

    // ---- Merging, removed amounts, units ----------------------------------------------------------------------

    [Fact]
    public void Several_lines_of_one_ingredient_are_merged_into_one_line_with_the_total_used()
    {
        var batch = Small("""
            {"_id":"b1","batchHops":[{"name":"Citra","amount":20,"removedAmount":20},{"name":"CITRA ","amount":30,"removedAmount":30},{"name":"Nugget","amount":10,"removedAmount":10}],
             "recipe":{"hops":[{"name":"Citra","amount":15},{"name":"Citra","amount":10},{"name":"Nugget","amount":10}]}}
            """);

        var hops = batch.Ingredients.Where(i => i.Kind == "hop").ToList();

        hops.Count.ShouldBe(2);
        var citra = hops.Single(h => h.Name == "Citra");
        (citra.Amount, citra.RemovedAmount, citra.RecipeAmount, citra.Lines).ShouldBe((50, 50, 25, 2));   // used 50, recipe asked for 25
    }

    [Fact]
    public void A_removed_amount_of_zero_means_not_deducted_but_a_real_difference_is_kept()
    {
        var batch = Small("""
            {"_id":"b1","batchFermentables":[{"name":"Pale","amount":5,"removedAmount":0},{"name":"Munich","amount":2,"removedAmount":1.5}],
             "recipe":{"fermentables":[{"name":"Pale","amount":4.5},{"name":"Munich","amount":2}]}}
            """);

        var pale = batch.Ingredients.Single(i => i.Name == "Pale");
        var munich = batch.Ingredients.Single(i => i.Name == "Munich");

        (pale.Amount, pale.RemovedAmount, pale.Deducted, pale.RecipeAmount).ShouldBe((5, 0, false, 4.5));
        (munich.Amount, munich.RemovedAmount, munich.Deducted, munich.RecipeAmount).ShouldBe((2, 1.5, true, 2));
    }

    [Fact]
    public void An_ingredient_added_in_the_batch_that_the_recipe_never_had_has_no_recipe_amount()
    {
        var batch = Small("""{"_id":"b1","batchHops":[{"name":"Saaz","amount":5,"removedAmount":5}],"recipe":{"hops":[{"name":"Citra","amount":5}]}}""");

        batch.Ingredients.Single().RecipeAmount.ShouldBeNull();
    }

    [Fact]
    public void Local_lines_are_kept_apart_from_matched_lines_of_the_same_name()
    {
        var batch = Small("""
            {"_id":"b1","batchHops":[{"name":"Citra","amount":20,"removedAmount":20}],"batchHopsLocal":[{"name":"Citra","amount":7},{"name":"Home grown","amount":3}]}
            """);

        batch.Ingredients.Count.ShouldBe(3);
        batch.Ingredients.Single(i => !i.Local && i.Name == "Citra").Amount.ShouldBe(20);
        batch.Ingredients.Single(i => i.Local && i.Name == "Citra").Amount.ShouldBe(7);
        batch.Ingredients.Where(i => i.Local).ShouldAllBe(i => !i.Deducted && i.RecipeAmount == null);
    }

    [Theory]
    [InlineData("misc", "batchMiscs", "g", "g")]
    [InlineData("misc", "batchMiscs", "ml", "ml")]
    [InlineData("misc", "batchMiscs", "items", "items")]
    [InlineData("yeast", "batchYeasts", "pkg", "pkg")]
    public void Miscs_and_yeasts_keep_the_unit_they_carry(string kind, string key, string unit, string expected)
    {
        var batch = Small($$"""{"_id":"b1","{{key}}":[{"name":"Thing","amount":2,"unit":"{{unit}}"}]}""");

        batch.Ingredients.Single(i => i.Kind == kind).Unit.ShouldBe(expected);
    }

    [Fact]
    public void A_yeast_with_no_unit_is_a_packet()
    {
        Small("""{"_id":"b1","batchYeasts":[{"name":"US-05","amount":1}]}""").Ingredients.Single().Unit.ShouldBe("pkg");
    }

    [Fact]
    public void A_batch_with_no_ingredients_at_all_has_an_empty_list()
    {
        Small("""{"_id":"b1"}""").Ingredients.ShouldBeEmpty();
    }

    // ---- Gaps --------------------------------------------------------------------------------------------------

    [Fact]
    public void A_missing_style_category_or_letter_is_tolerated()
    {
        var full = Small("""{"_id":"b1","recipe":{"name":"IPA","style":{"name":"American IPA"}}}""").Style;
        var none = Small("""{"_id":"b2","recipe":{"name":"IPA"}}""").Style;
        var nullStyle = Small("""{"_id":"b3","recipe":{"name":"IPA","style":null}}""").Style;

        full.ShouldBe(new StyleInfo("American IPA", null, null, null, null));
        none.ShouldBe(new StyleInfo(null, null, null, null, null));
        nullStyle.ShouldBe(new StyleInfo(null, null, null, null, null));
    }

    [Fact]
    public void A_batch_whose_recipe_has_no_id_has_no_recipe_link()
    {
        Small("""{"_id":"b1","recipe":{"name":"Orphan"}}""").RecipeId.ShouldBeNull();
        Small("""{"_id":"b1"}""").RecipeId.ShouldBeNull();
        Small("""{"_id":"b1","recipe":{"_id":"r-9","name":"Linked"}}""").RecipeId.ShouldBe("r-9");
    }

    [Fact]
    public void Without_a_recipe_the_name_falls_back_to_the_batch_name_then_its_number()
    {
        Small("""{"_id":"b1","name":"Test brew"}""").Name.ShouldBe("Test brew");
        Small("""{"_id":"b1","batchNo":77}""").Name.ShouldBe("Batch 77");
    }

    [Fact]
    public void Unknown_extra_fields_are_ignored()
    {
        var batch = Small("""{"_id":"b1","status":"Completed","somethingNew":{"deep":[1,2,3]},"batchHops":[{"name":"Citra","amount":1,"futureField":true}]}""");

        batch.Status.ShouldBe("Completed");
        batch.Ingredients.Count.ShouldBe(1);
    }

    [Fact]
    public void A_batch_with_no_id_is_refused()
    {
        Should.Throw<FormatException>(() => Small("""{"status":"Completed"}"""));
        Should.Throw<FormatException>(() => BrewfatherNormaliser.Recipe(JsonDocument.Parse("""{"name":"x"}""").RootElement));
    }

    [Fact]
    public void The_batch_size_prefers_what_was_measured_over_the_recipe()
    {
        Small("""{"_id":"b1","measuredBatchSize":15,"recipe":{"batchSize":20}}""").BatchSizeL.ShouldBe(15);
        Small("""{"_id":"b1","recipe":{"batchSize":20}}""").BatchSizeL.ShouldBe(20);
    }

    // ---- Dates and time zones (decision D2) --------------------------------------------------------------------

    private static long Ms(string utc) => DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();

    [Theory]
    [InlineData("2026-02-05T13:00:00Z", "Australia/Sydney", "2026-02-06")]   // 13:00 UTC is local midnight in summer (UTC+11)
    [InlineData("2026-02-05T12:59:59Z", "Australia/Sydney", "2026-02-05")]   // one second earlier is still the day before
    [InlineData("2026-07-04T14:00:00Z", "Australia/Sydney", "2026-07-05")]   // 14:00 UTC is local midnight in winter (UTC+10)
    [InlineData("2026-07-04T13:00:00Z", "Australia/Sydney", "2026-07-04")]   // an hour earlier than that, winter, is still the 4th
    [InlineData("2026-03-10T02:30:00Z", "Australia/Sydney", "2026-03-10")]   // early morning UTC is the same afternoon
    [InlineData("2026-03-10T22:30:00Z", "Australia/Sydney", "2026-03-11")]
    [InlineData("2026-12-31T13:00:00Z", "Australia/Sydney", "2027-01-01")]   // new year: the local year is not the UTC year
    [InlineData("2026-12-31T12:59:00Z", "Australia/Sydney", "2026-12-31")]
    [InlineData("2026-02-05T13:00:00Z", "UTC", "2026-02-05")]
    [InlineData("2026-02-05T13:00:00Z", "America/Los_Angeles", "2026-02-05")]
    [InlineData("2026-02-05T03:00:00Z", "America/Los_Angeles", "2026-02-04")]   // west of UTC the date goes back
    public void A_brew_date_is_the_calendar_date_in_the_display_time_zone(string utc, string zone, string expected)
    {
        BrewfatherNormaliser.LocalDate(Ms(utc), zone).ShouldBe(DateOnly.Parse(expected));
    }

    [Fact]
    public void A_missing_date_stays_missing_and_an_unknown_zone_falls_back_to_utc()
    {
        BrewfatherNormaliser.LocalDate(null, "Australia/Sydney").ShouldBeNull();
        BrewfatherNormaliser.LocalDate(Ms("2026-02-05T13:00:00Z"), "Not/AZone").ShouldBe(new DateOnly(2026, 2, 5));
        BrewfatherNormaliser.LocalDate(Ms("2026-02-05T13:00:00Z"), null).ShouldBe(new DateOnly(2026, 2, 5));
    }

    [Fact]
    public void The_brew_date_of_a_fixture_batch_follows_the_zone_and_the_bottling_date_is_a_moment()
    {
        var sydney = Fixture("Completed", "Australia/Sydney");
        var utc = Fixture("Completed", "UTC");

        sydney.BrewDate.ShouldBe(new DateOnly(2026, 2, 6));
        utc.BrewDate.ShouldBe(new DateOnly(2026, 2, 5));
        Fixture("Fermenting").BottlingAt.ShouldNotBeNull();
    }

    [Fact]
    public void A_batch_without_a_brew_date_has_none()
    {
        Small("""{"_id":"b1"}""", "Australia/Sydney").BrewDate.ShouldBeNull();
    }
}

public class OverlayRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 9, 0, 0, TimeSpan.Zero);

    private static OverrideRow Row(string value = "Mine", string? upstream = "Theirs", string? drift = null) =>
        new() { Id = Guid.NewGuid(), EntityType = "bf_batch", EntityId = "b1", Field = "name", Value = value, UpstreamValue = upstream, DriftValue = drift };

    [Fact]
    public void An_override_wins_over_upstream_and_upstream_shows_when_there_is_none()
    {
        OverlayRules.Effective("Theirs", Row("Mine")).ShouldBe("Mine");
        OverlayRules.Effective("Theirs", null).ShouldBe("Theirs");
        OverlayRules.Effective(null, null).ShouldBeNull();
    }

    [Fact]
    public void Nothing_changed_upstream_means_nothing_to_do()
    {
        var row = Row();

        OverlayRules.DetectDrift(row, "Theirs", Now).ShouldBeFalse();

        row.DriftValue.ShouldBeNull();
    }

    [Fact]
    public void A_change_upstream_is_flagged_as_drift_and_nothing_is_applied_automatically()
    {
        var row = Row();

        OverlayRules.DetectDrift(row, "Theirs v2", Now).ShouldBeTrue();

        (row.Value, row.UpstreamValue, row.DriftValue, row.UpdatedAt).ShouldBe(("Mine", "Theirs", "Theirs v2", Now));
    }

    [Fact]
    public void A_second_change_replaces_the_flagged_value_and_the_same_change_twice_is_not_news()
    {
        var row = Row();
        OverlayRules.DetectDrift(row, "Theirs v2", Now);

        OverlayRules.DetectDrift(row, "Theirs v2", Now.AddHours(3)).ShouldBeFalse();
        OverlayRules.DetectDrift(row, "Theirs v3", Now.AddHours(6)).ShouldBeTrue();

        row.DriftValue.ShouldBe("Theirs v3");
    }

    [Fact]
    public void When_upstream_changes_back_the_drift_clears()
    {
        var row = Row(drift: "Theirs v2");

        OverlayRules.DetectDrift(row, "Theirs", Now).ShouldBeTrue();

        row.DriftValue.ShouldBeNull();
    }

    [Fact]
    public void When_upstream_comes_to_agree_with_the_override_the_baseline_moves_quietly()
    {
        var row = Row("Same", "Old");

        OverlayRules.DetectDrift(row, "Same", Now).ShouldBeTrue();

        (row.UpstreamValue, row.DriftValue).ShouldBe(("Same", null));
    }

    [Fact]
    public void Keep_makes_the_new_upstream_value_the_baseline_and_leaves_the_users_value()
    {
        var row = Row(drift: "Theirs v2");

        OverlayRules.Keep(row);

        (row.Value, row.UpstreamValue, row.DriftValue).ShouldBe(("Mine", "Theirs v2", null));
    }

    [Fact]
    public void A_kept_override_does_not_drift_again_until_upstream_changes_again()
    {
        var row = Row(drift: "Theirs v2");
        OverlayRules.Keep(row);

        OverlayRules.DetectDrift(row, "Theirs v2", Now).ShouldBeFalse();
        OverlayRules.DetectDrift(row, "Theirs v3", Now).ShouldBeTrue();
    }

    [Fact]
    public void Only_the_listed_fields_of_each_kind_can_be_overridden()
    {
        OverrideTargets.IsAllowed("bf_batch", "brewDate").ShouldBeTrue();
        OverrideTargets.IsAllowed("bf_batch", "name").ShouldBeTrue();
        OverrideTargets.IsAllowed("bf_recipe", "styleName").ShouldBeTrue();
        OverrideTargets.IsAllowed("bf_recipe", "brewDate").ShouldBeFalse();
        OverrideTargets.IsAllowed("bf_batch", "status").ShouldBeFalse();
        OverrideTargets.IsAllowed("keg", "name").ShouldBeFalse();
    }

    [Theory]
    [InlineData("name", "Pale Ale", null)]
    [InlineData("brewDate", "2026-11-23", null)]
    [InlineData("brewDate", "23/11/2026", "Must be a date like 2026-11-23.")]
    [InlineData("name", "  ", "A value is required. To go back to Brewfather's value, clear the override.")]
    public void Values_are_checked_for_their_field(string field, string value, string? problem)
    {
        OverlayRules.Validate("bf_batch", field, value).ShouldBe(problem);
    }

    [Fact]
    public void A_very_long_value_is_refused()
    {
        OverlayRules.Validate("bf_batch", "name", new string('x', 121)).ShouldBe("Must be 120 characters or fewer.");
    }

    [Fact]
    public void The_cached_value_of_each_field_is_read_as_text()
    {
        var batch = new BfBatchRow { Id = "b1", Name = "Stout", BrewDate = new DateOnly(2026, 11, 23), StyleName = "Imperial Stout" };

        OverlayRules.BatchValue(batch, "name").ShouldBe("Stout");
        OverlayRules.BatchValue(batch, "brewDate").ShouldBe("2026-11-23");
        OverlayRules.BatchValue(batch, "styleName").ShouldBe("Imperial Stout");
        OverlayRules.BatchValue(batch, "status").ShouldBeNull();
        OverlayRules.RecipeValue(new BfRecipeRow { Name = "R", StyleName = "S" }, "styleName").ShouldBe("S");
    }
}
