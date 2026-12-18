using KingOfWees.Server.Admin;
using KingOfWees.Server.King;
using KingOfWees.Server.Photos;
using KingOfWees.Server.Tests.King;
using KingOfWees.Server.Tests.Photos;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Time.Testing;

namespace KingOfWees.Server.Tests.Api;

// Hosts the real minimal-API pipeline with the in-memory store and a controllable clock.
public sealed class KingApiFactory(int writesPerMinute = 100, params (string Key, string Value)[] settings)
    : WebApplicationFactory<KingEvent> // Any server type works; both AppHost and Server expose a public Program.
{
    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 10, 8, 12, 0, 0, TimeSpan.Zero));

    public InMemoryHiddenReporterStore Hidden { get; } = new();

    public InMemoryKingEventStore Store { get; } = new();

    public InMemorySpotStore Spots { get; } = new();

    public InMemoryAdminLogStore AdminLog { get; } = new();

    public InMemoryPhotoStore Photos { get; } = new();

    // What one request's public reads leave out: fresh each time, as each request's is.
    public HiddenSets Sets => new(Hidden, Store);

    public InMemoryPhotoBlobStore PhotoFiles { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Development loads the developer's user-secrets (e.g. their real map center); tests must not depend on them.
        builder.ConfigureAppConfiguration((_, config) =>
        {
            foreach (var secrets in config.Sources.OfType<JsonConfigurationSource>().Where(s => s.Path == "secrets.json").ToList())
            {
                config.Sources.Remove(secrets);
            }
        });
        // The Mongo client is never contacted here; it only needs a well-formed connection string.
        builder.UseSetting("ConnectionStrings:king", "mongodb://localhost:1/king");
        // Never contacted either: the in-memory photo stores replace it.
        builder.UseSetting("ConnectionStrings:photos", "UseDevelopmentStorage=true;ContainerName=photos");
        builder.UseSetting("RateLimiting:WritesPerMinute", writesPerMinute.ToString());
        // A test makes many reads from one address; RateLimitTests set lower ones through settings.
        builder.UseSetting("RateLimiting:ReadsPerMinute", "1000");
        builder.UseSetting("RateLimiting:PhotoFilesPerMinute", "1000");
        builder.UseSetting("RateLimiting:ClientDiagnosticsPerMinute", "1000");
        builder.UseSetting("RateLimiting:ClientDiagnosticsTotalPerMinute", "1000");
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }
        builder.ConfigureServices(services =>
        {
            // The server's console log was most of the test run's output; tests that read logs add their own provider.
            foreach (var console in services.Where(s => s.ImplementationType == typeof(ConsoleLoggerProvider)).ToList())
            {
                services.Remove(console);
            }
            services.RemoveAll<IKingEventStore>();
            services.AddSingleton<IKingEventStore>(Store);
            services.RemoveAll<ISpotStore>();
            services.AddSingleton<ISpotStore>(Spots);
            services.RemoveAll<IHiddenReporterStore>();
            services.AddSingleton<IHiddenReporterStore>(Hidden);
            services.RemoveAll<IAdminLogStore>();
            services.AddSingleton<IAdminLogStore>(AdminLog);
            services.RemoveAll<IPhotoStore>();
            services.AddSingleton<IPhotoStore>(Photos);
            services.RemoveAll<IPhotoBlobStore>();
            services.AddSingleton<IPhotoBlobStore>(PhotoFiles);
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
        });
    }
}
