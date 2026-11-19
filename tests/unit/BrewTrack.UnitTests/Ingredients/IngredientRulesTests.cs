using System.Text.Json;
using System.Text.Json.Nodes;
using BrewTrack.Api.Ingredients;
using BrewTrack.Api.Integrations.Brewfather;
using BrewTrack.TestSupport;
using Shouldly;

namespace BrewTrack.UnitTests.Ingredients;

/// <summary>The ingredient dashboard rules (stage 5): names, units, which batches count, derivation and the report.</summary>
public class IngredientRulesTests
{
    private static readonly BrewfatherStub Fixtures = new();

    private static JsonElement Element(JsonNode node) => JsonDocument.Parse(node.ToJsonString()).RootElement.Clone();

    // ---- Names (D4), table-driven from the variants the spike found --------------------------------------------

    [Theory]
    [InlineData("Fuggle", "fuggle")]
    [InlineData("  Fuggles  ", "fuggles")]
    [InlineData("CHOCOLATE", "chocolate")]
    [InlineData("RED WHEAT", "red wheat")]
    [InlineData("hbc 522", "hbc 522")]
    [InlineData("Pride of Ringwood (aged)", "pride of ringwood")]
    [InlineData("Citra (US)", "citra")]
    [InlineData("San Diego (Bluestone)", "san diego")]
    [InlineData("London (Bluestone)", "london")]
    [InlineData("Columbus (Tomahawk)", "columbus")]
    [InlineData("Columbus/Tomahawk/Zeus (CTZ)", "columbus tomahawk zeus")]
    [InlineData("Styrian Golding (Savinja Golding)", "styrian golding")]
    [InlineData("Amarillo GR VGXP01", "amarillo gr vgxp01")]
    [InlineData("Brewer's Gold", "brewers gold")]
    [InlineData("Brewer’s Gold", "brewers gold")]
    [InlineData("Hallertauer   Hersbrucker", "hallertauer hersbrucker")]
    [InlineData("Citra [aged]", "citra")]
    [InlineData("", "unnamed")]
    [InlineData(null, "unnamed")]
    [InlineData("(aged)", "unnamed")]
    public void A_name_normalises_to_its_key(string? name, string expected) => IngredientRules.NormaliseName(name).ShouldBe(expected);

    [Fact]
    public void Brackets_that_hold_a_number_are_kept_because_they_tell_malts_apart()
    {
        IngredientRules.NormaliseName("Crystal Malt (60L)").ShouldNotBe(IngredientRules.NormaliseName("Crystal Malt (120L)"));
        IngredientRules.NormaliseName("Crystal Malt (60L)").ShouldBe("crystal malt 60l");
    }

    [Theory]
    [InlineData("Pilsner", "Pilsen Malt")]
    [InlineData("Gladfield Pilsner Malt", "Malteurop Pilsen")]
    [InlineData("Munich", "Munich Dark")]
    [InlineData("Dark Munich Malt", "Gladfield Munich Malt")]
    [InlineData("Fuggle", "Fuggles")]
    [InlineData("Styrian Goldings", "Styrian Golding")]
    public void Names_that_differ_beyond_case_brackets_and_punctuation_are_not_merged(string a, string b) =>
        IngredientRules.NormaliseName(a).ShouldNotBe(IngredientRules.NormaliseName(b));

    // ---- Units (D6) -----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(2, "kg", 2000, "g")]
    [InlineData(25, "g", 25, "g")]
    [InlineData(1, "lb", 453.59237, "g")]
    [InlineData(1, "oz", 28.349523125, "g")]
    [InlineData(1.5, "l", 1500, "ml")]
    [InlineData(2, "tsp", 9.8578431875, "ml")]
    [InlineData(1, "pkg", 1, "pkg")]
    [InlineData(3, "Items", 3, "items")]
    [InlineData(4, null, 4, "unit")]
    public void Amounts_become_grams_or_millilitres_and_other_units_are_kept(double amount, string? unit, double expected, string expectedUnit)
    {
        var (value, canonical) = IngredientRules.Canonical(amount, unit);
        value.ShouldBe(expected, 0.0001);
        canonical.ShouldBe(expectedUnit);
    }

    // ---- Derivation (D3) ------------------------------------------------------------------------------------------

