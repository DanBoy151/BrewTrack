using System.Text.Json;

namespace BrewTrack.TestSupport;

public sealed record DateVector(string Date, int IsoYear, int IsoWeek, string Monday, string Label, bool IsMonday);

public sealed record WeeksInYearVector(int IsoYear, int Weeks);

public sealed record AddWeeksVector(string From, int Weeks, string Result);

public sealed record FromIsoVector(int IsoYear, int IsoWeek, string Monday);

/// <summary>Loads tests/shared/date-vectors.json, the same file the frontend tests read.</summary>
public sealed record DateVectors(
    IReadOnlyList<DateVector> Dates,
    IReadOnlyList<WeeksInYearVector> WeeksInYear,
    IReadOnlyList<AddWeeksVector> AddWeeks,
    IReadOnlyList<FromIsoVector> FromIso)
{
    public static DateVectors Load()
    {
        var path = Path.Combine(RepositoryRoot(), "tests", "shared", "date-vectors.json");
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        return JsonSerializer.Deserialize<DateVectors>(File.ReadAllText(path), options)
            ?? throw new InvalidOperationException("date-vectors.json is empty.");
    }

    /// <summary>Walks up from the test binaries to the folder that holds BrewTrack.sln.</summary>
    public static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BrewTrack.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Could not find the repository root (BrewTrack.sln).");
    }
}
