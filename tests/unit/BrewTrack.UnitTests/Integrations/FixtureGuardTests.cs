using System.Text.Json;
using System.Text.RegularExpressions;
using BrewTrack.TestSupport;
using Shouldly;

namespace BrewTrack.UnitTests.Integrations;

/// <summary>
/// The Brewfather fixtures are committed, so they must stay free of anything real or personal. If one of these fails, a new or edited
/// fixture contains something that looks like a real id, link, address or person, and must be sanitised before it is committed
/// (Implementation Plan, section 2.3). The raw spike dumps never go in the repository.
/// </summary>
public partial class FixtureGuardTests
{
    private static readonly string Directory = Path.Combine(DateVectors.RepositoryRoot(), "tests", "fixtures", "brewfather");

    public static IEnumerable<object[]> Files() => System.IO.Directory.GetFiles(Directory, "*.json").Select(f => new object[] { Path.GetFileName(f) });

    [GeneratedRegex(@"^(id|rev)-\d{4}$")]
    private static partial Regex FakeId();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")]
    private static partial Regex Email();

    [GeneratedRegex(@"https?://|www\.|\.brewfather\.|brewersfriend|\.com/|\.app/")]
    private static partial Regex Link();

    private static IEnumerable<(string Path, string Key, JsonElement Value)> Walk(JsonElement e, string path = "$")
    {
        if (e.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in e.EnumerateObject())
            {
                yield return (path, p.Name, p.Value);
                foreach (var inner in Walk(p.Value, $"{path}.{p.Name}")) yield return inner;
            }
        }
        else if (e.ValueKind == JsonValueKind.Array)
        {
            var i = 0;
            foreach (var item in e.EnumerateArray())
            {
                foreach (var inner in Walk(item, $"{path}[{i++}]")) yield return inner;
            }
        }
    }

    [Fact]
    public void There_are_fixtures_to_check()
    {
        Files().Count().ShouldBeGreaterThanOrEqualTo(7);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Every_id_and_revision_is_a_fake_one(string file)
    {
        var root = JsonDocument.Parse(File.ReadAllText(Path.Combine(Directory, file))).RootElement;

        foreach (var (path, key, value) in Walk(root).Where(w => w.Key is "_id" or "_rev" or "_versionId" && w.Value.ValueKind == JsonValueKind.String))
        {
            if (key is "_versionId") continue;
            FakeId().IsMatch(value.GetString()!).ShouldBeTrue($"{file} {path}.{key} = {value.GetString()} does not look like a fake id");
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void No_text_holds_an_email_address_or_a_link(string file)
    {
        var text = File.ReadAllText(Path.Combine(Directory, file));

        Email().Matches(text).Select(m => m.Value).ShouldBeEmpty($"{file} contains an email address");
        var root = JsonDocument.Parse(text).RootElement;
        foreach (var (path, key, value) in Walk(root).Where(w => w.Value.ValueKind == JsonValueKind.String))
            Link().IsMatch(value.GetString()!).ShouldBeFalse($"{file} {path}.{key} holds a link: {value.GetString()}");
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void People_and_free_text_are_redacted_and_user_ids_and_images_are_absent(string file)
    {
        var root = JsonDocument.Parse(File.ReadAllText(Path.Combine(Directory, file))).RootElement;
        var all = Walk(root).ToList();

        all.Select(w => w.Key).ShouldNotContain("_uid");
        all.Select(w => w.Key).ShouldNotContain(k => k.Contains("image", StringComparison.OrdinalIgnoreCase) || k.Contains("photo", StringComparison.OrdinalIgnoreCase));
        foreach (var (path, key, value) in all.Where(w => w.Key is "brewer" or "author" && w.Value.ValueKind == JsonValueKind.String))
            value.GetString().ShouldBe("[redacted]", $"{file} {path}.{key}");
        foreach (var (path, key, value) in all.Where(w => w.Key is "batchNotes" or "tasteNotes" && w.Value.ValueKind == JsonValueKind.String))
            value.GetString().ShouldBeOneOf(["", "[redacted text]"], $"{file} {path}.{key}");
    }

    [Fact]
    public void The_one_recipe_name_that_could_have_been_a_persons_is_neutral()
    {
        Directory.ShouldNotBeNull();
        foreach (var file in System.IO.Directory.GetFiles(Directory, "*.json"))
            File.ReadAllText(file).ShouldNotContain("Kate");
    }

    [Fact]
    public void The_key_used_by_the_stub_is_obviously_not_a_real_one()
    {
        BrewfatherStub.ApiKey.ShouldContain("NOT-A-REAL-KEY");
    }
}
