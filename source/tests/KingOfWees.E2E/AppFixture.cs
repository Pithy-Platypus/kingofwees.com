using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;
using Aspire.Hosting.Testing;
using KingOfWees.E2E;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using System.Security.Cryptography;
using System.Text;

[assembly: AssemblyFixture(typeof(AppFixture))]

namespace KingOfWees.E2E;

// Boots the real AppHost (API, Vite, Mongo) once per test run and shares one Chromium.
public sealed class AppFixture : IAsyncLifetime
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(3);

    // A made-up center (not King's street); the server rounds it like any coordinate.
    public const double MapLatitude = 45.523;
    public const double MapLongitude = -122.677;

    // Where every test browser says it is; deliberately finer than a block, to prove it gets rounded.
    public const float DeviceLatitude = 45.524567f;
    public const float DeviceLongitude = -122.678912f;

    // A test-only admin key; the server gets only its hash, as in production.
    public const string AdminKey = "e2e-admin-key";

    // 1×1 transparent PNG: map tiles are stubbed so tests never call OpenStreetMap.
    private static readonly byte[] BlankTile = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=");

    private DistributedApplication? _app;
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public Uri BaseUrl { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        // Program.Main is Playwright's own CLI; this avoids needing PowerShell for playwright.ps1.
        var exitCode = Microsoft.Playwright.Program.Main(["install", "chromium"]);
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"Playwright browser install failed with exit code {exitCode}.");
        }

        using var cts = new CancellationTokenSource(StartupTimeout);
        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.KingOfWees_AppHost>(
            ["PersistData=false"], cts.Token);
        builder.CreateResourceBuilder<DotnetProjectResource>("server")
            .WithEnvironment("King__Map__Center__Latitude", MapLatitude.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .WithEnvironment("King__Map__Center__Longitude", MapLongitude.ToString(System.Globalization.CultureInfo.InvariantCulture))
            // Every flow posts from one address, faster than any neighbor would; the limit itself is covered by RateLimitTests.
            .WithEnvironment("RateLimiting__WritesPerMinute", "1000")
            .WithEnvironment("RateLimiting__ReadsPerMinute", "1000")
            .WithEnvironment("RateLimiting__PhotoFilesPerMinute", "1000")
            .WithEnvironment("RateLimiting__ClientDiagnosticsPerMinute", "1000")
            .WithEnvironment("RateLimiting__ClientDiagnosticsTotalPerMinute", "1000")
            .WithEnvironment("King__Admin__KeyHash", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(AdminKey))))
            .WithEnvironment("RateLimiting__AdminPerMinute", "1000")
            // MaxMind's test database: the browser's own loopback address isn't in it, so every flow may post; a page
            // that sends a GB X-Forwarded-For sees posting closed.
            .WithEnvironment("King__Posting__CountryDatabase", Path.Combine(AppContext.BaseDirectory, "TestData", "GeoIP2-Country-Test.mmdb"))
            .WithEnvironment("King__Proxy__TrustForwardedFor", "true");
        // The containers' and the server's own logs (thousands of lines a run) stay out of the test output; what a
        // resource writes to its error stream still shows.
        // Nor do the health probes that fail, as they should, until a container is ready.
        builder.Services.AddLogging(logging => logging.AddFilter((category, level) =>
            level >= LogLevel.Warning && category?.StartsWith("Microsoft.Extensions.Diagnostics.HealthChecks", StringComparison.Ordinal) != true));
        _app = await builder.BuildAsync(cts.Token);
        await _app.StartAsync(cts.Token);
        await _app.ResourceNotifications.WaitForResourceHealthyAsync("server", cts.Token);
        await _app.ResourceNotifications.WaitForResourceAsync("webfrontend", KnownResourceStates.Running, cts.Token);
        BaseUrl = _app.GetEndpoint("webfrontend", "http");
        // Running means only that Vite's process started. It exits when another dev server holds this project
        // (`aspire run` left up), and every test would then wait out its own 30 seconds: fail here, once, instead.
        using var http = new HttpClient();
        while (true)
        {
            try
            {
                (await http.GetAsync(BaseUrl, cts.Token)).EnsureSuccessStatusCode();
                break;
            }
            catch (HttpRequestException)
            {
                await Task.Delay(250, cts.Token);
            }
        }

        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync();
    }

    public async Task<IPage> NewPageAsync()
    {
        var context = await _browser!.NewContextAsync(new()
        {
            BaseURL = BaseUrl.ToString(),
            Geolocation = new() { Latitude = DeviceLatitude, Longitude = DeviceLongitude },
            Permissions = ["geolocation"],
        });
        await context.RouteAsync("https://tile.openstreetmap.org/**", route =>
            route.FulfillAsync(new() { ContentType = "image/png", BodyBytes = BlankTile }));
        return await context.NewPageAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_browser is not null) await _browser.DisposeAsync();
        _playwright?.Dispose();
        if (_app is not null) await _app.DisposeAsync();
    }
}