    [Fact]
    public void A_batch_yields_one_line_per_ingredient_line_with_the_amount_the_batch_used()
    {
        var raw = Element(Fixtures.Batches[0]!);

        var lines = IngredientRules.Derive(raw, "id-0001");

        lines.ShouldNotBeEmpty();
        lines.Select(l => l.Category).Distinct().Order().ShouldBe(["adjunct", "hop", "malt", "yeast"]);
        lines.ShouldAllBe(l => l.Amount > 0 && l.BatchId == "id-0001" && l.Key.Length > 0);

        // The first fermentable line is in kilograms in the raw JSON and grams in the line, with the original kept alongside.
        var firstMalt = lines.First(l => l.Category == "malt");
        firstMalt.Unit.ShouldBe("g");
        firstMalt.Amount.ShouldBe(firstMalt.SourceAmount * 1000, 0.001);
        firstMalt.SourceUnit.ShouldBe("kg");
        firstMalt.InventoryId.ShouldNotBeNull();

        var firstHop = lines.First(l => l.Category == "hop");
        firstHop.Unit.ShouldBe("g");
        firstHop.SourceUnit.ShouldBe("g");
    }

    [Fact]
    public void Lines_without_an_amount_carry_no_usage_and_unnamed_lines_are_kept_under_a_placeholder()
    {
        var raw = JsonDocument.Parse("""
            { "batchHops": [ { "name": "Cascade", "amount": 0 }, { "amount": 20 }, { "name": "Citra", "amount": 30, "_id": "inv-1" } ],
              "batchHopsLocal": [ { "name": "Homegrown", "amount": 12 } ],
              "batchYeasts": [ { "name": "US-05", "amount": 1 } ],
              "batchMiscs": [ { "name": "Gypsum", "amount": 3, "unit": "g" }, { "name": "Orange peel", "amount": 2, "unit": "items" } ] }
            """).RootElement;

        var lines = IngredientRules.Derive(raw, "b1");

        lines.Select(l => (l.Category, l.Name, l.Amount, l.Unit, l.Local)).ShouldBe(
        [
            ("hop", "Unnamed", 20, "g", false),
            ("hop", "Citra", 30, "g", false),
            ("hop", "Homegrown", 12, "g", true),
            ("adjunct", "Gypsum", 3, "g", false),
            ("adjunct", "Orange peel", 2, "items", false),
            ("yeast", "US-05", 1, "pkg", false),
        ]);
        lines.Single(l => l.Name == "Citra").InventoryId.ShouldBe("inv-1");
    }

    [Fact]
    public void Deriving_twice_from_the_same_snapshot_gives_the_same_lines()
    {
        var raw = Element(Fixtures.Batches[1]!);

        IngredientRules.Derive(raw, "x").ShouldBe(IngredientRules.Derive(raw, "x"));
    }

    // ---- Which batches count (D1) and the year (D2) ------------------------------------------------------------

    [Theory]
    [InlineData("Planning", false)]
    [InlineData("Brewing", true)]
    [InlineData("Fermenting", true)]
    [InlineData("Conditioning", true)]
    [InlineData("Completed", true)]
    [InlineData("Archived", true)]
    [InlineData("completed", true)]
    [InlineData("Mystery", false)]
    public void Batches_from_Brewing_onwards_count(string status, bool counted) => IngredientRules.IsCounted(status).ShouldBe(counted);

    [Fact]
    public void The_year_comes_from_the_brew_date_so_the_New_Year_boundary_splits_batches_correctly()
    {
        // 2025-12-31 13:30 UTC is the morning of 2026-01-01 in Sydney, so the batch belongs to 2026 there and 2025 in UTC.
        var ms = DateTimeOffset.Parse("2025-12-31T13:30:00Z").ToUnixTimeMilliseconds();
        var sydney = BrewfatherNormaliser.LocalDate(ms, "Australia/Sydney");
        var utc = BrewfatherNormaliser.LocalDate(ms, "UTC");
        sydney.ShouldBe(new DateOnly(2026, 1, 1));
        utc.ShouldBe(new DateOnly(2025, 12, 31));

        var batches = new[] { Batch("a", "Completed", sydney), Batch("b", "Completed", utc), Batch("c", "Completed", null), Batch("d", "Planning", sydney) };
        IngredientRules.Years(batches).ShouldBe([2026, 2025]);
        IngredientRules.Counted(batches, 2026).Select(b => b.Id).ShouldBe(["a"]);
        IngredientRules.Counted(batches, 2025).Select(b => b.Id).ShouldBe(["b"]);
        IngredientRules.Counted(batches, null).Select(b => b.Id).ShouldBe(["a", "b", "c"]);   // overall includes an undated batch
    }

    // ---- The report -----------------------------------------------------------------------------------------------

    private static BatchFact Batch(string id, string status, DateOnly? date, string? style = "Pale Ale", int? no = null) =>
        new(id, no, $"Batch {id}", status, date, style);

    private static UsageLine Hop(string batch, string name, double grams, int line = 0) =>
        new(batch, line, "hop", name, IngredientRules.NormaliseName(name), grams, "g", grams, "g", null, false);

    private static readonly Func<string, string, GroupRef?> NoGroups = (_, _) => null;

