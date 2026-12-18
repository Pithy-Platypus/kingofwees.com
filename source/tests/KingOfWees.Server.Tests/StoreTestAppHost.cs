using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace KingOfWees.Server.Tests;

// The AppHost cut down to one container (and the resources under it) for a store test. Left whole, every fixture also
// built and ran the server, ran `bun install` and started Vite — and Vite (8.4.0 on) refuses a second dev server for
// the same project, so a store test's could take the E2E run's own away (docs/patterns/test-runs.md).
internal static class StoreTestAppHost
{
    public static async Task<DistributedApplication> StartAsync(string container, CancellationToken cancellationToken)
    {
        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.KingOfWees_AppHost>(
            ["PersistData=false"], cancellationToken);
        foreach (var other in builder.Resources.Where(r => !IsUnder(r, container)).ToList())
        {
            builder.Resources.Remove(other);
        }
        // The containers' own logs (Mongo's alone are thousands of lines a run) stay out of the test output.
        // Nor do the health probes that fail, as they should, until a container is ready.
        builder.Services.AddLogging(logging => logging.AddFilter((category, level) =>
            level >= LogLevel.Warning && category?.StartsWith("Microsoft.Extensions.Diagnostics.HealthChecks", StringComparison.Ordinal) != true));
        var app = await builder.BuildAsync(cancellationToken);
        await app.StartAsync(cancellationToken);
        return app;
    }

    private static bool IsUnder(IResource resource, string container) =>
        resource.Name == container || (resource is IResourceWithParent child && IsUnder(child.Parent, container));
}
