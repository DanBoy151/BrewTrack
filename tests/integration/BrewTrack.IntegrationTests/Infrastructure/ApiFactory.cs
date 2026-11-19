using System.Net.Http.Json;
using System.Text.Json;
using BrewTrack.Api.Common;
using BrewTrack.Api.Integrations.Brewfather;
using BrewTrack.Api.Persistence;
using BrewTrack.TestSupport;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace BrewTrack.IntegrationTests.Infrastructure;

/// <summary>The real application against a real database, with a controllable clock.</summary>
public sealed class ApiFactory(string connectionString, FakeClock clock, string backupDirectory, bool brewfather = true, int maxCallsPerHour = 300)
    : WebApplicationFactory<Program>
{
    /// <summary>The Brewfather API, replayed from the fixtures. The real one is never called.</summary>
    public BrewfatherStub Stub { get; } = new();

    /// <summary>Everything the application logged, so a test can check that nothing secret was.</summary>
    public CapturedLogs Logs { get; } = new();

    public FakeClock Clock { get; } = clock;

    public string BackupDirectory { get; } = backupDirectory;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", connectionString);
        builder.UseSetting("Backup:Directory", BackupDirectory);
        builder.UseSetting("Platform:DefaultTimeZone", "UTC");
        builder.UseSetting("Sync:SchedulerEnabled", "false");   // the tests run syncs by hand
        builder.UseSetting("Notifications:SchedulerEnabled", "false");   // the tests evaluate by hand
        builder.UseSetting("Brewfather:BaseUrl", "http://brewfather-stub.test/v2");
        builder.UseSetting("Brewfather:MaxCallsPerHour", maxCallsPerHour.ToString());
        if (brewfather)
        {
            builder.UseSetting("Brewfather:UserId", BrewfatherStub.UserId);
            builder.UseSetting("Brewfather:ApiKey", BrewfatherStub.ApiKey);
        }
        builder.ConfigureLogging(logging => logging.AddProvider(new CapturedLogProvider(Logs)));
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);
            services.AddHttpClient<BrewfatherClient>().ConfigurePrimaryHttpMessageHandler(() => Stub);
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
    /// <summary>Tests of an installation with no Brewfather key override this to return false.</summary>
    protected virtual bool BrewfatherConfigured => true;

    /// <summary>Tests of the call budget override this to set a low ceiling.</summary>
    protected virtual int BrewfatherMaxCallsPerHour => 300;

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
        Factory = new ApiFactory(postgres.ConnectionStringFor(_database), new FakeClock(), _backupDirectory, BrewfatherConfigured, BrewfatherMaxCallsPerHour);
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


/// <summary>The log lines of a test run, formatted, with any exception text.</summary>
public sealed class CapturedLogs
{
    private readonly List<string> _lines = [];

    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (_lines) return _lines.ToList();
        }
    }

    public void Add(string line)
    {
        lock (_lines) _lines.Add(line);
    }

    public string All => string.Join("\n", Lines);
}

public sealed class CapturedLogProvider(CapturedLogs logs) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new CapturedLogger(categoryName, logs);

    public void Dispose()
    {
    }

    private sealed class CapturedLogger(string category, CapturedLogs logs) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            logs.Add($"{logLevel} {category}: {formatter(state, exception)} {exception}");
    }
}