    [Fact]
    public void Lines_of_the_same_normalised_name_add_up_and_count_each_batch_once()
    {
        var batches = new[] { Batch("a", "Completed", new DateOnly(2026, 3, 1)), Batch("b", "Completed", new DateOnly(2026, 4, 1)) };
        var lines = new[] { Hop("a", "Citra", 30), Hop("a", "CITRA", 20, 1), Hop("b", "Citra (US)", 50), Hop("b", "Mosaic", 10, 1) };

        var hops = IngredientRules.Report(batches, lines, NoGroups)["hop"];

        hops.Select(r => (r.Name, r.Batches, r.Totals.Single().Amount)).ShouldBe([("Citra", 2, 100d), ("Mosaic", 1, 10d)]);
        hops[0].Variants.ShouldBe(["Citra", "CITRA", "Citra (US)"], ignoreOrder: true);
        hops[0].Assigned.ShouldBeFalse();
        hops[0].Ref.ShouldBe("k:citra");
    }

    [Fact]
    public void An_assigned_group_combines_its_names_under_the_groups_name()
    {
        var batches = new[] { Batch("a", "Completed", new DateOnly(2026, 3, 1)), Batch("b", "Completed", new DateOnly(2026, 4, 1)) };
        var lines = new[] { Hop("a", "Fuggle", 40), Hop("b", "Fuggles", 60), Hop("b", "Saaz", 10, 1) };
        var group = new GroupRef(Guid.Parse("11111111-1111-1111-1111-111111111111"), "Fuggle");
        GroupRef? GroupOf(string category, string key) => category == "hop" && key is "fuggle" or "fuggles" ? group : null;

        var hops = IngredientRules.Report(batches, lines, GroupOf)["hop"];

        hops.Select(r => (r.Name, r.Assigned, r.Batches, r.Totals.Single().Amount)).ShouldBe([("Fuggle", true, 2, 100d), ("Saaz", false, 1, 10d)]);
        hops[0].Ref.ShouldBe($"g:{group.Id}");
    }

    [Fact]
    public void Different_units_of_one_ingredient_are_totalled_separately()
    {
        var batches = new[] { Batch("a", "Completed", new DateOnly(2026, 3, 1)) };
        var lines = new[]
        {
            new UsageLine("a", 0, "adjunct", "Lactose", "lactose", 200, "g", 200, "g", null, false),
            new UsageLine("a", 1, "adjunct", "Lactose", "lactose", 2, "items", 2, "items", null, false),
        };

        IngredientRules.Report(batches, lines, NoGroups)["adjunct"].Single().Totals.ShouldBe([new Total("g", 200), new Total("items", 2)]);
    }

    [Fact]
    public void Styles_are_counted_in_batches_from_the_style_the_batch_reads_as()
    {
        var batches = new[]
        {
            Batch("a", "Completed", new DateOnly(2026, 1, 5), "American IPA"),
            Batch("b", "Completed", new DateOnly(2026, 2, 5), "american ipa"),
            Batch("c", "Completed", new DateOnly(2026, 3, 5), "Stout"),
            Batch("d", "Completed", new DateOnly(2026, 4, 5), null),
        };

        var styles = IngredientRules.Report(batches, [], NoGroups)["style"];

        styles.Select(r => (r.Name, r.Batches)).ShouldBe([("American IPA", 2), ("No style", 1), ("Stout", 1)]);
    }

    [Fact]
    public void Lines_of_batches_that_do_not_count_are_left_out()
    {
        var all = new[] { Batch("a", "Completed", new DateOnly(2026, 1, 5)), Batch("p", "Planning", new DateOnly(2026, 1, 6)) };
        var lines = new[] { Hop("a", "Citra", 30), Hop("p", "Citra", 999) };

        var counted = IngredientRules.Counted(all, null);

        IngredientRules.Report(counted, lines, NoGroups)["hop"].Single().Totals.Single().Amount.ShouldBe(30);
    }

    [Fact]
    public void An_override_of_the_style_moves_a_batch_between_rows_because_the_fact_carries_the_effective_style()
    {
        var before = IngredientRules.Report([Batch("a", "Completed", new DateOnly(2026, 1, 5), "Pale Ale")], [], NoGroups)["style"];
        var after = IngredientRules.Report([Batch("a", "Completed", new DateOnly(2026, 1, 5), "American IPA")], [], NoGroups)["style"];

        before.Single().Name.ShouldBe("Pale Ale");
        after.Single().Name.ShouldBe("American IPA");
    }

    [Fact]
    public void An_empty_year_reports_nothing_in_every_category()
    {
        var batches = new[] { Batch("a", "Completed", new DateOnly(2026, 1, 5)) };

        var report = IngredientRules.Report(IngredientRules.Counted(batches, 2019), [], NoGroups);

        report.Keys.ShouldBe(IngredientCategories.All, ignoreOrder: true);
        report.Values.ShouldAllBe(rows => rows.Count == 0);
    }
}
