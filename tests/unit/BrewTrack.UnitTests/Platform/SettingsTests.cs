using System.Text.Json;
using BrewTrack.Api.Platform.Settings;
using Shouldly;

namespace BrewTrack.UnitTests.Platform;

public class SettingsTests
{
    private static readonly SettingsCatalog Catalog = new("UTC");

    private static JsonElement Json(string raw) => JsonDocument.Parse(raw).RootElement.Clone();

    [Fact]
    public void Every_default_is_valid_for_its_own_setting()
    {
        foreach (var def in Catalog.Definitions.Values)
        {
            var element = JsonSerializer.SerializeToElement(def.Default());
            Catalog.Validate(def.Key, element).ShouldBeNull($"default for {def.Key}");
        }
    }

    [Fact]
    public void The_defaults_match_the_data_model()
    {
        string Default(string key) => Catalog.Definitions[key].Default().ToJsonString();

        Default("units.system").ShouldBe("\"metric\"");
        Default("ui.theme").ShouldBe("\"system\"");
        Default("calendar.default_range").ShouldBe("\"12w\"");
        Default("calendar.default_duration_weeks").ShouldBe("3");
        Default("sync.interval_minutes").ShouldBe("180");
        Default("competition.condition_lead_weeks").ShouldBe("3");
        Default("competition.brew_lead_weeks").ShouldBe("3");
        Default("notifications.lead_days").ShouldBe("7");
        Default("planning.order_lead_weeks").ShouldBe("2");
        Default("competition.boty_points").ShouldBe("{\"gold\":3,\"silver\":2,\"bronze\":1}");
    }

    [Fact]
    public void The_time_zone_default_is_the_server_zone_passed_in()
    {
        new SettingsCatalog("Australia/Sydney").Definitions["time.zone"].Default().ToJsonString()
            .ShouldBe("\"Australia/Sydney\"");
    }

    [Theory]
    [InlineData("units.system", "\"imperial\"", true)]
    [InlineData("units.system", "\"stone\"", false)]
    [InlineData("units.system", "5", false)]
    [InlineData("ui.theme", "\"dark\"", true)]
    [InlineData("ui.theme", "\"blue\"", false)]
    [InlineData("calendar.default_range", "\"quarter\"", true)]
    [InlineData("calendar.default_range", "\"decade\"", false)]
    [InlineData("calendar.default_duration_weeks", "4", true)]
    [InlineData("calendar.default_duration_weeks", "0", false)]
    [InlineData("calendar.default_duration_weeks", "53", false)]
    [InlineData("calendar.default_duration_weeks", "2.5", false)]
    [InlineData("calendar.default_duration_weeks", "\"3\"", false)]
    [InlineData("sync.interval_minutes", "60", true)]
    [InlineData("sync.interval_minutes", "1", false)]
    [InlineData("notifications.lead_days", "0", true)]
    [InlineData("notifications.lead_days", "-1", false)]
    [InlineData("time.zone", "\"UTC\"", true)]
    [InlineData("time.zone", "\"Mars/Olympus\"", false)]
    [InlineData("time.zone", "\"\"", false)]
    public void Validate_accepts_and_rejects_values(string key, string raw, bool valid)
    {
        (Catalog.Validate(key, Json(raw)) is null).ShouldBe(valid);
    }

    [Theory]
    [InlineData("{\"gold\":5,\"silver\":3,\"bronze\":1}", true)]
    [InlineData("{\"gold\":0,\"silver\":0,\"bronze\":0}", true)]
    [InlineData("{\"gold\":3,\"silver\":2}", false)]
    [InlineData("{\"gold\":3,\"silver\":2,\"bronze\":1,\"tin\":0}", false)]
    [InlineData("{\"gold\":-1,\"silver\":2,\"bronze\":1}", false)]
    [InlineData("{\"gold\":\"3\",\"silver\":2,\"bronze\":1}", false)]
    [InlineData("3", false)]
    public void Boty_points_need_exactly_gold_silver_and_bronze(string raw, bool valid)
    {
        (Catalog.Validate("competition.boty_points", Json(raw)) is null).ShouldBe(valid);
    }

    [Fact]
    public void An_unknown_key_is_rejected()
    {
        Catalog.Validate("made.up", Json("1")).ShouldBe("Unknown setting.");
    }

    [Fact]
    public void The_patch_validator_reports_each_bad_field_by_name()
    {
        var validator = new PatchSettingsValidator(Catalog);
        var command = new PatchSettingsCommand(new Dictionary<string, JsonElement>
        {
            ["units.system"] = Json("\"imperial\""),
            ["ui.theme"] = Json("\"blue\""),
            ["made.up"] = Json("1"),
        });

        var errors = validator.Validate(command);

        errors.Keys.Order().ShouldBe(["made.up", "ui.theme"]);
        errors["made.up"][0].ShouldBe("Unknown setting.");
    }

    [Fact]
    public void The_patch_validator_needs_at_least_one_change()
    {
        var errors = new PatchSettingsValidator(Catalog).Validate(new PatchSettingsCommand(new Dictionary<string, JsonElement>()));

        errors.ShouldContainKey("changes");
    }

    [Fact]
    public void A_valid_patch_has_no_errors()
    {
        var command = new PatchSettingsCommand(new Dictionary<string, JsonElement> { ["units.system"] = Json("\"imperial\"") });

        new PatchSettingsValidator(Catalog).Validate(command).ShouldBeEmpty();
    }
}
