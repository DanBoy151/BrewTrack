using BrewTrack.Api.Common;
using Shouldly;

namespace BrewTrack.UnitTests.Common;

public class DeterministicGuidTests
{
    [Fact]
    public void Matches_the_known_version_5_value_for_the_dns_namespace()
    {
        // uuid.uuid5(uuid.NAMESPACE_DNS, 'python.org') from the Python standard library documentation.
        DeterministicGuid.From("python.org").ShouldBe(new Guid("886313e1-3b8a-5372-9b90-0c9aee199e5d"));
    }

    [Fact]
    public void The_same_name_always_gives_the_same_guid()
    {
        DeterministicGuid.From("setting:units.system").ShouldBe(DeterministicGuid.From("setting:units.system"));
    }

    [Fact]
    public void Different_names_give_different_guids()
    {
        DeterministicGuid.From("setting:units.system").ShouldNotBe(DeterministicGuid.From("setting:ui.theme"));
    }
}
