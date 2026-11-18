using System.Net.Http.Json;
using System.Text.Json;
using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using BrewTrack.TestSupport;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BrewTrack.IntegrationTests.Infrastructure;

/// <summary>The real application against a real database, with a controllable clock.</summary>
public sealed class ApiFactory(string connectionString, FakeClock clock, string backupDirectory) : WebApplicationFactory<Program>
{
    public FakeClock Clock { get; } = clock;

    public string BackupDirectory { get; } = backupDirectory;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", connectionString);
        builder.UseSetting("Backup:Directory", BackupDirectory);
        builder.UseSetting("Platform:DefaultTimeZone", "UTC");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);
        });
    }

    /// <summary>A separate context on the same database, for checking what was really written.</summary>
    public BrewTrackDb NewDb()
    {
        var options = new DbContextOptionsBuilder<BrewTrackDb>()
            .UseNpgsql(connectionString).UseSnakeCaseNamingConvention().Options;
        return new BrewTrackDb(options);
    }
}

/// <summary>Base for tests that need the running API. Creates a database per test class instance and drops it afterwards.</summary>
public abstract class ApiTestBase(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly string _database = "bt_" + Guid.NewGuid().ToString("N");
    private readonly string _backupDirectory = Path.Combine(Path.GetTempPath(), "brewtrack-tests", Guid.NewGuid().ToString("N"));

    protected static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    protected PostgresFixture Postgres => postgres;

    protected ApiFactory Factory { get; private set; } = null!;

    protected HttpClient Client { get; private set; } = null!;

    protected FakeClock Clock => Factory.Clock;

    protected string BackupDirectory => _backupDirectory;

    public Task InitializeAsync()
    {
        Factory = new ApiFactory(postgres.ConnectionStringFor(_database), new FakeClock(), _backupDirectory);
        Client = Factory.CreateClient();   // starts the app: migrations and default settings run here
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        Client.Dispose();
        await Factory.DisposeAsync();
        await postgres.DropDatabaseAsync(_database);
        if (Directory.Exists(_backupDirectory)) Directory.Delete(_backupDirectory, recursive: true);
    }

    protected async Task<JsonElement> GetJsonAsync(string url)
    {
        var response = await Client.GetAsync(url);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())!;
    }

    protected Task<HttpResponseMessage> PatchSettingsAsync(object changes, Guid? commandId = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Patch, "/api/settings") { Content = JsonContent.Create(changes) };
        if (commandId is not null) request.Headers.Add("X-Command-Id", commandId.ToString());
        return Client.SendAsync(request);
    }

    protected static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>())!;

    protected async Task<Guid> ChangeSettingAsync(string key, object value)
    {
        var response = await PatchSettingsAsync(new Dictionary<string, object> { [key] = value });
        response.EnsureSuccessStatusCode();
        return (await ReadAsync(response)).GetProperty("commandId").GetGuid();
    }
}
